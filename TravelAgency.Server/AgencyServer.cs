using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using TravelAgency.Network;
using TravelAgencyManagementSystem.Data;

namespace TravelAgency.Server;

/// <summary>
/// Multi-client TCP server. One accept loop (AcceptTcpClientAsync) and one independent Task per client.
/// All shared state (client list, handler tasks, counters) is protected by <see cref="sync"/>.
/// Events are raised from background threads; the form marshals them to the UI thread.
/// </summary>
internal sealed class AgencyServer
{
    private readonly object sync = new();
    private readonly List<ClientSession> clients = new();
    private readonly List<Task> handlers = new();
    private TcpListener? listener;
    private CancellationTokenSource? cts;
    private Task? acceptLoop;
    private long received;
    private long sent;

    public event Action<string>? Log;
    public event Action<IReadOnlyList<ClientSnapshot>>? ClientsChanged;
    public event Action<bool>? RunningChanged;

    public bool IsRunning
    {
        get { lock (sync) return listener is not null; }
    }

    public (long Received, long Sent) GetStats()
    {
        lock (sync)
            return (received, sent);
    }

    private void Write(string text) => Log?.Invoke($"{DateTime.Now:HH:mm:ss}  {text}");

    // ------------------------------------------------------------------ Lifecycle

    /// <summary>Starts listening. Throws SocketException when the port is in use or the address is invalid.</summary>
    public void Start(IPAddress address, int port)
    {
        lock (sync)
        {
            if (listener is not null)
                throw new InvalidOperationException("The server is already running.");

            var newListener = new TcpListener(address, port);
            newListener.Start();
            var source = new CancellationTokenSource();
            listener = newListener;
            cts = source;
            acceptLoop = Task.Run(() => AcceptLoopAsync(newListener, source.Token));
        }
        Write($"Server started. Listening on {address}:{port}");
        RunningChanged?.Invoke(true);
    }

    public async Task StopAsync()
    {
        TcpListener? stoppingListener;
        CancellationTokenSource? source;
        Task? accept;
        ClientSession[] sessions;
        Task[] running;
        lock (sync)
        {
            if (listener is null)
                return;
            stoppingListener = listener;
            source = cts;
            accept = acceptLoop;
            sessions = clients.ToArray();
            running = handlers.ToArray();
            listener = null;
            cts = null;
            acceptLoop = null;
        }

        Write("Stopping server...");
        var goodbye = NetMessage.Create(MessageTypes.ServerShutdown, "The server is shutting down.");
        foreach (var session in sessions)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await session.SendAsync(goodbye, timeout.Token);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
            {
                Write($"Could not notify {session.Endpoint} about shutdown: {error.Message}");
            }
        }

        source?.Cancel();
        stoppingListener.Stop();
        foreach (var session in sessions)
            session.Close();

