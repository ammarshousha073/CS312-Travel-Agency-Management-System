using TravelAgencyManagementSystem.Data;
using TravelAgencyManagementSystem.Forms;
using TravelAgencyManagementSystem.Styling;

namespace TravelAgencyManagementSystem.UserControls;

/// <summary>
/// Background operations page: CSV export and client import run on the thread pool (Task.Run); the booking analysis
/// runs on a dedicated worker Thread (new Thread + Start). Every operation reports real progress through
/// Progress&lt;T&gt;, can be cancelled with a CancellationTokenSource and never blocks the UI thread.
/// </summary>
public sealed class DataToolsControl : UserControl
{
    private readonly object gate = new(); // guards "an operation is already running"
    private bool busy;
    private Account? account;
    private CancellationTokenSource? cts;

    private readonly ComboBox tableCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly Button exportButton = new() { Text = "Export to CSV...", AutoSize = true };
    private readonly Button importButton = new() { Text = "Import clients from CSV...", AutoSize = true };
    private readonly Button analyzeButton = new() { Text = "Analyze bookings", AutoSize = true };
    private readonly DataGridView resultsGrid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
    };
    private readonly Button cancelButton = new() { Text = "Cancel", AutoSize = true, Enabled = false };
    private readonly ProgressBar progressBar = new() { Dock = DockStyle.Fill, Minimum = 0, Maximum = 100 };
    private readonly Label percentLabel = new() { Text = "0%", AutoSize = true };
    private readonly Label stateLabel = new() { Text = "Ready", AutoSize = true, Font = new Font("Segoe UI", 10F, FontStyle.Bold) };
    private readonly Label detailLabel = new() { Text = "Choose an operation.", AutoSize = true, ForeColor = AppTheme.SecondaryText };
    private readonly ListBox logList = new() { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };

    public DataToolsControl()
    {
        BackColor = AppTheme.Background;
        Padding = new Padding(4);

        tableCombo.Items.AddRange(AgencyStore.ExportTables.Cast<object>().ToArray());
        tableCombo.SelectedIndex = 0;
        AppTheme.StylePrimaryButton(exportButton);
        AppTheme.StylePrimaryButton(importButton);
        AppTheme.StylePrimaryButton(analyzeButton);
        AppTheme.StyleSecondaryButton(cancelButton);
        exportButton.Click += ExportButton_Click;
        importButton.Click += ImportButton_Click;
        analyzeButton.Click += AnalyzeButton_Click;
        cancelButton.Click += CancelButton_Click;
        Disposed += (_, _) => cts?.Cancel(); // leaving the application must not leave a worker running

        var exportRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        exportRow.Controls.Add(new Label { Text = "Table:", AutoSize = true, Margin = new Padding(0, 8, 6, 0) });
        exportRow.Controls.Add(tableCombo);
        exportRow.Controls.Add(exportButton);
        var exportGroup = new GroupBox { Text = "Export", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(12) };
        exportGroup.Controls.Add(exportRow);

        var importGroup = new GroupBox { Text = "Import", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(12) };
        var importRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        importRow.Controls.Add(importButton);
        importRow.Controls.Add(new Label
        {
            Text = "CSV header: FullName, Phone, Email, Nationality [, PassportOrId, Address, Notes]. Duplicate emails are skipped.",
            AutoSize = true, Margin = new Padding(12, 8, 0, 0), ForeColor = AppTheme.SecondaryText
        });
        importGroup.Controls.Add(importRow);

        var analysisRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
        analysisRow.Controls.Add(analyzeButton);
        analysisRow.Controls.Add(new Label
        {
            Text = "Reads every booking on a dedicated worker thread and totals bookings, seats and amounts per destination.",
            AutoSize = true, Margin = new Padding(12, 8, 0, 0), ForeColor = AppTheme.SecondaryText
        });
        var resultsHost = new Panel { Dock = DockStyle.Top, Height = 240, Padding = new Padding(0, 8, 0, 0) };
        resultsHost.Controls.Add(resultsGrid);
        var analysisGroup = new GroupBox { Text = "Booking analysis", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(12) };
        analysisGroup.Controls.Add(resultsHost);
        analysisGroup.Controls.Add(analysisRow);

        var statusRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
        statusRow.Controls.Add(stateLabel);
        statusRow.Controls.Add(percentLabel);
        statusRow.Controls.Add(detailLabel);
        percentLabel.Margin = new Padding(16, 3, 0, 0);
        detailLabel.Margin = new Padding(16, 4, 0, 0);

        var progressLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, AutoSize = true };
        progressLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        progressLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        progressBar.Height = 24;
        progressBar.Margin = new Padding(0, 4, 12, 4);
        progressLayout.Controls.Add(progressBar, 0, 0);
        progressLayout.Controls.Add(cancelButton, 1, 0);
        progressLayout.Controls.Add(statusRow, 0, 1);
        progressLayout.SetColumnSpan(statusRow, 2);
        var progressGroup = new GroupBox { Text = "Operation status", Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(12) };
        progressGroup.Controls.Add(progressLayout);

        var logGroup = new GroupBox { Text = "Activity", Dock = DockStyle.Fill, Padding = new Padding(12) };
        logGroup.Controls.Add(logList);

        // Docking order: Fill first, then the top groups from the bottom-most up.
        Controls.Add(logGroup);
        Controls.Add(progressGroup);
        Controls.Add(analysisGroup);
        Controls.Add(importGroup);
        Controls.Add(exportGroup);
    }

    /// <summary>Called when the page is opened. Only Administrator and Agent accounts may import clients.</summary>
    internal void Configure(Account actor)
    {
        account = actor;
        ApplyButtons();
    }

    // ------------------------------------------------------------------ Actions

    private async void ExportButton_Click(object? sender, EventArgs e)
    {
        if (tableCombo.SelectedItem is not string table)
        {
            MessageBox.Show(this, "Select a table to export.", "Export");
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Title = $"Export {table}", Filter = "CSV files (*.csv)|*.csv", FileName = $"{table}-{DateTime.Now:yyyyMMdd-HHmm}.csv"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        string path = dialog.FileName;

        await RunOperationAsync($"Export {table}", async (progress, token) =>
        {
            // Task.Run keeps the read loop and file writing off the UI thread.
            int rows = await Task.Run(() => AgencyStore.Current.ExportCsvAsync(table, path, progress, token), token);
            return $"Exported {rows} row(s) from {table} to {path}";
        });
    }

    private async void ImportButton_Click(object? sender, EventArgs e)
    {
        if (account is not { } actor || actor.Role is not ("Administrator" or "Agent"))
        {
            MessageBox.Show(this, "Only administrators and agents can import clients.", "Import");
            return;
        }
        using var dialog = new OpenFileDialog { Title = "Import clients", Filter = "CSV files (*.csv)|*.csv" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        string path = dialog.FileName;

        await RunOperationAsync("Import clients", async (progress, token) =>
        {
            var summary = await Task.Run(() => AgencyStore.Current.ImportClientsAsync(actor.Id, path, progress, token), token);
            foreach (var sample in summary.InvalidSamples)
                AppendLog("Skipped - " + sample);
            return $"Import finished: {summary.Inserted} added, {summary.Duplicates} duplicate(s) skipped, {summary.Invalid} invalid row(s) ignored (of {summary.Total}).";
        });
    }

    private async void AnalyzeButton_Click(object? sender, EventArgs e)
    {
        resultsGrid.DataSource = null;
        await RunOperationAsync("Booking analysis", async (progress, token) =>
        {
            // Not Task.Run: the store starts its own Thread and returns a Task we can await without blocking.
            var analysis = await AgencyStore.Current.AnalyzeBookingsOnThreadAsync(progress, token);
            ShowAnalysis(analysis); // back on the UI thread after the await
            return $"Analysis finished: {analysis.TotalBookings} booking(s), {analysis.Destinations.Count} destination(s).";
        });
    }

    private void ShowAnalysis(BookingAnalysis analysis)
    {
        if (InvokeRequired)
        {
            Invoke(() => ShowAnalysis(analysis));
            return;
        }
        resultsGrid.DataSource = analysis.Destinations
            .Select(item => new
            {
                item.Destination,
                item.Bookings,
                item.Cancelled,
                item.Travelers,
                Booked = item.BookedAmount.ToString("N2"),
                Collected = item.CollectedAmount.ToString("N2"),
                Outstanding = item.Outstanding.ToString("N2")
            })
            .ToList();
    }

    private void CancelButton_Click(object? sender, EventArgs e)
    {
        if (cts is null)
            return;
        cts.Cancel();
        cancelButton.Enabled = false;
        SetState("Cancelling", "Waiting for the operation to stop...");
    }

    /// <summary>Common lifecycle: Ready -> Processing -> Completed / Cancelled / Failed, then restore the controls.</summary>
    private async Task RunOperationAsync(string name, Func<IProgress<TransferProgress>, CancellationToken, Task<string>> work)
    {
        lock (gate)
        {
            if (busy)
            {
                MessageBox.Show(this, "Another operation is still running. Wait for it or cancel it first.", name);
                return;
            }
            busy = true;
        }

        using var source = new CancellationTokenSource();
        cts = source;
        ResetProgress();
        SetState("Processing", name + " started.");
        AppendLog(name + " started.");
        ApplyButtons();

        // Created on the UI thread, so OnProgress always runs on the UI thread.
        var progress = new Progress<TransferProgress>(OnProgress);
        try
        {
            string result = await work(progress, source.Token);
            SetState("Completed", result);
            AppendLog(result);
            progressBar.Value = 100;
            percentLabel.Text = "100%";
        }
        catch (OperationCanceledException)
        {
            SetState("Cancelled", name + " was cancelled. Nothing was saved or changed.");
            AppendLog(name + " cancelled.");
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("{0} failed: {1}", name, error);
            var (title, message) = UiOperation.Describe(error);
            SetState("Failed", message);
            AppendLog($"{name} failed: {message}");
            if (!IsDisposed)
                MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            cts = null;
            lock (gate)
                busy = false;
            if (!IsDisposed)
                ApplyButtons();
        }
    }

    // ------------------------------------------------------------------ Thread-safe UI updates

    private void OnProgress(TransferProgress progress)
    {
        progressBar.Value = Math.Clamp(progress.Percent, 0, 100);
        percentLabel.Text = progress.Percent + "%";
        detailLabel.Text = progress.Message;
        AppendLog(progress.Message);
    }

    private void ResetProgress()
    {
        progressBar.Value = 0;
        percentLabel.Text = "0%";
    }

    private void SetState(string state, string detail)
    {
        if (InvokeRequired)
        {
            Invoke(() => SetState(state, detail));
            return;
        }
        stateLabel.Text = state;
        stateLabel.ForeColor = state switch
        {
            "Completed" => Color.FromArgb(21, 128, 103),
            "Cancelled" or "Cancelling" => Color.FromArgb(166, 111, 20),
            "Failed" => Color.FromArgb(183, 65, 77),
            _ => AppTheme.Text
        };
        detailLabel.Text = detail;
    }

    private void AppendLog(string text)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => AppendLog(text));
            return;
        }
        // Progress updates can repeat the same status; skip an identical consecutive line.
        if (logList.Items.Count > 0 && logList.Items[logList.Items.Count - 1] is string last && last.EndsWith(text))
            return;
        logList.Items.Add($"{DateTime.Now:HH:mm:ss}  {text}");
        if (logList.Items.Count > 500)
            logList.Items.RemoveAt(0);
        logList.TopIndex = logList.Items.Count - 1;
    }

    private void ApplyButtons()
    {
        bool idle;
        lock (gate)
            idle = !busy;
        exportButton.Enabled = idle;
        tableCombo.Enabled = idle;
        analyzeButton.Enabled = idle;
        importButton.Enabled = idle && account?.Role is "Administrator" or "Agent";
        cancelButton.Enabled = !idle;
    }
}
