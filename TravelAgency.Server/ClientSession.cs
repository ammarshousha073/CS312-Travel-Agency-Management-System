using System.Diagnostics;
using System.Net.Sockets;
using TravelAgency.Network;
using TravelAgencyManagementSystem.Data;

namespace TravelAgency.Server;

/// <summary>Read-only copy of a session for the GUI, so the UI never touches live network objects.</summary>
internal sealed record ClientSnapshot(int Id, string Endpoint, string User, DateTime ConnectedAt);

/// <summary>One connected TCP client: its socket, stream, signed-in account and a write lock.</summary>
internal sealed class ClientSession
{
    private static int nextId;
    // One writer at a time per stream, so two frames can never interleave and corrupt the byte stream.
    private readonly SemaphoreSlim writeLock = new(1, 1);

    public int Id { get; } = Interlocked.Increment(ref nextId);
    public TcpClient Tcp { get; }
    public NetworkStream Stream { get; }
    public string Endpoint { get; }
    public DateTime ConnectedAt { get; } = DateTime.Now;
    public volatile Account? Account;

    public string Label => Account is { } account ? $"{Endpoint} ({account.Username})" : Endpoint;

    public ClientSession(TcpClient tcp)
    {
        Tcp = tcp;
        Stream = tcp.GetStream();
        Endpoint = tcp.Client.RemoteEndPoint?.ToString() ?? "unknown";
    }

    public ClientSnapshot Snapshot() => new(Id, Endpoint, Account?.Username ?? "(not signed in)", ConnectedAt);

    public async Task SendAsync(NetMessage message, CancellationToken ct)
    {
        await writeLock.WaitAsync(ct);
        try
        {
            await MessageFramer.WriteAsync(Stream, message, ct);
        }
        finally
        {
            writeLock.Release();
        }
    }

    public void Close()
    {
        try
        {
            Stream.Dispose();
            Tcp.Close();
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException)
        {
            Trace.TraceWarning("Closing client {0} failed: {1}", Endpoint, error.Message);
        }
    }
}
