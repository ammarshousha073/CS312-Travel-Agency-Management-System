using System.Configuration;
using System.Data;
using Microsoft.Data.SqlClient;

namespace TravelAgencyManagementSystem.Data;

/// <summary>
/// ADO.NET helpers shared by the data layer.
/// Every connection, command, reader and adapter is created inside a using block so it is
/// closed and disposed even when an exception is thrown.
/// </summary>
internal static class Db
{
    private const string DefaultConnection =
        @"Server=.\SQLEXPRESS;Database=TravelAgencyDB;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=5";

    /// <summary>Connection string from App.config (name "TravelAgencyDB"), with a SQL Server Express fallback.</summary>
    public static string ConnectionString { get; } =
        ConfigurationManager.ConnectionStrings["TravelAgencyDB"]?.ConnectionString ?? DefaultConnection;

    /// <summary>
    /// Creates and opens a SqlConnection. The caller disposes it with "await using".
    /// If SQL Server (LocalDB) was restarted, pooled connections point to the old server process;
    /// in that case the pool is cleared and the connection is retried once.
    /// </summary>
    public static async Task<SqlConnection> OpenAsync()
    {
        try
        {
            return await TryOpenAsync();
        }
        catch (SqlException error) when (IsConnectionFailure(error))
        {
            SqlConnection.ClearAllPools();
            await Task.Delay(1000);
            return await TryOpenAsync();
        }
    }

    private static async Task<SqlConnection> TryOpenAsync()
    {
        var connection = new SqlConnection(ConnectionString);
        try
        {
            await connection.OpenAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>Network / instance errors that a reconnect can fix (not login or missing-database errors).</summary>
    private static bool IsConnectionFailure(SqlException error) =>
        error.Number is not (4060 or 18456) && (error.Class >= 20 || error.Number is -2 or -1 or 2 or 53 or 233 or 10054);

    /// <summary>Adds a typed parameter. A null value is sent as DBNull.Value (SQL NULL).</summary>
    public static SqlCommand With(this SqlCommand command, string name, SqlDbType type, object? value, int size = 0)
    {
        var parameter = command.Parameters.Add(name, type);
        if (size > 0)
            parameter.Size = size;
        if (type == SqlDbType.Decimal)
        {
            parameter.Precision = 12;
            parameter.Scale = 2;
        }
        parameter.Value = value ?? DBNull.Value;
        return command;
    }

    /// <summary>Adds the @Search and @Pattern parameters used by every search query.</summary>
    public static SqlCommand WithSearch(this SqlCommand command, string search)
    {
        search = search.Trim();
        if (search.Length > 100)
            throw new ArgumentException("Enter at most 100 characters for search.");
        // Escape LIKE wildcards so the user's text is matched literally.
        var escaped = search.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]");
        return command.With("@Search", SqlDbType.NVarChar, search, 100)
            .With("@Pattern", SqlDbType.NVarChar, $"%{escaped}%", 302);
    }

    /// <summary>Optional text: empty strings are stored as SQL NULL.</summary>
    public static object? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Disconnected access: SqlDataAdapter.Fill runs the SELECT and copies the rows into a DataTable.
    /// The connection is closed right after, and the DataTable keeps working without it.
    /// </summary>
    public static async Task<DataTable> FillAsync(string sql, Action<SqlCommand>? parameters = null)
    {
        await using var connection = await OpenAsync();
        return await Task.Run(() =>
        {
            using var command = new SqlCommand(sql, connection);
            parameters?.Invoke(command);
            using var adapter = new SqlDataAdapter(command);
            var table = new DataTable();
            adapter.Fill(table);
            return table;
        });
    }

    /// <summary>ExecuteScalar for a single value such as COUNT or SUM. SQL NULL becomes default(T).</summary>
    public static async Task<T> ScalarAsync<T>(string sql, Action<SqlCommand>? parameters = null)
    {
        await using var connection = await OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        parameters?.Invoke(command);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default! : (T)Convert.ChangeType(value, typeof(T));
    }

    /// <summary>ExecuteNonQuery for INSERT, UPDATE and DELETE. Returns the number of affected rows.</summary>
    public static async Task<int> NonQueryAsync(string sql, Action<SqlCommand>? parameters = null)
    {
        await using var connection = await OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        parameters?.Invoke(command);
        return await command.ExecuteNonQueryAsync();
    }

    /// <summary>Connected access: reads a list of strings with SqlDataReader.</summary>
    public static async Task<List<string>> ReadStringsAsync(string sql)
    {
        var values = new List<string>();
        await using var connection = await OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            values.Add(reader.GetString(0));
        return values;
    }

    /// <summary>Reads a nullable text column; SQL NULL (DBNull) becomes an empty string.</summary>
    public static string Text(this SqlDataReader reader, string column)
    {
        var index = reader.GetOrdinal(column);
        return reader.IsDBNull(index) ? "" : reader.GetString(index);
    }

    /// <summary>Rolls back a failed transaction. If the connection is already broken, SQL Server rolls back on its own.</summary>
    public static void SafeRollback(this SqlTransaction transaction)
    {
        try
        {
            transaction.Rollback();
        }
        catch (Exception error) when (error is InvalidOperationException or SqlException)
        {
            System.Diagnostics.Trace.TraceWarning("Rollback could not run ({0}); the server discards the open transaction.", error.Message);
        }
    }
}
