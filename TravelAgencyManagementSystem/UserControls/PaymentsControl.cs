using TravelAgencyManagementSystem.Data;
using TravelAgencyManagementSystem.Forms;

namespace TravelAgencyManagementSystem.UserControls;

public partial class PaymentsControl : UserControl
{
    private Account? account;
    internal event EventHandler? ReservationsChanged;

    public PaymentsControl()
    {
        InitializeComponent();
        recordsPanel.Configure("Payments overview", "Review EGP payments, outstanding balances, and receipts.", "+  Register payment",
            "PaymentId",
            new GridColumn("PaymentNumber", "Payment ID", 95),
            new GridColumn("BookingNumber", "Booking ID", 95),
            new GridColumn("Client", "Client", 125),
            new GridColumn("Amount", "Amount", 90, "N2"),
            new GridColumn("PaymentMethod", "Method", 95),
            new GridColumn("PaymentDate", "Payment date", 95, "dd MMM yyyy"),
            new GridColumn("ReceiptReference", "Receipt", 95),
            new GridColumn("Status", "Status", 70));
        recordsPanel.SetGroupLabel("Method", "All methods");
        recordsPanel.SetGroupOptions(AgencyStore.PaymentMethods);
        recordsPanel.SetStatusFilter("Paid", "Partial");
        recordsPanel.SetActions(false, false);
        recordsPanel.SetSummary(("Total paid", "—"), ("Remaining balance", "—"));
        recordsPanel.FiltersChangedAsync = async () =>
        {
            if (account is { } actor)
                await RefreshAsync(actor);
        };
        recordsPanel.AddRequested += async (_, _) => await RegisterAsync();
        recordsPanel.DetailsRequested += (_, _) => ShowDetails();
    }

    internal Task<bool> RefreshAsync(Account actor) => UiOperation.RunAsync(this, async () =>
    {
        account = actor;
        recordsPanel.SetWriteAccess(actor.Role is "Administrator" or "Accountant");
        var table = await AgencyStore.Current.SearchPaymentsAsync(
            recordsPanel.SearchText, recordsPanel.GroupFilter, recordsPanel.StatusFilter);
        var totals = await AgencyStore.Current.LoadPaymentTotalsAsync();
        if (IsDisposed)
            return;
        recordsPanel.BindTable(table);
        recordsPanel.SetSummary(("Total paid", $"EGP {totals.Received:N2}"),
            ("Remaining balance", $"EGP {totals.Outstanding:N2}"));
    });

    private async Task RegisterAsync()
    {
        if (account is not { } actor)
            return;
        List<PayableBooking> available = [];
        if (!await UiOperation.RunAsync(this, async () => available = await AgencyStore.Current.LoadPayableBookingsAsync())
            || IsDisposed)
            return;
        if (available.Count == 0)
        {
            MessageBox.Show(this, "There are no active bookings with an outstanding balance.", "Register payment");
            return;
        }

        var booking = RecordDialog.ChoiceInput("", available.Select(row => $"{row.Client} · {row.BookingNumber}").ToArray());
        var total = RecordDialog.TextInput();
        var paid = RecordDialog.TextInput();
        var due = RecordDialog.TextInput();
        total.ReadOnly = paid.ReadOnly = due.ReadOnly = true;
        var amount = new NumericUpDown { DecimalPlaces = 2, Minimum = 0, ThousandsSeparator = true };
        var method = RecordDialog.ChoiceInput("", AgencyStore.PaymentMethods.ToArray());
        void UpdateBalance()
        {
            var selected = available[booking.SelectedIndex];
            total.Text = selected.TotalAmount.ToString("N2");
            paid.Text = selected.PaidAmount.ToString("N2");
            due.Text = selected.RemainingAmount.ToString("N2");
            amount.Maximum = selected.RemainingAmount;
            amount.Value = 0;
        }
        booking.SelectedIndexChanged += (_, _) => UpdateBalance();
        UpdateBalance();

        var paymentNumber = "";
        using var dialog = new RecordDialog("Register payment", "Record a payment received by the agency", false,
            ("Booking", booking), ("Total (EGP)", total), ("Already paid (EGP)", paid), ("Remaining (EGP)", due),
            ("Payment amount (EGP)", amount), ("Payment method", method));
        dialog.SaveAsync = async () =>
        {
            if (amount.Value <= 0)
                throw new ArgumentException("Enter a payment amount greater than zero.");
            paymentNumber = await AgencyStore.Current.RegisterPaymentAsync(actor.Id,
                available[booking.SelectedIndex].Id, amount.Value, method.Text);
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            MessageBox.Show(this, $"Payment {paymentNumber} was recorded.", "Register payment",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            await RefreshAsync(actor);
            if (!IsDisposed)
                ReservationsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ShowDetails()
    {
        if (recordsPanel.SelectedRow is not { } row)
            return;
        using var dialog = new RecordDialog("Payment details", (string)row["PaymentNumber"], true,
            ("Booking number", RecordDialog.TextInput((string)row["BookingNumber"])),
            ("Client", RecordDialog.TextInput((string)row["Client"])),
            ("Amount (EGP)", RecordDialog.TextInput(((decimal)row["Amount"]).ToString("N2"))),
            ("Payment date", RecordDialog.TextInput(((DateTime)row["PaymentDate"]).ToString("dd MMM yyyy HH:mm"))),
            ("Payment method", RecordDialog.TextInput((string)row["PaymentMethod"])),
            ("Payment status", RecordDialog.TextInput((string)row["Status"])),
            ("Receipt reference", RecordDialog.TextInput((string)row["ReceiptReference"])));
        dialog.ShowDialog(this);
    }
}
