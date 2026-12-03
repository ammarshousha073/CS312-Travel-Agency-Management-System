
using System.Data;
using Microsoft.Data.SqlClient;

namespace TravelAgencyManagementSystem.Data;

internal sealed record ReportMonth(DateTime Month, decimal Revenue, int Bookings);
internal sealed record AgencyReport(decimal Revenue, int Bookings, int Clients, ReportMonth[] Months, DataTable Destinations);
internal sealed record DashboardSummary(int Trips, int Clients, int Bookings, decimal Revenue,
    DataTable RecentBookings, (string Month, decimal Revenue)[] MonthlyRevenue);

/// <summary>Dashboard and report figures. Every number comes from a SQL aggregate (COUNT, SUM, GROUP BY).</summary>
internal sealed partial class AgencyStore
{
    public async Task<DashboardSummary> LoadDashboardAsync()
    {
        int trips, clients, bookings;
        decimal revenue;
        // Several ExecuteScalar calls on one open connection.
        await using (var connection = await Db.OpenAsync())
        {
            trips = await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM Trips;");
            clients = await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM Clients;");
            bookings = await ScalarAsync<int>(connection, "SELECT COUNT(*) FROM Bookings;");
            revenue = await ScalarAsync<decimal>(connection, "SELECT SUM(Amount) FROM Payments;");
        }

        var recent = await Db.FillAsync("""
            SELECT TOP (6) b.BookingNumber, c.FullName AS Client, t.Destination, t.DepartureDate, b.Status
            FROM Bookings AS b
            JOIN Clients AS c ON c.ClientId = b.ClientId
            JOIN Trips   AS t ON t.TripId   = b.TripId
            ORDER BY b.BookingDate DESC, b.BookingId DESC;
            """);

        var firstMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-5);
        var revenueByMonth = await RevenueByMonthAsync(firstMonth, firstMonth.AddMonths(6));
        var monthly = Enumerable.Range(0, 6).Select(offset =>
        {
            var month = firstMonth.AddMonths(offset);
            return (month.ToString("MMM"), revenueByMonth.GetValueOrDefault((month.Year, month.Month)));
        }).ToArray();
        return new DashboardSummary(trips, clients, bookings, revenue, recent, monthly);
    }

    public async Task<AgencyReport> GenerateReportAsync(DateTime from, DateTime to)
    {
        var start = from.Date;
        var last = to.Date;
        if (last < start || last == DateTime.MaxValue.Date)
            throw new ArgumentException("Select a valid date range with the start on or before the end.");
        var end = last.AddDays(1);

        var revenue = await Db.ScalarAsync<decimal>("""
            SELECT SUM(Amount) FROM Payments WHERE PaymentDate >= @Start AND PaymentDate < @End;
            """, command => command.With("@Start", SqlDbType.DateTime2, start).With("@End", SqlDbType.DateTime2, end));

        int bookings, clients;
        var bookingsByMonth = new Dictionary<(int, int), int>();
        await using (var connection = await Db.OpenAsync())
        {
            await using (var command = new SqlCommand("""
                SELECT COUNT(*), COUNT(DISTINCT ClientId)
                FROM Bookings WHERE BookingDate BETWEEN @Start AND @Last;
                """, connection))
            {
                command.With("@Start", SqlDbType.Date, start).With("@Last", SqlDbType.Date, last);
                await using var reader = await command.ExecuteReaderAsync();
                await reader.ReadAsync();
                bookings = reader.GetInt32(0);
                clients = reader.GetInt32(1);
            }

            await using (var command = new SqlCommand("""
                SELECT YEAR(BookingDate), MONTH(BookingDate), COUNT(*)
                FROM Bookings WHERE BookingDate BETWEEN @Start AND @Last
                GROUP BY YEAR(BookingDate), MONTH(BookingDate);
                """, connection))
            {
                command.With("@Start", SqlDbType.Date, start).With("@Last", SqlDbType.Date, last);
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    bookingsByMonth[(reader.GetInt32(0), reader.GetInt32(1))] = reader.GetInt32(2);
            }
        }

        var revenueByMonth = await RevenueByMonthAsync(start, end);
        var firstMonth = new DateTime(start.Year, start.Month, 1);
        var monthCount = (last.Year - start.Year) * 12 + last.Month - start.Month + 1;
        var months = Enumerable.Range(0, monthCount).Select(offset =>
        {
            var month = firstMonth.AddMonths(offset);
            var key = (month.Year, month.Month);
            return new ReportMonth(month, revenueByMonth.GetValueOrDefault(key), bookingsByMonth.GetValueOrDefault(key));
        }).ToArray();

        var destinations = await Db.FillAsync("""
            SELECT t.Destination, COUNT(*) AS Bookings,
                   CAST(COUNT(*) * 1.0 / SUM(COUNT(*)) OVER () AS DECIMAL(5, 4)) AS Share
            FROM Bookings AS b JOIN Trips AS t ON t.TripId = b.TripId
            WHERE b.BookingDate BETWEEN @Start AND @Last
            GROUP BY t.Destination
            ORDER BY Bookings DESC, t.Destination;
            """, command => command.With("@Start", SqlDbType.Date, start).With("@Last", SqlDbType.Date, last));

        return new AgencyReport(revenue, bookings, clients, months, destinations);
    }

    private static async Task<Dictionary<(int Year, int Month), decimal>> RevenueByMonthAsync(DateTime start, DateTime end)
    {
        const string sql = """
            SELECT YEAR(PaymentDate), MONTH(PaymentDate), SUM(Amount)
            FROM Payments WHERE PaymentDate >= @Start AND PaymentDate < @End
            GROUP BY YEAR(PaymentDate), MONTH(PaymentDate);
            """;
        var result = new Dictionary<(int, int), decimal>();
        await using var connection = await Db.OpenAsync();
        await using var command = new SqlCommand(sql, connection)
            .With("@Start", SqlDbType.DateTime2, start).With("@End", SqlDbType.DateTime2, end);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result[(reader.GetInt32(0), reader.GetInt32(1))] = reader.GetDecimal(2);
        return result;
    }

    private static async Task<T> ScalarAsync<T>(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default! : (T)Convert.ChangeType(value, typeof(T));
    }
}
