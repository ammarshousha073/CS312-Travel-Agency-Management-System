using System.Diagnostics;
using System.Net.Sockets;
using TravelAgency.Network;

namespace TravelAgency.Client;

/// <summary>
/// TCP client with one continuous asynchronous receive loop. Replies are matched to requests by RequestId;
/// everything else (notifications, broadcasts, chat) is raised through <see cref="MessageReceived"/>.
/// Events are raised on background threads, so the form must marshal to the UI thread.
/// </summary>
internal sealed class AgencyClient : IDisposable
{
    private readonly object sync = new();
    private readonly Dictionary<int, TaskCompletionSource<NetMessage>> pending = new();
    private readonly SemaphoreSlim writeLock = new(1, 1);
    private TcpClient? tcp;
    private NetworkStream? stream;
    private CancellationTokenSource? cts;
    private Task? receiveLoop;
    private int nextRequestId;

    public event Action<NetMessage>? MessageReceived;
    public event Action<string>? Disconnected;

    public bool IsConnected
    {
        get { lock (sync) return tcp is not null; }
    }

    /// <summary>Connects with a 5 second timeout. Throws SocketException, TimeoutException or OperationCanceledException.</summary>
    public async Task ConnectAsync(string host, int port, CancellationToken ct)
    {
        lock (sync)
        {
            if (tcp is not null)
                throw new InvalidOperationException("You are already connected.");
        }

        var newTcp = new TcpClient();
        try
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    await newTcp.ConnectAsync(host, port, timeout.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TimeoutException($"Connecting to {host}:{port} timed out. Check the address, port and that the server is running.");
                }
            }

            var newStream = newTcp.GetStream();
            var source = new CancellationTokenSource();
            lock (sync)
            {
                tcp = newTcp;
                stream = newStream;
                cts = source;
                receiveLoop = Task.Run(() => ReceiveLoopAsync(newStream, source.Token));
            }
        }
        catch
        {
            newTcp.Dispose();
            throw;
        }
    }

    public async Task DisconnectAsync()
    {
        TcpClient? current;
        CancellationTokenSource? source;
        Task? loop;
        lock (sync)
        {
            current = tcp;
            source = cts;
            loop = receiveLoop;
        }
        if (current is null)
            return;

        CancelQuietly(source);
        current.Close();
        if (loop is not null)
            await Task.WhenAny(loop, Task.Delay(TimeSpan.FromSeconds(2)));
    }

    /// <summary>Sends a request and waits for its reply (or a timeout / disconnect / cancellation).</summary>
    public async Task<NetMessage> RequestAsync(string type, string text = "", object? data = null,
        CancellationToken ct = default, int timeoutSeconds = 15)
    {
        NetworkStream activeStream;
        int id;
        var completion = new TaskCompletionSource<NetMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (sync)
        {
            if (tcp is null || stream is null)
                throw new InvalidOperationException("You are not connected to a server.");
            activeStream = stream;
            id = ++nextRequestId;
            pending[id] = completion;
        }

        var message = NetMessage.Create(type, text, data);
        message.RequestId = id;
        try
        {
            await writeLock.WaitAsync(ct);
            try
            {
                await MessageFramer.WriteAsync(activeStream, message, ct);
            }
            finally
            {
                writeLock.Release();
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            using (timeout.Token.Register(() => completion.TrySetCanceled(timeout.Token)))
                return await completion.Task;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The server did not reply in time.");
        }
        finally
        {
            lock (sync)
                pending.Remove(id);
        }
    }

    private async Task ReceiveLoopAsync(NetworkStream activeStream, CancellationToken ct)
    {
        string reason = "Disconnected.";
        try
        {
            while (!ct.IsCancellationRequested)
            {
                NetMessage? message = await MessageFramer.ReadAsync(activeStream, ct);
                if (message is null)
                {
                    reason = "The server closed the connection.";
                    break;
                }

                if (message.Type == MessageTypes.Reply)
                {
                    TaskCompletionSource<NetMessage>? waiting;
                    lock (sync)
                        pending.Remove(message.RequestId, out waiting);
                    waiting?.TrySetResult(message);
                    continue;
                }

                MessageReceived?.Invoke(message);
                if (message.Type == MessageTypes.ServerShutdown)
                {
                    reason = "The server is shutting down.";
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            reason = "You disconnected.";
        }
        catch (IOException error)
        {
            reason = $"Connection lost: {error.Message}";
        }
        catch (InvalidDataException error)
        {
            reason = $"The server sent invalid data: {error.Message}";
        }
        catch (ObjectDisposedException)
        {
            reason = "You disconnected.";
        }
        finally
        {
            CleanUp(reason);
        }
    }

    /// <summary>Single clean-up path for user disconnects, server shutdowns and network failures.</summary>
    private void CleanUp(string reason)
    {
        TcpClient? closing;
        CancellationTokenSource? source;
        TaskCompletionSource<NetMessage>[] waiting;
        lock (sync)
        {
            closing = tcp;
            source = cts;
            tcp = null;
            stream = null;
            cts = null;
            receiveLoop = null;
            waiting = pending.Values.ToArray();
            pending.Clear();
        }
        if (closing is null)
            return;

        try
        {
            closing.Close();
        }
        catch (SocketException error)
        {
            Trace.TraceWarning("Close failed: {0}", error.Message);
        }
        source?.Dispose();
        foreach (var request in waiting)
            request.TrySetException(new IOException(reason));
        Disconnected?.Invoke(reason);
    }

    public void Dispose()
    {
        TcpClient? current;
        CancellationTokenSource? source;
        lock (sync)
        {
            current = tcp;
            source = cts;
        }
        CancelQuietly(source);
        current?.Close();
    }

    private static void CancelQuietly(CancellationTokenSource? source)
    {
        try
        {
            source?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            Trace.TraceInformation("The connection was already cleaned up.");
        }
    }
}
