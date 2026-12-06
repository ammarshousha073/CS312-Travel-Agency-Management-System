using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace TravelAgency.Network;

/// <summary>
/// Message framing for the TCP byte stream. TCP has no message boundaries, so every message is sent as
/// [4-byte big-endian length][UTF-8 JSON body]. The reader loops until it has exactly that many bytes.
/// </summary>
public static class MessageFramer
{
    public const int MaxFrameBytes = 1024 * 1024;

    /// <summary>Writes one frame with a single WriteAsync call. Callers serialize writers (one at a time per stream).</summary>
    public static async Task WriteAsync(Stream stream, NetMessage message, CancellationToken ct = default)
    {
        byte[] body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
        if (body.Length > MaxFrameBytes)
            throw new InvalidDataException("The message is too large to send.");

        byte[] frame = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, body.Length);
        Buffer.BlockCopy(body, 0, frame, 4, body.Length);
        await stream.WriteAsync(frame, ct);
        await stream.FlushAsync(ct);
    }

    /// <summary>Reads one frame. Returns null when the remote side closed the connection cleanly between messages.</summary>
    public static async Task<NetMessage?> ReadAsync(Stream stream, CancellationToken ct = default)
    {
        byte[] header = new byte[4];
        if (!await ReadExactAsync(stream, header, ct))
            return null;

        int length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length <= 0 || length > MaxFrameBytes)
            throw new InvalidDataException($"Invalid message length {length}.");

        byte[] body = new byte[length];
        if (!await ReadExactAsync(stream, body, ct))
            throw new EndOfStreamException("The connection closed in the middle of a message.");

        try
        {
            return JsonSerializer.Deserialize<NetMessage>(Encoding.UTF8.GetString(body))
                ?? throw new InvalidDataException("Empty message.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The message is not valid JSON.", error);
        }
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset), ct);
            if (read == 0)
            {
                if (offset == 0)
                    return false; // clean close on a message boundary
                throw new EndOfStreamException("The connection closed in the middle of a message.");
            }
            offset += read;
        }
        return true;
    }
}
