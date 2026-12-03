using Microsoft.Data.SqlClient;

namespace TravelAgencyManagementSystem.Forms;

/// <summary>Runs a database operation with a busy UI and turns every failure into a clear message.</summary>
internal static class UiOperation
{
    public static async Task<bool> RunAsync(Control owner, Func<Task> work)
    {
        if (owner.IsDisposed || !owner.Enabled)
            return false;
        owner.Enabled = false;
        owner.UseWaitCursor = true;
        try
        {
            await work();
            return true;
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("Agency operation failed: {0}", error);
            var (title, message) = Describe(error);
            if (!owner.IsDisposed)
                MessageBox.Show(owner, message, title, MessageBoxButtons.OK,
                    error is ArgumentException ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            return false;
        }
        finally
        {
            if (!owner.IsDisposed)
            {
                owner.UseWaitCursor = false;
                owner.Enabled = true;
            }
        }
    }

    internal static (string Title, string Message) Describe(Exception error) => error switch
    {
        SqlException sql => ("Database error", DescribeSql(sql)),
        ArgumentException => ("Check your input", error.Message),
        InvalidOperationException => ("Travel Agency", error.Message),
        TimeoutException => ("Database error", "The database did not respond in time. Retry in a moment."),
        _ => ("Travel Agency", "The operation failed. Retry or contact your administrator.")
    };

    /// <summary>Maps SQL Server error numbers to messages a user can act on.</summary>
    private static string DescribeSql(SqlException error) => error.Number switch
    {
        // UNIQUE or PRIMARY KEY violation
        2627 or 2601 => "A record with the same unique value already exists (for example the same email or username).",
        // FOREIGN KEY or CHECK constraint
        547 when error.Message.Contains("REFERENCE", StringComparison.OrdinalIgnoreCase) =>
            "This record is linked to other records (for example bookings), so the change was refused.",
        547 => "The values break a database rule (for example seats above capacity or a negative amount).",
        // Missing table or column
        208 or 207 => "A database table or column is missing. Run Database\\SetupDatabase.ps1 to create TravelAgencyDB.",
        // Database does not exist / login failed
        4060 or 18456 => "Cannot open TravelAgencyDB. Run Database\\SetupDatabase.ps1, then retry.",
        // Timeout
        -2 => "The database did not respond in time. Retry in a moment.",
        // Server not found / network
        -1 or 2 or 53 or 258 or -2146893019 =>
            "Cannot connect to SQL Server. Check that LocalDB is installed and the connection string in App.config is correct.",
        // Value too long for its column
        8152 or 2628 => "One of the values is too long for the database column.",
        _ => $"SQL Server error {error.Number}: {error.Message}"
    };
}
