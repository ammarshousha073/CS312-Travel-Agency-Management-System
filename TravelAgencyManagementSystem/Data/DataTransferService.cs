using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace TravelAgencyManagementSystem.Data;

/// <summary>Progress of a long-running transfer. Processed/Total are real row counts, not simulated values.</summary>
internal sealed record TransferProgress(int Processed, int Total, string Message)
{
    public int Percent => Total <= 0 ? 0 : (int)Math.Min(100L, Processed * 100L / Total);
}

internal sealed record ImportSummary(int Inserted, int Duplicates, int Invalid, int Total, IReadOnlyList<string> InvalidSamples);

/// <summary>
/// Long-running data operations that run off the UI thread: CSV export (streaming read) and CSV import
/// (one transaction, rolled back when cancelled). Both report progress and honour a CancellationToken.
/// </summary>
internal sealed partial class AgencyStore
{
    public static IReadOnlyList<string> ExportTables { get; } = Array.AsReadOnly(new[] { "Bookings", "Payments", "Clients" });

    // ------------------------------------------------------------------ Export

    public async Task<int> ExportCsvAsync(string table, string path, IProgress<TransferProgress> progress, CancellationToken ct)
    {
        var (countSql, selectSql) = table switch
        {
            "Bookings" => ("SELECT COUNT(*) FROM Bookings;", """
                SELECT b.BookingNumber, c.FullName AS Client, t.Destination, b.BookingDate, b.Travelers,
                       b.TotalAmount, b.PaidAmount, b.RemainingAmount, b.Status
                FROM Bookings AS b
                JOIN Clients AS c ON c.ClientId = b.ClientId
                JOIN Trips   AS t ON t.TripId   = b.TripId
                ORDER BY b.BookingId;
                """),
            "Payments" => ("SELECT COUNT(*) FROM Payments;", """
                SELECT p.PaymentNumber, b.BookingNumber, c.FullName AS Client, p.Amount, p.PaymentMethod,
                       p.PaymentDate, p.ReceiptReference, p.Status
                FROM Payments AS p
                JOIN Bookings AS b ON b.BookingId = p.BookingId
                JOIN Clients  AS c ON c.ClientId  = b.ClientId
                ORDER BY p.PaymentId;
                """),
            "Clients" => ("SELECT COUNT(*) FROM Clients;", """
                SELECT ClientId, FullName, Phone, Email, Nationality, PassportOrId, Status, Address, Notes
                FROM Clients ORDER BY ClientId;
                """),
            _ => throw new ArgumentException("Select a table to export.")
        };
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Choose a file to save.");

        progress.Report(new TransferProgress(0, 0, "Counting rows..."));
        int total = await Db.ScalarAsync<int>(countSql);
        int written = 0;
        bool completed = false;
        try
        {
            await using var connection = await Db.OpenAsync();
            await using var command = new SqlCommand(selectSql, connection);
            await using var reader = await command.ExecuteReaderAsync(ct);
            await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true);
            await using var writer = new StreamWriter(file, new UTF8Encoding(true));

            await writer.WriteLineAsync(string.Join(",", Enumerable.Range(0, reader.FieldCount).Select(i => CsvEscape(reader.GetName(i)))));
            var values = new string[reader.FieldCount];
            while (await reader.ReadAsync(ct))
            {
                ct.ThrowIfCancellationRequested();
                for (var i = 0; i < values.Length; i++)
                    values[i] = CsvEscape(FormatValue(reader.GetValue(i)));
                await writer.WriteLineAsync(string.Join(",", values));
                written++;
                if (written % 5 == 0 || written == total)
                    progress.Report(new TransferProgress(written, total, $"Exported {written} of {total} row(s)..."));
            }
            await writer.FlushAsync(ct);
            completed = true;
            progress.Report(new TransferProgress(written, Math.Max(total, written), $"Exported {written} row(s)."));
            return written;
        }
        catch (SqlException) when (ct.IsCancellationRequested)
        {
            // SqlClient reports a cancel that arrives while a command runs as a SqlException.
            throw new OperationCanceledException(ct);
        }
        finally
        {
            // A cancelled or failed export must not leave a half-written file behind (the file is already closed here).
            if (!completed)
                TryDeletePartialFile(path);
        }
    }

    private static void TryDeletePartialFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not delete partial export {0}: {1}", path, error.Message);
        }
    }

    private static string FormatValue(object value) => value switch
    {
        DBNull => "",
        DateTime date => date.TimeOfDay == TimeSpan.Zero ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        string text when text.StartsWith('=') || text.StartsWith('@') => "'" + text, // defuse spreadsheet formulas
        _ => value.ToString() ?? ""
    };

    private static string CsvEscape(string value) =>
        value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

    // ------------------------------------------------------------------ Import

    /// <summary>
    /// Imports clients from a CSV file (header: FullName,Phone,Email,Nationality[,PassportOrId,Address,Notes]).
    /// All rows are inserted in ONE transaction: cancelling or failing rolls everything back.
    /// Rows with an email that already exists are skipped; invalid rows are counted and ignored.
    /// </summary>
    public async Task<ImportSummary> ImportClientsAsync(int actor, string path, IProgress<TransferProgress> progress, CancellationToken ct)
    {
        await RequireManagementAsync(actor);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new ArgumentException("Choose an existing CSV file.");

        progress.Report(new TransferProgress(0, 0, "Reading file..."));
        string[] lines = await File.ReadAllLinesAsync(path, Encoding.UTF8, ct);
        var rows = lines.Skip(1).Select((text, index) => (Text: text, Line: index + 2)).Where(row => row.Text.Trim().Length > 0).ToList();
        if (lines.Length == 0 || rows.Count == 0)
            throw new ArgumentException("The file needs a header row and at least one client row.");

        string[] header = ParseCsvLine(lines[0]).Select(name => name.Trim()).ToArray();
        int Column(string name) => Array.FindIndex(header, item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
        int fullName = Column("FullName"), phone = Column("Phone"), email = Column("Email"), nationality = Column("Nationality");
        int passport = Column("PassportOrId"), address = Column("Address"), notes = Column("Notes");
        if (fullName < 0 || phone < 0 || email < 0 || nationality < 0)
            throw new ArgumentException("The header must contain FullName, Phone, Email and Nationality columns.");

        string Field(List<string> fields, int index) => index >= 0 && index < fields.Count ? fields[index] : "";

        int total = rows.Count, processed = 0, inserted = 0, duplicates = 0, invalid = 0;
        var samples = new List<string>();
        await using var connection = await Db.OpenAsync();
        using var transaction = connection.BeginTransaction();
        try
        {
            foreach (var row in rows)
            {
                ct.ThrowIfCancellationRequested();
                var fields = ParseCsvLine(row.Text);
                var client = new Client
                {
                    FullName = Field(fields, fullName), Phone = Field(fields, phone), Email = Field(fields, email),
                    Nationality = Field(fields, nationality), PassportOrId = Field(fields, passport).Trim(),
                    Address = Field(fields, address).Trim(), Notes = Field(fields, notes).Trim(), Status = "Active"
                };

                if (!TryNormalizeClient(client, out string error))
                {
                    invalid++;
                    if (samples.Count < 5)
                        samples.Add($"Line {row.Line}: {error}");
                }
                else
                {
                    // Skip an existing email without raising a unique-key error inside the transaction.
                    const string insert = """
                        INSERT INTO Clients (FullName, Phone, Email, Nationality, PassportOrId, Status, Address, Notes)
                        SELECT @FullName, @Phone, @Email, @Nationality, @PassportOrId, @Status, @Address, @Notes
                        WHERE NOT EXISTS (SELECT 1 FROM Clients WHERE Email = @Email);
                        """;
                    await using var command = new SqlCommand(insert, connection, transaction);
                    AddClientParameters(command, client);
                    if (await command.ExecuteNonQueryAsync(ct) == 1)
                        inserted++;
                    else
                        duplicates++;
                }

                processed++;
                if (processed % 10 == 0 || processed == total)
                    progress.Report(new TransferProgress(processed, total,
                        $"Processed {processed} of {total}: {inserted} added, {duplicates} duplicate(s), {invalid} invalid"));
            }

            await transaction.CommitAsync(ct);
            return new ImportSummary(inserted, duplicates, invalid, total, samples);
        }
        catch (SqlException) when (ct.IsCancellationRequested)
        {
            transaction.SafeRollback();
            throw new OperationCanceledException(ct);
        }
        catch
        {
            transaction.SafeRollback();
            throw;
        }
    }

    private static bool TryNormalizeClient(Client client, out string error)
    {
        error = "";
        client.FullName = client.FullName.Trim();
        client.Phone = client.Phone.Trim();
        client.Nationality = client.Nationality.Trim();
        if (client.FullName.Length is 0 or > 100 || client.Nationality.Length is 0 or > 50)
            error = "name or nationality is empty or too long";
        else if (client.Phone.Length > 25 || !Regex.IsMatch(client.Phone, @"^\+?[0-9 ()-]+$") ||
                 client.Phone.Count(char.IsAsciiDigit) is < 7 or > 15)
            error = "phone must have 7-15 digits";
        else if (client.PassportOrId.Length > 50 || client.Address.Length > 200 || client.Notes.Length > 500)
            error = "passport, address or notes is too long";
        else
        {
            try
            {
                client.Email = ValidateEmail(client.Email);
            }
            catch (ArgumentException)
            {
                error = "email is not valid";
            }
        }
        return error.Length == 0;
    }

    /// <summary>Splits one CSV line. Supports quoted fields and doubled quotes (not line breaks inside quotes).</summary>
    private static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (quoted)
            {
                if (ch != '"')
                    current.Append(ch);
                else if (i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                    quoted = false;
            }
            else if (ch == '"')
                quoted = true;
            else if (ch == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
                current.Append(ch);
        }
        fields.Add(current.ToString());
        return fields;
    }
}
