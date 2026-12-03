using System.Data;
using TravelAgencyManagementSystem.Data;
using TravelAgencyManagementSystem.Forms;

namespace TravelAgencyManagementSystem.UserControls;

public partial class BookingsControl : UserControl
{
    private Account? account;
    internal event EventHandler? ReservationsChanged;

    public BookingsControl()
    {
        InitializeComponent();
        recordsPanel.Configure("Bookings at a glance", "Review reservations and connect travelers with their next trip.", "+  Create booking",
            "BookingId",
            new GridColumn("BookingNumber", "Booking ID", 95),
            new GridColumn("Client", "Client", 120),
            new GridColumn("Destination", "Destination", 115),
            new GridColumn("BookingDate", "Booking date", 95, "dd MMM yyyy"),
            new GridColumn("Travelers", "Travelers", 65),
            new GridColumn("TotalAmount", "Total (EGP)", 90, "N2"),
            new GridColumn("PaidAmount", "Paid (EGP)", 90, "N2"),
            new GridColumn("RemainingAmount", "Due (EGP)", 90, "N2"),
            new GridColumn("Status", "Status", 80));
        recordsPanel.SetGroupLabel("Destination", "All destinations");
        recordsPanel.SetStatusFilter("Confirmed", "Pending", "Cancelled");
        recordsPanel.SetActions(false, true);
        recordsPanel.SetDeleteText("Cancel booking");
        recordsPanel.FiltersChangedAsync = async () =>
        {
            if (account is { } actor)
                await RefreshAsync(actor);
        };
        recordsPanel.AddRequested += async (_, _) => await CreateAsync();
        recordsPanel.DeleteRequested += async (_, _) => await CancelAsync();
        recordsPanel.DetailsRequested += (_, _) => ShowDetails();
    }

    internal Task<bool> RefreshAsync(Account actor) => UiOperation.RunAsync(this, async () =>
    {
        account = actor;
        recordsPanel.SetWriteAccess(actor.Role is "Administrator" or "Agent");
        recordsPanel.SetGroupOptions(await AgencyStore.Current.LoadDestinationsAsync());
        var table = await AgencyStore.Current.SearchBookingsAsync(
            recordsPanel.SearchText, recordsPanel.GroupFilter, recordsPanel.StatusFilter);
        if (!IsDisposed)
            recordsPanel.BindTable(table);
    });

    private async Task CreateAsync()
    {
        if (account is not { } actor)
            return;
        List<Client> clients = [];
        List<Trip> trips = [];
        if (!await UiOperation.RunAsync(this, async () =>
        {
            clients = await AgencyStore.Current.LoadActiveClientsAsync();
            trips = await AgencyStore.Current.LoadBookableTripsAsync();
        }) || IsDisposed)
            return;

        if (clients.Count == 0 || trips.Count == 0)
        {
            MessageBox.Show(this, "Create an active client and an upcoming trip with available seats first.", "Create booking");
            return;
        }

        var client = RecordDialog.ChoiceInput("", clients.Select(item => $"{item.FullName} · {item.Email}").ToArray());
        var trip = RecordDialog.ChoiceInput("", trips.Select(item =>
            $"{item.Destination} · {item.DepartureDate:dd MMM yyyy} · {item.AvailableSeats} seats").ToArray());
        var date = new DateTimePicker { Format = DateTimePickerFormat.Short };
        var travelers = new NumericUpDown { Minimum = 1, Maximum = 1000, Value = 1 };
        var requests = RecordDialog.TextInput();
        requests.MaxLength = 500;
        var total = RecordDialog.TextInput();
        total.ReadOnly = true;
        void UpdateTotal() => total.Text = (trips[trip.SelectedIndex].Price * travelers.Value).ToString("N2");
        trip.SelectedIndexChanged += (_, _) => UpdateTotal();
        travelers.ValueChanged += (_, _) => UpdateTotal();
        UpdateTotal();

        var bookingNumber = "";
        using var dialog = new RecordDialog("Create booking", "Select a client and departure", false,
            ("Client", client), ("Trip", trip), ("Booking date", date), ("Travelers", travelers),
            ("Estimated total (EGP)", total), ("Special requests", requests));
        dialog.SaveAsync = async () =>
        {
            // Validate in the form before any database command runs.
            var selectedTrip = trips[trip.SelectedIndex];
            if (travelers.Value > selectedTrip.AvailableSeats)
                throw new ArgumentException($"Only {selectedTrip.AvailableSeats} seat(s) are available on this trip.");
            if (date.Value.Date > selectedTrip.DepartureDate.Date)
                throw new ArgumentException("The booking date must be on or before departure.");
            bookingNumber = await AgencyStore.Current.CreateBookingAsync(actor.Id, clients[client.SelectedIndex].Id,
                selectedTrip.Id, date.Value, (int)travelers.Value, requests.Text);
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            MessageBox.Show(this, $"Booking {bookingNumber} was created and the seats were reserved.", "Create booking",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            await AfterWriteAsync(actor);
        }
    }

    private async Task CancelAsync()
    {
        if (account is not { } actor || recordsPanel.SelectedRow is not { } row || recordsPanel.SelectedId is not { } id)
            return;
        if ((string)row["Status"] == "Cancelled")
        {
            MessageBox.Show(this, "This booking is already cancelled.", "Cancel booking");
            return;
        }
        if (MessageBox.Show(this, $"Cancel {row["BookingNumber"]} and release its seats?\n\n" +
                "The booking stays in the history with the status Cancelled.",
            "Cancel booking", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        if (await UiOperation.RunAsync(this, () => AgencyStore.Current.CancelBookingAsync(actor.Id, id)))
            await AfterWriteAsync(actor);
    }

    private async Task AfterWriteAsync(Account actor)
    {
        await RefreshAsync(actor);
        if (!IsDisposed)
            ReservationsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowDetails()
    {
        if (recordsPanel.SelectedRow is not { } row)
            return;
        // SpecialRequests is NULL in the database when empty; DataTable stores it as DBNull.Value.
        var requests = row["SpecialRequests"] is DBNull ? "" : (string)row["SpecialRequests"];
        using var dialog = new RecordDialog("Booking details", (string)row["BookingNumber"], true,
            ("Client", RecordDialog.TextInput((string)row["Client"])),
            ("Destination", RecordDialog.TextInput((string)row["Destination"])),
            ("Booking date", RecordDialog.TextInput(((DateTime)row["BookingDate"]).ToString("dd MMM yyyy"))),
            ("Departure", RecordDialog.TextInput(((DateTime)row["DepartureDate"]).ToString("dd MMM yyyy"))),
            ("Travelers", RecordDialog.TextInput(row["Travelers"].ToString()!)),
            ("Booking status", RecordDialog.TextInput((string)row["Status"])),
            ("Total (EGP)", RecordDialog.TextInput(((decimal)row["TotalAmount"]).ToString("N2"))),
            ("Paid (EGP)", RecordDialog.TextInput(((decimal)row["PaidAmount"]).ToString("N2"))),
            ("Remaining (EGP)", RecordDialog.TextInput(((decimal)row["RemainingAmount"]).ToString("N2"))),
            ("Payment status", RecordDialog.TextInput((string)row["PaymentStatus"])),
            ("Special requests", RecordDialog.TextInput(requests)));
        dialog.ShowDialog(this);
    }
}
