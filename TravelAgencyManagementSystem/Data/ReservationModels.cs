namespace TravelAgencyManagementSystem.Data;

/// <summary>A booking that still has a balance, shown in the Register payment dialog.</summary>
internal sealed record PayableBooking(int Id, string BookingNumber, string Client,
    decimal TotalAmount, decimal PaidAmount, decimal RemainingAmount);

/// <summary>Totals for the Payments page, read with ExecuteScalar.</summary>
internal sealed record PaymentTotals(decimal Received, decimal Outstanding);
