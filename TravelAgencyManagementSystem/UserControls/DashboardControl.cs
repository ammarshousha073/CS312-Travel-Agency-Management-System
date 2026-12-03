using TravelAgencyManagementSystem.Data;
using TravelAgencyManagementSystem.Forms;
using TravelAgencyManagementSystem.Styling;

namespace TravelAgencyManagementSystem.UserControls;

public partial class DashboardControl : UserControl
{
    public DashboardControl()
    {
        InitializeComponent();
        ShowMetrics("—", "—", "—", "—");
        revenueChart.Visible = false;
        sampleDataLabel.Text = "Loading SQL Server records…";
        ConfigureBookingsTable();
    }

    internal Task<bool> RefreshAsync() => UiOperation.RunAsync(this, async () =>
    {
        // Counts and revenue come from ExecuteScalar (COUNT / SUM); recent bookings from SqlDataAdapter.
        var summary = await AgencyStore.Current.LoadDashboardAsync();
        if (IsDisposed)
            return;

        ShowMetrics(summary.Trips.ToString("N0"), summary.Clients.ToString("N0"),
            summary.Bookings.ToString("N0"), $"EGP {summary.Revenue:N2}");
        bookingsGrid.DataSource = summary.RecentBookings;
        bookingsGrid.ClearSelection();
        revenueChart.SetRevenue(summary.MonthlyRevenue);
        revenueChart.Visible = true;
        sampleDataLabel.Text = summary.Bookings == 0 ? "No bookings recorded yet." : "SQL Server records";
    });

    private void ShowMetrics(string trips, string clients, string bookings, string revenue)
    {
        while (metricsLayout.Controls.Count > 0)
            metricsLayout.Controls[0].Dispose();
        AddMetricCard("Total trips", trips, "All stored trips", "\uE709");
        AddMetricCard("Total clients", clients, "All stored clients", "\uE716");
        AddMetricCard("Total bookings", bookings, "Includes cancellations", "\uE8F1");
        AddMetricCard("Total revenue", revenue, "Recorded payments", "\uE8C7");
    }

    private void AddMetricCard(string title, string value, string caption, string symbol)
    {
        metricsLayout.Controls.Add(new MetricCard(title, value, caption, symbol)
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, metricsLayout.Controls.Count == 3 ? 0 : 14, 0)
        });
    }
    private void ConfigureBookingsTable()
    {
        AppTheme.StyleGrid(bookingsGrid);
        bookingsGrid.RowTemplate.Height = 39;
        bookingsGrid.ColumnHeadersHeight = 38;
        bookingsGrid.AutoGenerateColumns = false;
        AddBoundColumn("BookingNumber", "Booking ID");
        AddBoundColumn("Client", "Client");
        AddBoundColumn("Destination", "Destination");
        AddBoundColumn("DepartureDate", "Departure").DefaultCellStyle.Format = "dd MMM yyyy";
        AddBoundColumn("Status", "Status");
        bookingsGrid.Columns[0].FillWeight = 85;
        bookingsGrid.Columns[1].FillWeight = 125;
        bookingsGrid.Columns[2].FillWeight = 105;
        bookingsGrid.Columns[3].FillWeight = 100;
        bookingsGrid.Columns[4].FillWeight = 95;
        bookingsGrid.ClearSelection();
    }

    private DataGridViewColumn AddBoundColumn(string field, string header)
    {
        var column = new DataGridViewTextBoxColumn { Name = field, DataPropertyName = field, HeaderText = header };
        bookingsGrid.Columns.Add(column);
        return column;
    }

    private void BookingsGrid_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.ColumnIndex != 4 || e.CellStyle is null)
            return;

        e.CellStyle.ForeColor = e.Value?.ToString() switch
        {
            "Confirmed" => Color.FromArgb(21, 128, 103),
            "Pending" => Color.FromArgb(166, 111, 20),
            "Cancelled" => Color.FromArgb(183, 65, 77),
            _ => AppTheme.Text
        };
        e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
    }

    private void Card_Paint(object? sender, PaintEventArgs e)
    {
        if (sender is not Control card)
            return;
        using var border = new Pen(AppTheme.Border);
        e.Graphics.DrawRectangle(border, 0, 0, card.Width - 1, card.Height - 1);
    }
}