        var all = Task.WhenAll(running.Append(accept ?? Task.CompletedTask));
        await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(3)));
        if (all.IsCompleted)
            source?.Dispose();

        lock (sync)
        {
            clients.Clear();
            handlers.Clear();
        }
        Write("Server stopped.");
        RunningChanged?.Invoke(false);
        NotifyClientsChanged();
    }

    // ------------------------------------------------------------------ Accepting and serving clients

    private async Task AcceptLoopAsync(TcpListener activeListener, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient tcp;
                try
                {
                    tcp = await activeListener.AcceptTcpClientAsync(ct);
                }
                catch (SocketException error) when (!ct.IsCancellationRequested)
                {
                    Write($"Accept failed: {error.Message}");
                    await Task.Delay(200, ct);
                    continue;
                }

                var session = new ClientSession(tcp);
                lock (sync)
                    clients.Add(session);
                Write($"Client connected: {session.Endpoint}");
                NotifyClientsChanged();

                Task handler = Task.Run(() => HandleClientAsync(session, ct));
                lock (sync)
                {
                    handlers.RemoveAll(task => task.IsCompleted);
                    handlers.Add(handler);
                }
            }
        }
        catch (OperationCanceledException)
        {
            Write("Accept loop stopped.");
        }
        catch (ObjectDisposedException)
        {
            Write("Accept loop stopped (listener closed).");
        }
    }

    private async Task HandleClientAsync(ClientSession session, CancellationToken ct)
    {
        string reason = "disconnected";
        try
        {
            while (!ct.IsCancellationRequested)
            {
                NetMessage? message = await MessageFramer.ReadAsync(session.Stream, ct);
                if (message is null)
                {
                    reason = "closed the connection";
                    break;
                }
                lock (sync)
                    received++;
                Write($"Received {message.Type} from {session.Label}");
                await ProcessAsync(session, message, ct);
            }
        }
        catch (OperationCanceledException)
        {
            reason = "server stopping";
        }
        catch (IOException error)
        {
            reason = $"connection lost ({error.Message})";
        }
        catch (SocketException error)
        {
            reason = $"network error ({error.Message})";
        }
        catch (InvalidDataException error)
        {
            reason = $"sent invalid data ({error.Message})";
        }
        catch (ObjectDisposedException)
        {
            reason = "connection closed";
        }
        catch (Exception error)
        {
            Trace.TraceError("Unexpected client error: {0}", error);
            reason = $"unexpected error ({error.Message})";
        }
        finally
        {
            RemoveClient(session, reason);
        }
    }

    private void RemoveClient(ClientSession session, string reason)
    {
        bool removed;
        lock (sync)
            removed = clients.Remove(session);
        session.Close();
        if (!removed)
            return;
        Write($"Client disconnected: {session.Label} - {reason}");
        NotifyClientsChanged();
    }

    private void NotifyClientsChanged()
    {
        ClientSnapshot[] snapshot;
        lock (sync)
            snapshot = clients.Select(session => session.Snapshot()).ToArray();
        ClientsChanged?.Invoke(snapshot);
    }

    /// <summary>Closes one client's connection; its handler task then removes it and the others keep running.</summary>
    public bool DisconnectClient(int id)
    {
        ClientSession? target;
        lock (sync)
            target = clients.FirstOrDefault(session => session.Id == id);
        if (target is null)
            return false;
        Write($"Disconnecting {target.Label} by request.");
        target.Close();
        return true;
    }

    // ------------------------------------------------------------------ Sending

    private async Task SendAsync(ClientSession session, NetMessage message, CancellationToken ct)
    {
        await session.SendAsync(message, ct);
        lock (sync)
            sent++;
    }

    /// <summary>Sends a message to every connected client (optionally skipping one). Returns how many received it.</summary>
    private async Task<int> BroadcastAsync(NetMessage message, ClientSession? except, CancellationToken ct)
    {
        ClientSession[] targets;
        lock (sync)
            targets = clients.Where(session => session != except).ToArray(); // snapshot, so no lock is held while sending

        int delivered = 0;
        foreach (var target in targets)
        {
            try
            {
                await SendAsync(target, message, ct);
                delivered++;
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException)
            {
                Write($"Broadcast to {target.Label} failed: {error.Message}");
            }
        }
        return delivered;
    }

    /// <summary>Server operator announcement to all clients (used by the GUI).</summary>
    public async Task<int> BroadcastAnnouncementAsync(string text)
    {
        CancellationToken token;
        lock (sync)
        {
            if (cts is null)
                throw new InvalidOperationException("Start the server before broadcasting.");
            token = cts.Token;
        }
        var message = NetMessage.Create(MessageTypes.Broadcast, text);
        message.Sender = "Server";
        int delivered = await BroadcastAsync(message, null, token);
        Write($"Broadcast sent to {delivered} client(s): {text}");
        return delivered;
    }

    // ------------------------------------------------------------------ Request handling

    private sealed record Outcome(NetMessage Reply, NetMessage? Broadcast = null, bool ExcludeSender = false);

    private async Task ProcessAsync(ClientSession session, NetMessage request, CancellationToken ct)
    {
        Outcome outcome;
        try
        {
            outcome = await HandleRequestAsync(session, request, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or JsonException or FormatException)
        {
            outcome = new Outcome(Fail(request, error.Message));
        }
        catch (SqlException error)
        {
            Trace.TraceError("Database error while handling {0}: {1}", request.Type, error);
            outcome = new Outcome(Fail(request, $"Database error {error.Number}: the request could not be completed."));
        }
        catch (Exception error)
        {
            Trace.TraceError("Unexpected error while handling {0}: {1}", request.Type, error);
            outcome = new Outcome(Fail(request, "Unexpected server error."));
        }

        await SendAsync(session, outcome.Reply, ct);
        Write($"Sent {(outcome.Reply.Ok ? "reply" : "error reply")} for {request.Type} to {session.Label}");
        if (outcome.Broadcast is { } broadcast)
        {
            int delivered = await BroadcastAsync(broadcast, outcome.ExcludeSender ? session : null, ct);
            Write($"Broadcast {broadcast.Type} delivered to {delivered} client(s).");
        }
    }

    private static NetMessage Reply(NetMessage request, string text, object? data = null)
    {
        var reply = NetMessage.Create(MessageTypes.Reply, text, data);
        reply.RequestId = request.RequestId;
        reply.Sender = "Server";
        return reply;
    }

    private static NetMessage Fail(NetMessage request, string text)
    {
        var reply = Reply(request, text);
        reply.Ok = false;
        return reply;
    }

    private static Account RequireLogin(ClientSession session) =>
        session.Account ?? throw new InvalidOperationException("Sign in first.");

    private static TripInfo ToInfo(Trip trip) =>
        new(trip.Id, trip.Destination, trip.DepartureDate, trip.Duration, trip.Price, trip.AvailableSeats);

    private async Task<Outcome> HandleRequestAsync(ClientSession session, NetMessage request, CancellationToken ct)
    {
        var store = AgencyStore.Current;
        switch (request.Type)
        {
            case MessageTypes.Echo:
                return new Outcome(Reply(request, $"Echo from server: {request.Text}"));

            case MessageTypes.Login:
            {
                var login = request.ReadData<LoginRequestDto>() ?? throw new ArgumentException("Login data is missing.");
                var account = await store.SignInAsync(login.Username, login.Password);
                session.Account = account;
                Write($"{session.Endpoint} signed in as {account.Username} ({account.Role}).");
                NotifyClientsChanged();
                return new Outcome(Reply(request, $"Welcome {account.FullName} ({account.Role})."));
            }

            case MessageTypes.ListTrips:
            {
                RequireLogin(session);
                var trips = await store.LoadBookableTripsAsync();
                return new Outcome(Reply(request, $"{trips.Count} bookable trip(s).", trips.Select(ToInfo).ToList()));
            }

            case MessageTypes.ListClients:
            {
                RequireLogin(session);
                var list = await store.LoadActiveClientsAsync();
                return new Outcome(Reply(request, $"{list.Count} active client(s).",
                    list.Select(client => new ClientSummary(client.Id, client.FullName, client.Email)).ToList()));
            }

            case MessageTypes.Availability:
            {
                RequireLogin(session);
                if (!int.TryParse(request.Text, out int tripId))
                    throw new ArgumentException("Send the trip id as text.");
                var trip = await store.GetTripAsync(tripId);
                return new Outcome(Reply(request,
                    $"{trip.Destination} on {trip.DepartureDate:dd MMM yyyy}: {trip.AvailableSeats} of {trip.Capacity} seats available ({trip.Status}).",
                    ToInfo(trip)));
            }

            case MessageTypes.BookRequest:
            {
                var account = RequireLogin(session);
                var booking = request.ReadData<BookingRequestDto>() ?? throw new ArgumentException("Booking data is missing.");
                // Same transactional method the desktop application uses (INSERT booking + UPDATE seats).
                string number = await store.CreateBookingAsync(account.Id, booking.ClientId, booking.TripId,
                    DateTime.Today, booking.Travelers, booking.Requests ?? "");
                var trip = await store.GetTripAsync(booking.TripId);
                var notice = NetMessage.Create(MessageTypes.Notification,
                    $"{trip.Destination} ({trip.DepartureDate:dd MMM yyyy}): {trip.AvailableSeats} seat(s) left after booking {number}.",
                    ToInfo(trip));
                notice.Sender = "Server";
                return new Outcome(Reply(request, $"Booking {number} was created.", ToInfo(trip)), notice);
            }

            case MessageTypes.Chat:
            {
                var account = RequireLogin(session);
                if (string.IsNullOrWhiteSpace(request.Text))
                    throw new ArgumentException("The message is empty.");
                var chat = NetMessage.Create(MessageTypes.Chat, request.Text.Trim());
                chat.Sender = account.Username;
                return new Outcome(Reply(request, "Message delivered to the other clients."), chat, ExcludeSender: true);
            }

            default:
                throw new ArgumentException($"Unknown request type '{request.Type}'.");
        }
    }
}
