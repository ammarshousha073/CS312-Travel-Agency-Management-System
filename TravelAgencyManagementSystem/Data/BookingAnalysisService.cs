using Microsoft.Data.SqlClient;

namespace TravelAgencyManagementSystem.Data;

/// <summary>Statistics for one destination, computed from every booking row.</summary>
internal sealed record DestinationStats(
    string Destination, int Bookings, int Cancelled, int Travelers, decimal BookedAmount, decimal CollectedAmount, decimal Outstanding);

internal sealed record BookingAnalysis(int TotalBookings, IReadOnlyList<DestinationStats> Destinations);

/// <summary>
/// Booking analysis that runs on a dedicated worker Thread (created with new Thread and Start()).
/// The thread reads every booking with blocking ADO.NET calls and aggregates per-destination statistics,
/// so the UI thread never waits on the database. The result is handed back to async code through a
/// TaskCompletionSource, so the caller can simply await it.
/// </summary>
internal sealed partial class AgencyStore
{
    /// <summary>Starts the analysis on a new background Thread and returns a Task that completes with its result.</summary>
    public Task<BookingAnalysis> AnalyzeBookingsOnThreadAsync(IProgress<TransferProgress> progress, CancellationToken ct)
    {
        var completion = new TaskCompletionSource<BookingAnalysis>(TaskCreationOptions.RunContinuationsAsynchronously);

        var worker = new Thread(() =>
        {
            // Everything that can fail is caught here: an exception escaping a Thread would crash the process.
            try
            {
                completion.SetResult(AnalyzeBookings(progress, ct));
            }
            catch (OperationCanceledException)
            {
                completion.SetCanceled(ct);
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        })
        {
            Name = "Booking analysis worker",
            IsBackground = true // closing the application does not wait for this thread
        };
        worker.Start();
        return completion.Task;
    }

    /// <summary>Runs on the worker thread. Blocking calls are fine here; they never run on the UI thread.</summary>
    private static BookingAnalysis AnalyzeBookings(IProgress<TransferProgress> progress, CancellationToken ct)
    {
        var thread = Thread.CurrentThread;
        progress.Report(new TransferProgress(0, 0,
            $"Running on worker thread \"{thread.Name}\" (id {thread.ManagedThreadId}, background: {thread.IsBackground})."));

        using var connection = new SqlConnection(Db.ConnectionString);
        connection.Open();
        ct.ThrowIfCancellationRequested();

        int total;
        using (var count = new SqlCommand("SELECT COUNT(*) FROM Bookings;", connection))
            total = (int)count.ExecuteScalar();

        const string select = """
            SELECT t.Destination, b.Status, b.Travelers, b.TotalAmount, b.PaidAmount, b.RemainingAmount
            FROM Bookings AS b
            JOIN Trips AS t ON t.TripId = b.TripId
            ORDER BY b.BookingId;
            """;
        using var command = new SqlCommand(select, connection);
        // Cooperative cancellation: a Cancel request also stops a query that is still running on the server.
        using var registration = ct.Register(command.Cancel);

        // Local to this thread, so it needs no lock.
        var byDestination = new Dictionary<string, Accumulator>(StringComparer.OrdinalIgnoreCase);
        int processed = 0;
        try
        {
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                ct.ThrowIfCancellationRequested();
                string destination = reader.GetString(0);
                if (!byDestination.TryGetValue(destination, out var stats))
                    byDestination[destination] = stats = new Accumulator(destination);

                stats.Bookings++;
                if (reader.GetString(1) == "Cancelled")
                    stats.Cancelled++;
                else
                {
                    // Seats, booked value and outstanding balance only count bookings that are still active.
                    stats.Travelers += reader.GetInt32(2);
                    stats.Booked += reader.GetDecimal(3);
                    stats.Outstanding += reader.GetDecimal(5);
                }
                stats.Collected += reader.GetDecimal(4);

                processed++;
                if (processed % 5 == 0 || processed == total)
                    progress.Report(new TransferProgress(processed, total, $"Analyzed {processed} of {total} booking(s)..."));
            }
        }
        catch (SqlException) when (ct.IsCancellationRequested)
        {
            // SqlClient reports a cancelled command as a SqlException.
            throw new OperationCanceledException(ct);
        }
        ct.ThrowIfCancellationRequested();

        var destinations = byDestination.Values
            .Select(item => new DestinationStats(item.Destination, item.Bookings, item.Cancelled, item.Travelers,
                item.Booked, item.Collected, item.Outstanding))
            .OrderByDescending(item => item.CollectedAmount)
            .ThenBy(item => item.Destination)
            .ToList();
        progress.Report(new TransferProgress(processed, Math.Max(total, processed),
            $"Analyzed {processed} booking(s) across {destinations.Count} destination(s)."));
        return new BookingAnalysis(processed, destinations);
    }

    private sealed class Accumulator(string destination)
    {
        public string Destination { get; } = destination;
        public int Bookings, Cancelled, Travelers;
        public decimal Booked, Collected, Outstanding;
    }
}
