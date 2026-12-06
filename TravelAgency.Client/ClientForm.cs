using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using TravelAgency.Network;

namespace TravelAgency.Client;

/// <summary>Reception client: connect, sign in, browse trips, check availability, book and exchange messages.</summary>
public sealed class ClientForm : Form
{
    private enum ConnectionState { Disconnected, Connecting, Connected, SignedIn }

    private readonly AgencyClient client = new();
    private ConnectionState state = ConnectionState.Disconnected;
    private CancellationTokenSource? connectCts;

    private readonly TextBox hostBox = new() { Text = "127.0.0.1", Width = 130 };
    private readonly TextBox portBox = new() { Text = "5050", Width = 60 };
    private readonly Button connectButton = new() { Text = "Connect", AutoSize = true };
    private readonly Button disconnectButton = new() { Text = "Disconnect", AutoSize = true };
    private readonly TextBox userBox = new() { Width = 120 };
    private readonly TextBox passwordBox = new() { Width = 140, UseSystemPasswordChar = true };
    private readonly Button signInButton = new() { Text = "Sign in", AutoSize = true };
    private readonly Label statusLabel = new() { AutoSize = true };
    private readonly DataGridView tripsGrid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White
    };
    private readonly TextBox logBox = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
        BackColor = Color.White, Font = new Font("Consolas", 9.5F)
    };
    private readonly Button refreshButton = new() { Text = "Refresh trips", AutoSize = true };
    private readonly Button availabilityButton = new() { Text = "Check availability", AutoSize = true };
    private readonly ComboBox clientsCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly NumericUpDown travelersBox = new() { Minimum = 1, Maximum = 100, Value = 1, Width = 55 };
    private readonly TextBox requestsBox = new() { Width = 180, PlaceholderText = "Special requests (optional)", MaxLength = 500 };
    private readonly Button bookButton = new() { Text = "Request booking", AutoSize = true };
    private readonly TextBox messageBox = new() { Width = 360, PlaceholderText = "Message", MaxLength = 500 };
    private readonly Button chatButton = new() { Text = "Send to other clients", AutoSize = true };
    private readonly Button echoButton = new() { Text = "Echo test", AutoSize = true };

    public ClientForm()
    {
        Text = "Travel Agency - Reception Client";
        Font = new Font("Segoe UI", 9.5F);
        MinimumSize = new Size(980, 600);
        Size = new Size(1100, 680);
        StartPosition = FormStartPosition.CenterScreen;

        var tripsGroup = new GroupBox { Text = "Bookable trips (from the server)", Dock = DockStyle.Fill, Padding = new Padding(8) };
        tripsGroup.Controls.Add(tripsGrid);
        var logGroup = new GroupBox { Text = "Communication history", Dock = DockStyle.Fill, Padding = new Padding(8) };
        logGroup.Controls.Add(logBox);
        var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(10, 0, 10, 0) };
        center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        center.Controls.Add(tripsGroup, 0, 0);
        center.Controls.Add(logGroup, 1, 0);

        var messagePanel = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10, 4, 10, 10), WrapContents = false };
        messagePanel.Controls.AddRange(new Control[] { messageBox, chatButton, echoButton });

        var bookingPanel = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10, 4, 10, 0), WrapContents = false };
        bookingPanel.Controls.Add(refreshButton);
        bookingPanel.Controls.Add(availabilityButton);
        bookingPanel.Controls.Add(Caption("Client:"));
        bookingPanel.Controls.Add(clientsCombo);
        bookingPanel.Controls.Add(Caption("Travelers:"));
        bookingPanel.Controls.Add(travelersBox);
        bookingPanel.Controls.Add(requestsBox);
        bookingPanel.Controls.Add(bookButton);

        var loginRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 0, 10, 4), WrapContents = false };
        loginRow.Controls.Add(Caption("Username:"));
        loginRow.Controls.Add(userBox);
        loginRow.Controls.Add(Caption("Password:"));
        loginRow.Controls.Add(passwordBox);
        loginRow.Controls.Add(signInButton);
        statusLabel.Margin = new Padding(18, 7, 0, 0);
        loginRow.Controls.Add(statusLabel);

        var connectRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 10, 10, 4), WrapContents = false };
        connectRow.Controls.Add(Caption("Server address:"));
        connectRow.Controls.Add(hostBox);
        connectRow.Controls.Add(Caption("Port:"));
        connectRow.Controls.Add(portBox);
        connectRow.Controls.Add(connectButton);
        connectRow.Controls.Add(disconnectButton);

        // Docking order: the Fill control first, then the bottom and top panels.
        Controls.Add(center);
        Controls.Add(messagePanel);
        Controls.Add(bookingPanel);
        Controls.Add(loginRow);
        Controls.Add(connectRow);

        clientsCombo.DisplayMember = nameof(ClientSummary.Label);
        connectButton.Click += ConnectButton_Click;
        disconnectButton.Click += DisconnectButton_Click;
        signInButton.Click += SignInButton_Click;
        refreshButton.Click += async (_, _) => await GuardAsync(RefreshAllAsync);
        availabilityButton.Click += AvailabilityButton_Click;
        bookButton.Click += BookButton_Click;
        chatButton.Click += ChatButton_Click;
        echoButton.Click += EchoButton_Click;
        FormClosing += (_, _) => client.Dispose();

        client.MessageReceived += message => RunOnUi(() => OnServerMessage(message));
        client.Disconnected += reason => RunOnUi(() => OnDisconnected(reason));
        ApplyState(ConnectionState.Disconnected);
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(10, 7, 4, 0) };

    // ------------------------------------------------------------------ UI helpers

    /// <summary>Thread-safe UI update used for every callback that arrives from the network tasks.</summary>
    private void RunOnUi(Action action)
    {
        if (IsDisposed || !IsHandleCreated)
            return;
        if (!InvokeRequired)
        {
            action();
            return;
        }
        try
        {
            BeginInvoke(action);
        }
        catch (InvalidOperationException error) // the window handle was destroyed while closing
        {
            Trace.TraceWarning("UI update skipped: {0}", error.Message);
        }
    }

    private void AppendLog(string text)
    {
        logBox.AppendText($"{DateTime.Now:HH:mm:ss}  {text}{Environment.NewLine}");
        if (logBox.TextLength > 200_000)
            logBox.Text = logBox.Text[^100_000..];
    }

    private void ApplyState(ConnectionState newState)
    {
        state = newState;
        bool disconnected = newState == ConnectionState.Disconnected;
        bool connected = newState is ConnectionState.Connected or ConnectionState.SignedIn;
        bool signedIn = newState == ConnectionState.SignedIn;

        hostBox.Enabled = portBox.Enabled = disconnected;
        connectButton.Enabled = disconnected;
        disconnectButton.Enabled = !disconnected;
        userBox.Enabled = passwordBox.Enabled = signInButton.Enabled = newState == ConnectionState.Connected;
        refreshButton.Enabled = availabilityButton.Enabled = bookButton.Enabled = signedIn;
        clientsCombo.Enabled = travelersBox.Enabled = requestsBox.Enabled = signedIn;
        chatButton.Enabled = signedIn;
        echoButton.Enabled = messageBox.Enabled = connected;

        (statusLabel.Text, statusLabel.ForeColor) = newState switch
        {
            ConnectionState.Connecting => ("Connecting...", Color.DarkOrange),
            ConnectionState.Connected => ("Connected - sign in", Color.SteelBlue),
            ConnectionState.SignedIn => ("Connected and signed in", Color.SeaGreen),
            _ => ("Disconnected", Color.Firebrick)
        };
        if (disconnected)
        {
            tripsGrid.DataSource = null;
            clientsCombo.DataSource = null;
        }
    }

    /// <summary>Runs a network operation and turns every expected failure into a log line and a message.</summary>
    private async Task GuardAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            AppendLog("Operation cancelled.");
        }
        catch (TimeoutException error)
        {
            Fail(error.Message);
        }
        catch (SocketException error)
        {
            Fail(DescribeSocket(error));
        }
        catch (IOException error)
        {
            Fail($"Network error: {error.Message}");
        }
        catch (InvalidOperationException error)
        {
            Fail(error.Message);
        }
        catch (JsonException error)
        {
            Fail($"The server sent data this client cannot read: {error.Message}");
        }
    }

    private void Fail(string message)
    {
        AppendLog($"ERROR: {message}");
        if (!IsDisposed)
            MessageBox.Show(this, message, "Travel Agency Client", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private static string DescribeSocket(SocketException error) => error.SocketErrorCode switch
    {
        SocketError.ConnectionRefused => "The server refused the connection. Check that the server is running and the port is correct.",
        SocketError.HostNotFound or SocketError.TryAgain => "The server address could not be found. Check the address.",
        SocketError.TimedOut => "The connection timed out. Check the address and port.",
        SocketError.NetworkUnreachable or SocketError.HostUnreachable => "The server cannot be reached from this network.",
        _ => $"Network error: {error.Message}"
    };

    private static NetMessage EnsureOk(NetMessage reply) =>
        reply.Ok ? reply : throw new InvalidOperationException(reply.Text);

    // ------------------------------------------------------------------ Connect / disconnect

    private async void ConnectButton_Click(object? sender, EventArgs e)
    {
        if (state != ConnectionState.Disconnected)
        {
            MessageBox.Show(this, "You are already connected.", "Connect");
            return;
        }
        string host = hostBox.Text.Trim();
        if (host.Length == 0)
        {
            MessageBox.Show(this, "Enter the server address (for example 127.0.0.1).", "Connect");
            return;
        }
        if (!int.TryParse(portBox.Text.Trim(), out int port) || port is < 1 or > 65535)
        {
            MessageBox.Show(this, "Enter a port number between 1 and 65535.", "Connect");
            return;
        }

        ApplyState(ConnectionState.Connecting);
        AppendLog($"Connecting to {host}:{port} ...");
        using var source = new CancellationTokenSource();
        connectCts = source;
        await GuardAsync(async () =>
        {
            await client.ConnectAsync(host, port, source.Token);
            AppendLog($"Connected to {host}:{port}.");
            ApplyState(ConnectionState.Connected);
            userBox.Focus();
        });
        connectCts = null;
        if (!client.IsConnected && state != ConnectionState.Disconnected)
            ApplyState(ConnectionState.Disconnected);
    }

    private async void DisconnectButton_Click(object? sender, EventArgs e)
    {
        if (state == ConnectionState.Connecting)
        {
            connectCts?.Cancel();
            return;
        }
        disconnectButton.Enabled = false;
        await GuardAsync(client.DisconnectAsync);
    }

    private void OnDisconnected(string reason)
    {
        AppendLog($"Disconnected: {reason}");
        ApplyState(ConnectionState.Disconnected);
    }

    // ------------------------------------------------------------------ Sign in and data

    private async void SignInButton_Click(object? sender, EventArgs e)
    {
        string user = userBox.Text.Trim();
        if (user.Length == 0 || passwordBox.Text.Length == 0)
        {
            MessageBox.Show(this, "Enter your username (or email) and password.", "Sign in");
            return;
        }
        if (state != ConnectionState.Connected)
        {
            MessageBox.Show(this, "Connect to the server first.", "Sign in");
            return;
        }
        signInButton.Enabled = false;
        await GuardAsync(async () =>
        {
            var reply = EnsureOk(await client.RequestAsync(MessageTypes.Login, "", new LoginRequestDto(user, passwordBox.Text)));
            passwordBox.Clear();
            AppendLog(reply.Text);
            ApplyState(ConnectionState.SignedIn);
            await RefreshAllAsync();
        });
        if (state == ConnectionState.Connected)
            signInButton.Enabled = true;
    }

    private async Task RefreshAllAsync()
    {
        var trips = EnsureOk(await client.RequestAsync(MessageTypes.ListTrips)).ReadData<List<TripInfo>>() ?? new List<TripInfo>();
        tripsGrid.DataSource = trips;
        if (tripsGrid.Columns["Departure"] is { } departure)
            departure.DefaultCellStyle.Format = "dd MMM yyyy";
        if (tripsGrid.Columns["Price"] is { } price)
            price.DefaultCellStyle.Format = "N2";

        var clients = EnsureOk(await client.RequestAsync(MessageTypes.ListClients)).ReadData<List<ClientSummary>>() ?? new List<ClientSummary>();
        clientsCombo.DataSource = clients;
        clientsCombo.DisplayMember = nameof(ClientSummary.Label);
        AppendLog($"Loaded {trips.Count} trip(s) and {clients.Count} client(s).");
    }

    private TripInfo? SelectedTrip => tripsGrid.CurrentRow?.DataBoundItem as TripInfo;

    private async void AvailabilityButton_Click(object? sender, EventArgs e)
    {
        if (SelectedTrip is not { } trip)
        {
            MessageBox.Show(this, "Select a trip first.", "Check availability");
            return;
        }
        await GuardAsync(async () =>
        {
            var reply = EnsureOk(await client.RequestAsync(MessageTypes.Availability, trip.Id.ToString()));
            AppendLog(reply.Text);
            MessageBox.Show(this, reply.Text, "Availability", MessageBoxButtons.OK, MessageBoxIcon.Information);
        });
    }

    private async void BookButton_Click(object? sender, EventArgs e)
    {
        if (SelectedTrip is not { } trip)
        {
            MessageBox.Show(this, "Select a trip first.", "Request booking");
            return;
        }
        if (clientsCombo.SelectedItem is not ClientSummary traveler)
        {
            MessageBox.Show(this, "Select the client who is booking.", "Request booking");
            return;
        }
        int travelers = (int)travelersBox.Value;
        if (travelers > trip.AvailableSeats)
        {
            MessageBox.Show(this, $"Only {trip.AvailableSeats} seat(s) are available on this trip.", "Request booking");
            return;
        }
        bookButton.Enabled = false;
        try
        {
            await GuardAsync(async () =>
            {
                var reply = EnsureOk(await client.RequestAsync(MessageTypes.BookRequest, "",
                    new BookingRequestDto(traveler.Id, trip.Id, travelers, requestsBox.Text.Trim())));
                AppendLog(reply.Text);
                MessageBox.Show(this, reply.Text, "Booking", MessageBoxButtons.OK, MessageBoxIcon.Information);
                requestsBox.Clear();
                await RefreshAllAsync();
            });
        }
        finally
        {
            bookButton.Enabled = state == ConnectionState.SignedIn;
        }
    }

    // ------------------------------------------------------------------ Messages

    private async void ChatButton_Click(object? sender, EventArgs e)
    {
        string text = messageBox.Text.Trim();
        if (text.Length == 0)
        {
            MessageBox.Show(this, "Type a message first.", "Send");
            return;
        }
        if (state != ConnectionState.SignedIn)
        {
            MessageBox.Show(this, "Connect and sign in before sending messages.", "Send");
            return;
        }
        await GuardAsync(async () =>
        {
            var reply = EnsureOk(await client.RequestAsync(MessageTypes.Chat, text));
            AppendLog($"Me: {text}");
            AppendLog($"(server) {reply.Text}");
            messageBox.Clear();
        });
    }

    private async void EchoButton_Click(object? sender, EventArgs e)
    {
        string text = messageBox.Text.Trim();
        if (text.Length == 0)
        {
            MessageBox.Show(this, "Type a message first.", "Echo");
            return;
        }
        if (!client.IsConnected)
        {
            MessageBox.Show(this, "You are not connected to a server.", "Echo");
            return;
        }
        await GuardAsync(async () =>
        {
            AppendLog($"Sent: {text}");
            var reply = EnsureOk(await client.RequestAsync(MessageTypes.Echo, text));
            AppendLog($"Received: {reply.Text}");
            messageBox.Clear();
        });
    }

    /// <summary>Messages the server pushes without being asked (announcements, seat updates, other clients' chat).</summary>
    private void OnServerMessage(NetMessage message)
    {
        switch (message.Type)
        {
            case MessageTypes.Broadcast:
                AppendLog($"[Announcement from {message.Sender}] {message.Text}");
                break;
            case MessageTypes.Chat:
                AppendLog($"[{message.Sender}] {message.Text}");
                break;
            case MessageTypes.Notification:
                AppendLog($"[Update] {message.Text}");
                if (state == ConnectionState.SignedIn)
                    _ = GuardAsync(RefreshAllAsync); // keep the seat counts in the grid current
                break;
            case MessageTypes.ServerShutdown:
                AppendLog($"[Server] {message.Text}");
                break;
            default:
                AppendLog($"[{message.Type}] {message.Text}");
                break;
        }
    }
}
