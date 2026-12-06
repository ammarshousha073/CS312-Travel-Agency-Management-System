using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace TravelAgency.Server;

/// <summary>Reception server window: start/stop, connected clients, activity log and broadcast.</summary>
public sealed class ServerForm : Form
{
    private readonly AgencyServer server = new();
    private readonly TextBox addressBox = new() { Text = "127.0.0.1", Width = 130 };
    private readonly TextBox portBox = new() { Text = "5050", Width = 60 };
    private readonly Button startButton = new() { Text = "Start server", AutoSize = true };
    private readonly Button stopButton = new() { Text = "Stop server", AutoSize = true, Enabled = false };
    private readonly Label statusLabel = new() { Text = "Server stopped", AutoSize = true, ForeColor = Color.Firebrick };
    private readonly ListView clientsView = new()
    {
        View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Dock = DockStyle.Fill
    };
    private readonly TextBox logBox = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill,
        BackColor = Color.White, Font = new Font("Consolas", 9.5F)
    };
    private readonly TextBox broadcastBox = new() { Width = 380, PlaceholderText = "Announcement for all connected clients" };
    private readonly Button broadcastButton = new() { Text = "Broadcast", AutoSize = true, Enabled = false };
    private readonly Button disconnectButton = new() { Text = "Disconnect selected", AutoSize = true, Enabled = false };
    private readonly Label statsLabel = new() { Text = "Received: 0   Sent: 0", AutoSize = true };
    private bool closingConfirmed;

    public ServerForm()
    {
        Text = "Travel Agency - Reception Server";
        Font = new Font("Segoe UI", 9.5F);
        MinimumSize = new Size(900, 540);
        Size = new Size(1040, 640);
        StartPosition = FormStartPosition.CenterScreen;

        clientsView.Columns.Add("ID", 40);
        clientsView.Columns.Add("Endpoint", 140);
        clientsView.Columns.Add("User", 100);
        clientsView.Columns.Add("Connected", 70);

        var clientsGroup = new GroupBox { Text = "Connected clients", Dock = DockStyle.Fill, Padding = new Padding(8) };
        clientsGroup.Controls.Add(clientsView);
        var logGroup = new GroupBox { Text = "Server activity log", Dock = DockStyle.Fill, Padding = new Padding(8) };
        logGroup.Controls.Add(logBox);

        var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(10, 0, 10, 0) };
        center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        center.Controls.Add(clientsGroup, 0, 0);
        center.Controls.Add(logGroup, 1, 0);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(10), WrapContents = false };
        statsLabel.Margin = new Padding(12, 8, 0, 0);
        bottom.Controls.AddRange(new Control[] { broadcastBox, broadcastButton, disconnectButton, statsLabel });

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10), WrapContents = false };
        top.Controls.Add(new Label { Text = "Listen address:", AutoSize = true, Margin = new Padding(0, 7, 4, 0) });
        top.Controls.Add(addressBox);
        top.Controls.Add(new Label { Text = "Port:", AutoSize = true, Margin = new Padding(12, 7, 4, 0) });
        top.Controls.Add(portBox);
        startButton.Margin = new Padding(12, 2, 0, 0);
        top.Controls.Add(startButton);
        top.Controls.Add(stopButton);
        statusLabel.Margin = new Padding(14, 8, 0, 0);
        top.Controls.Add(statusLabel);

        // Docking order: the Fill control must be added first.
        Controls.Add(center);
        Controls.Add(bottom);
        Controls.Add(top);

        startButton.Click += StartButton_Click;
        stopButton.Click += StopButton_Click;
        broadcastButton.Click += BroadcastButton_Click;
        disconnectButton.Click += DisconnectButton_Click;
        clientsView.SelectedIndexChanged += (_, _) => disconnectButton.Enabled = server.IsRunning && clientsView.SelectedItems.Count > 0;
        FormClosing += ServerForm_FormClosing;

        // Server events come from background tasks; every handler hops to the UI thread first.
        server.Log += text => RunOnUi(() => AppendLog(text));
        server.ClientsChanged += list => RunOnUi(() => ShowClients(list));
        server.RunningChanged += running => RunOnUi(() => ApplyRunningState(running));
    }

    /// <summary>Thread-safe UI update: runs now on the UI thread, otherwise posts with BeginInvoke.</summary>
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

    private void AppendLog(string line)
    {
        logBox.AppendText(line + Environment.NewLine);
        if (logBox.TextLength > 200_000)
            logBox.Text = logBox.Text[^100_000..];
        var (received, sent) = server.GetStats();
        statsLabel.Text = $"Received: {received}   Sent: {sent}";
    }

    private void ShowClients(IReadOnlyList<ClientSnapshot> list)
    {
        int? selected = clientsView.SelectedItems.Count > 0 ? (int?)clientsView.SelectedItems[0].Tag : null;
        clientsView.BeginUpdate();
        clientsView.Items.Clear();
        foreach (var client in list)
        {
            var item = new ListViewItem(new[] { client.Id.ToString(), client.Endpoint, client.User, client.ConnectedAt.ToString("HH:mm:ss") })
            {
                Tag = client.Id,
                Selected = client.Id == selected
            };
            clientsView.Items.Add(item);
        }
        clientsView.EndUpdate();
        disconnectButton.Enabled = server.IsRunning && clientsView.SelectedItems.Count > 0;
        statusLabel.Text = server.IsRunning ? $"Listening - {list.Count} client(s)" : "Server stopped";
    }

    private void ApplyRunningState(bool running)
    {
        startButton.Enabled = !running;
        stopButton.Enabled = running;
        addressBox.Enabled = !running;
        portBox.Enabled = !running;
        broadcastButton.Enabled = running;
        disconnectButton.Enabled = running && clientsView.SelectedItems.Count > 0;
        statusLabel.Text = running ? "Listening - 0 client(s)" : "Server stopped";
        statusLabel.ForeColor = running ? Color.SeaGreen : Color.Firebrick;
    }

    private bool TryReadEndpoint(out IPAddress address, out int port)
    {
        address = IPAddress.Loopback;
        port = 0;
        string text = addressBox.Text.Trim();
        if (text.Length == 0)
        {
            MessageBox.Show(this, "Enter the address to listen on (for example 127.0.0.1 or 0.0.0.0).", "Start server");
            return false;
        }
        if (text.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            address = IPAddress.Loopback;
        else if (!IPAddress.TryParse(text, out address!))
        {
            MessageBox.Show(this, $"'{text}' is not a valid IP address.", "Start server");
            return false;
        }
        if (!int.TryParse(portBox.Text.Trim(), out port) || port is < 1 or > 65535)
        {
            MessageBox.Show(this, "Enter a port number between 1 and 65535.", "Start server");
            return false;
        }
        return true;
    }

    private void StartButton_Click(object? sender, EventArgs e)
    {
        if (server.IsRunning)
        {
            MessageBox.Show(this, "The server is already running.", "Start server");
            return;
        }
        if (!TryReadEndpoint(out var address, out int port))
            return;
        try
        {
            server.Start(address, port);
        }
        catch (SocketException error) when (error.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            AppendLog($"{DateTime.Now:HH:mm:ss}  Cannot start: port {port} is already in use.");
            MessageBox.Show(this, $"Port {port} is already in use. Choose another port or stop the other program.", "Start server");
        }
        catch (SocketException error)
        {
            AppendLog($"{DateTime.Now:HH:mm:ss}  Cannot start: {error.Message}");
            MessageBox.Show(this, $"The server could not start: {error.Message}", "Start server");
        }
    }

    private async void StopButton_Click(object? sender, EventArgs e)
    {
        stopButton.Enabled = false;
        try
        {
            await server.StopAsync();
        }
        catch (Exception error)
        {
            Trace.TraceError("Stop failed: {0}", error);
            AppendLog($"{DateTime.Now:HH:mm:ss}  Stop failed: {error.Message}");
        }
        finally
        {
            ApplyRunningState(server.IsRunning);
        }
    }

    private async void BroadcastButton_Click(object? sender, EventArgs e)
    {
        string text = broadcastBox.Text.Trim();
        if (text.Length == 0)
        {
            MessageBox.Show(this, "Type the announcement first.", "Broadcast");
            return;
        }
        if (!server.IsRunning)
        {
            MessageBox.Show(this, "Start the server before broadcasting.", "Broadcast");
            return;
        }
        broadcastButton.Enabled = false;
        try
        {
            await server.BroadcastAnnouncementAsync(text);
            broadcastBox.Clear();
        }
        catch (InvalidOperationException error)
        {
            MessageBox.Show(this, error.Message, "Broadcast");
        }
        catch (OperationCanceledException)
        {
            AppendLog($"{DateTime.Now:HH:mm:ss}  Broadcast cancelled because the server is stopping.");
        }
        finally
        {
            broadcastButton.Enabled = server.IsRunning;
        }
    }

    private void DisconnectButton_Click(object? sender, EventArgs e)
    {
        if (clientsView.SelectedItems.Count == 0)
        {
            MessageBox.Show(this, "Select a client first.", "Disconnect");
            return;
        }
        if (!server.DisconnectClient((int)clientsView.SelectedItems[0].Tag!))
            AppendLog($"{DateTime.Now:HH:mm:ss}  The selected client is already gone.");
    }

    private async void ServerForm_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (closingConfirmed || !server.IsRunning)
            return;
        // Stop the listener and close every connection first, then close the window again.
        e.Cancel = true;
        Enabled = false;
        try
        {
            await server.StopAsync();
        }
        catch (Exception error)
        {
            Trace.TraceError("Shutdown failed: {0}", error);
        }
        finally
        {
            closingConfirmed = true;
            Close();
        }
    }
}
