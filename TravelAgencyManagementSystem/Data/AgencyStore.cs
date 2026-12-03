using System.Data;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace TravelAgencyManagementSystem.Data;

internal sealed class Account
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Username { get; set; } = "";
    public string Email { get; set; } = "";
    public string Role { get; set; } = "Administrator";
    public string Status { get; set; } = "Active";
}

internal sealed class Trip
{
    public int Id { get; set; }
    public string Destination { get; set; } = "";
    public DateTime DepartureDate { get; set; }
    public int Duration { get; set; }
    public decimal Price { get; set; }
    public int Capacity { get; set; }
    public int AvailableSeats { get; set; }
    public string Status { get; set; } = "Open";
    public string Description { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
}

internal sealed class Client
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public string Nationality { get; set; } = "";
    public string PassportOrId { get; set; } = "";
    public string Status { get; set; } = "Active";
    public string Address { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Data access for TravelAgencyDB on SQL Server using ADO.NET (Microsoft.Data.SqlClient).</summary>
internal sealed partial class AgencyStore
{
    private const int PasswordIterations = 600_000;
    private static readonly Lazy<AgencyStore> Instance = new(() => new AgencyStore());
    public static AgencyStore Current => Instance.Value;

    private AgencyStore()
    {
    }

    /// <summary>Checks that the database is reachable and that the five tables exist.</summary>
    public async Task InitializeAsync()
    {
        const string sql = """
            SELECT COUNT(*) FROM sys.tables
            WHERE name IN (N'Users', N'Clients', N'Trips', N'Bookings', N'Payments');
            """;
        if (await Db.ScalarAsync<int>(sql) != 5)
            throw new InvalidOperationException(
                "TravelAgencyDB is missing tables. Run Database\\SetupDatabase.ps1, then sign in again.");
    }

    // ------------------------------------------------------------------ Authentication

    public async Task<bool> HasUsersAsync() => await Db.ScalarAsync<int>("SELECT COUNT(*) FROM Users;") > 0;

    public async Task CreateFirstAdministratorAsync(string username, string email, string password)
    {
        username = NormalizeUsername(username);
        email = ValidateEmail(email);
        var hash = await HashPasswordAsync(password);
        // The NOT EXISTS check and the insert run as one statement, so two first-run attempts cannot both succeed.
        const string sql = """
            INSERT INTO Users (FullName, Username, Email, PasswordHash, Role, Status)
            SELECT N'Agency Administrator', @Username, @Email, @PasswordHash, N'Administrator', N'Active'
            WHERE NOT EXISTS (SELECT 1 FROM Users WITH (UPDLOCK, HOLDLOCK));
            """;
        var rows = await Db.NonQueryAsync(sql, command => command
            .With("@Username", SqlDbType.NVarChar, username, 32)
            .With("@Email", SqlDbType.NVarChar, email, 254)
            .With("@PasswordHash", SqlDbType.NVarChar, hash, 200));
        if (rows == 0)
            throw new InvalidOperationException("An account already exists. Sign in with your existing credentials.");
    }

    /// <summary>Signs in with a username or an email address (usernames cannot contain "@", so the two never clash).</summary>
    public async Task<Account> SignInAsync(string login, string password)
    {
        if (string.IsNullOrWhiteSpace(login))
            throw new ArgumentException("Enter your username or email.");
        if (string.IsNullOrWhiteSpace(password) || password.Length > 256)
            throw new ArgumentException("Enter your password.");

        const string sql = """
            SELECT UserId, FullName, Username, Email, PasswordHash, Role, Status
            FROM Users WHERE Username = @Login OR Email = @Login;
            """;
        await using var connection = await Db.OpenAsync();
        await using var command = new SqlCommand(sql, connection)
            .With("@Login", SqlDbType.NVarChar, login.Trim().ToLowerInvariant(), 254);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            throw new InvalidOperationException("Incorrect username or password.");

        var parts = reader.GetString(reader.GetOrdinal("PasswordHash")).Split('.');
        if (parts.Length != 2)
            throw new InvalidOperationException("Incorrect username or password.");
        var salt = Convert.FromBase64String(parts[0]);
        var expected = Convert.FromBase64String(parts[1]);
        var actual = await Task.Run(() =>
            Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordIterations, HashAlgorithmName.SHA256, 32));
        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
            throw new InvalidOperationException("Incorrect username or password.");
        if (reader.GetString(reader.GetOrdinal("Status")) != "Active")
            throw new InvalidOperationException("This account is inactive.");

        return new Account
        {
            Id = reader.GetInt32(reader.GetOrdinal("UserId")),
            FullName = reader.GetString(reader.GetOrdinal("FullName")),
            Username = reader.GetString(reader.GetOrdinal("Username")),
            Email = reader.GetString(reader.GetOrdinal("Email")),
            Role = reader.GetString(reader.GetOrdinal("Role")),
            Status = "Active"
        };
    }

    /// <summary>Re-checks the actor's role and status in the database before every write.</summary>
    private static async Task RequireRoleAsync(int actor, string message, params string[] roles)
    {
        const string sql = """
            SELECT Role FROM Users WHERE UserId = @UserId AND Status = N'Active';
            """;
        var role = await Db.ScalarAsync<string?>(sql, command => command.With("@UserId", SqlDbType.Int, actor));
        if (role is null || !roles.Contains(role))
            throw new InvalidOperationException(message);
    }

    private static Task RequireManagementAsync(int actor) =>
        RequireRoleAsync(actor, "Your account cannot manage trips, clients or bookings.", "Administrator", "Agent");

    // ------------------------------------------------------------------ Trips

    /// <summary>Search and filter trips in SQL. Returns a DataTable for data binding.</summary>
    public Task<DataTable> SearchTripsAsync(string search, string? destination, string? status)
    {
        const string sql = """
            SELECT TripId, Destination, DepartureDate, Duration, Price,
                   CONCAT(Capacity - AvailableSeats, N' / ', Capacity) AS Seats, Status
            FROM Trips
            WHERE (@Search = N'' OR Destination LIKE @Pattern OR Description LIKE @Pattern
                   OR CAST(TripId AS NVARCHAR(10)) = @Search)
              AND (@Destination IS NULL OR Destination = @Destination)
              AND (@Status IS NULL OR Status = @Status)
            ORDER BY DepartureDate, TripId;
            """;
        return Db.FillAsync(sql, command => command.WithSearch(search)
            .With("@Destination", SqlDbType.NVarChar, destination, 100)
            .With("@Status", SqlDbType.NVarChar, status, 10));
    }

    public Task<List<string>> LoadDestinationsAsync() =>
        Db.ReadStringsAsync("SELECT DISTINCT Destination FROM Trips ORDER BY Destination;");

    public async Task<Trip> GetTripAsync(int id)
    {
        const string sql = """
            SELECT TripId, Destination, DepartureDate, Duration, Price, Capacity, AvailableSeats,
                   Status, Description, UpdatedAt
            FROM Trips WHERE TripId = @TripId;
            """;
        await using var connection = await Db.OpenAsync();
        await using var command = new SqlCommand(sql, connection).With("@TripId", SqlDbType.Int, id);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            throw new InvalidOperationException("The trip no longer exists. Refresh the list.");
        return ReadTrip(reader);
    }

    /// <summary>Open trips with seats and a departure today or later, for the booking dialog.</summary>
    public async Task<List<Trip>> LoadBookableTripsAsync()
    {
        const string sql = """
            SELECT TripId, Destination, DepartureDate, Duration, Price, Capacity, AvailableSeats,
                   Status, Description, UpdatedAt
            FROM Trips
            WHERE Status = N'Open' AND AvailableSeats > 0 AND DepartureDate >= CAST(GETDATE() AS DATE)
            ORDER BY DepartureDate;
            """;
        var trips = new List<Trip>();
        await using var connection = await Db.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            trips.Add(ReadTrip(reader));
        return trips;
    }

    private static Trip ReadTrip(SqlDataReader reader) => new()
    {
        Id = reader.GetInt32(reader.GetOrdinal("TripId")),
        Destination = reader.GetString(reader.GetOrdinal("Destination")),
        DepartureDate = reader.GetDateTime(reader.GetOrdinal("DepartureDate")),
        Duration = reader.GetInt32(reader.GetOrdinal("Duration")),
        Price = reader.GetDecimal(reader.GetOrdinal("Price")),
        Capacity = reader.GetInt32(reader.GetOrdinal("Capacity")),
        AvailableSeats = reader.GetInt32(reader.GetOrdinal("AvailableSeats")),
        Status = reader.GetString(reader.GetOrdinal("Status")),
        Description = reader.Text("Description"),
        UpdatedAt = reader.GetDateTime(reader.GetOrdinal("UpdatedAt"))
    };

    public async Task SaveTripAsync(int actor, Trip trip)
    {
        await RequireManagementAsync(actor);
        trip.Destination = trip.Destination.Trim();
        if (trip.Destination.Length == 0 || trip.Destination.Length > 100 || trip.Duration <= 0 || trip.Capacity <= 0 ||
            trip.Price < 0 || decimal.Round(trip.Price, 2) != trip.Price ||
            trip.Status is not ("Open" or "Full" or "Cancelled"))
            throw new ArgumentException("Enter a destination, positive duration and capacity, and a valid price and status.");

        if (trip.Id == 0)
        {
            const string insert = """
                INSERT INTO Trips (Destination, DepartureDate, Duration, Price, Capacity, AvailableSeats, Status, Description)
                VALUES (@Destination, @DepartureDate, @Duration, @Price, @Capacity, @Capacity, @Status, @Description);
                """;
            await Db.NonQueryAsync(insert, command => AddTripParameters(command, trip)
                .With("@Status", SqlDbType.NVarChar, trip.Status == "Cancelled" ? "Cancelled" : "Open", 10));
            return;
        }

        // Read the current seats and update in one transaction so a booking cannot change them in between.
        await using var connection = await Db.OpenAsync();
        using var transaction = connection.BeginTransaction();
        try
        {
            const string select = """
                SELECT Capacity, AvailableSeats, Status, UpdatedAt
                FROM Trips WITH (UPDLOCK, ROWLOCK) WHERE TripId = @TripId;
                """;
            int capacity, available;
            string status;
            DateTime version;
            await using (var command = new SqlCommand(select, connection, transaction).With("@TripId", SqlDbType.Int, trip.Id))
            await using (var reader = await command.ExecuteReaderAsync())
            {
                if (!await reader.ReadAsync())
                    throw new InvalidOperationException("The trip no longer exists. Refresh the list.");
                capacity = reader.GetInt32(0);
                available = reader.GetInt32(1);
                status = reader.GetString(2);
                version = reader.GetDateTime(3);
            }
            if (version != trip.UpdatedAt)
                throw new InvalidOperationException("The trip was changed by someone else. Refresh and retry.");
            var booked = capacity - available;
            if (trip.Capacity < booked)
                throw new ArgumentException($"Capacity cannot be lower than the {booked} seats already booked.");
            if (trip.Status == "Cancelled" && status != "Cancelled" && booked > 0)
                throw new ArgumentException("Cancel the active bookings before cancelling this trip.");

            var seats = trip.Capacity - booked;
            var newStatus = trip.Status == "Cancelled" ? "Cancelled" : seats == 0 ? "Full" : "Open";
            const string update = """
                UPDATE Trips
                SET Destination = @Destination, DepartureDate = @DepartureDate, Duration = @Duration, Price = @Price,
                    Capacity = @Capacity, AvailableSeats = @AvailableSeats, Status = @Status,
                    Description = @Description, UpdatedAt = SYSUTCDATETIME()
                WHERE TripId = @TripId AND UpdatedAt = @UpdatedAt;
                """;
            await using (var command = new SqlCommand(update, connection, transaction))
            {
                AddTripParameters(command, trip)
                    .With("@AvailableSeats", SqlDbType.Int, seats)
                    .With("@Status", SqlDbType.NVarChar, newStatus, 10)
                    .With("@TripId", SqlDbType.Int, trip.Id)
                    .With("@UpdatedAt", SqlDbType.DateTime2, trip.UpdatedAt);
                if (await command.ExecuteNonQueryAsync() != 1)
                    throw new InvalidOperationException("The trip was changed by someone else. Refresh and retry.");
            }
            transaction.Commit();
        }
        catch
        {
            transaction.SafeRollback();
            throw;
        }
    }

    private static SqlCommand AddTripParameters(SqlCommand command, Trip trip) => command
        .With("@Destination", SqlDbType.NVarChar, trip.Destination, 100)
        .With("@DepartureDate", SqlDbType.Date, trip.DepartureDate.Date)
        .With("@Duration", SqlDbType.Int, trip.Duration)
        .With("@Price", SqlDbType.Decimal, trip.Price)
        .With("@Capacity", SqlDbType.Int, trip.Capacity)
        .With("@Description", SqlDbType.NVarChar, Db.Optional(trip.Description), 500);

    /// <summary>
    /// Hard-deletes a trip that was never booked. A trip with booking history is kept and marked
    /// Cancelled instead (soft delete), and a trip with active bookings cannot be removed.
    /// </summary>
    public async Task<string> DeleteTripAsync(int actor, int id)
    {
        await RequireManagementAsync(actor);
        await using var connection = await Db.OpenAsync();
        using var transaction = connection.BeginTransaction();
        try
        {
            const string counts = """
                SELECT COUNT(*), COUNT(CASE WHEN Status <> N'Cancelled' THEN 1 END)
                FROM Bookings WITH (UPDLOCK, HOLDLOCK) WHERE TripId = @TripId;
                """;
            int total, active;
            await using (var command = new SqlCommand(counts, connection, transaction).With("@TripId", SqlDbType.Int, id))
            await using (var reader = await command.ExecuteReaderAsync())
            {
                await reader.ReadAsync();
                total = reader.GetInt32(0);
                active = reader.GetInt32(1);
            }
            if (active > 0)
                throw new InvalidOperationException("This trip has active bookings. Cancel them first.");

            var sql = total == 0
                ? "DELETE FROM Trips WHERE TripId = @TripId;"
                : "UPDATE Trips SET Status = N'Cancelled', UpdatedAt = SYSUTCDATETIME() WHERE TripId = @TripId;";
            await using (var command = new SqlCommand(sql, connection, transaction).With("@TripId", SqlDbType.Int, id))
            {
                if (await command.ExecuteNonQueryAsync() != 1)
                    throw new InvalidOperationException("The trip no longer exists. Refresh the list.");
            }
            transaction.Commit();
            return total == 0
                ? "The trip was deleted."
                : "The trip has booking history, so it was kept and marked Cancelled.";
        }
        catch
        {
            transaction.SafeRollback();
            throw;
        }
    }

    // ------------------------------------------------------------------ Clients

    public Task<DataTable> SearchClientsAsync(string search, string? nationality, string? status)
    {
        const string sql = """
            SELECT ClientId, FullName, Phone, Email, Nationality, Status
            FROM Clients
            WHERE (@Search = N'' OR FullName LIKE @Pattern OR Email LIKE @Pattern OR Phone LIKE @Pattern
                   OR PassportOrId LIKE @Pattern OR CAST(ClientId AS NVARCHAR(10)) = @Search)
              AND (@Nationality IS NULL OR Nationality = @Nationality)
              AND (@Status IS NULL OR Status = @Status)
            ORDER BY FullName;
            """;
        return Db.FillAsync(sql, command => command.WithSearch(search)
            .With("@Nationality", SqlDbType.NVarChar, nationality, 50)
            .With("@Status", SqlDbType.NVarChar, status, 10));
    }

    public Task<List<string>> LoadNationalitiesAsync() =>
        Db.ReadStringsAsync("SELECT DISTINCT Nationality FROM Clients ORDER BY Nationality;");

    public async Task<Client> GetClientAsync(int id)
    {
        const string sql = """
            SELECT ClientId, FullName, Phone, Email, Nationality, PassportOrId, Status, Address, Notes, UpdatedAt
            FROM Clients WHERE ClientId = @ClientId;
            """;
        await using var connection = await Db.OpenAsync();
        await using var command = new SqlCommand(sql, connection).With("@ClientId", SqlDbType.Int, id);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            throw new InvalidOperationException("The client no longer exists. Refresh the list.");
        return ReadClient(reader);
    }

    public async Task<List<Client>> LoadActiveClientsAsync()
    {
        const string sql = """
            SELECT ClientId, FullName, Phone, Email, Nationality, PassportOrId, Status, Address, Notes, UpdatedAt
            FROM Clients WHERE Status = N'Active' ORDER BY FullName;
            """;
        var clients = new List<Client>();
        await using var connection = await Db.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            clients.Add(ReadClient(reader));
        return clients;
    }

    private static Client ReadClient(SqlDataReader reader) => new()
    {
        Id = reader.GetInt32(reader.GetOrdinal("ClientId")),
        FullName = reader.GetString(reader.GetOrdinal("FullName")),
        Phone = reader.GetString(reader.GetOrdinal("Phone")),
        Email = reader.GetString(reader.GetOrdinal("Email")),
        Nationality = reader.GetString(reader.GetOrdinal("Nationality")),
        PassportOrId = reader.Text("PassportOrId"),
        Status = reader.GetString(reader.GetOrdinal("Status")),
        Address = reader.Text("Address"),
        Notes = reader.Text("Notes"),
        UpdatedAt = reader.GetDateTime(reader.GetOrdinal("UpdatedAt"))
    };

    public async Task SaveClientAsync(int actor, Client client)
    {
        await RequireManagementAsync(actor);
        client.FullName = client.FullName.Trim();
        client.Phone = client.Phone.Trim();
        client.Nationality = client.Nationality.Trim();
        if (client.FullName.Length is 0 or > 100 || client.Nationality.Length is 0 or > 50 ||
            client.Status is not ("Active" or "Inactive") ||
            !Regex.IsMatch(client.Phone, @"^\+?[0-9 ()-]+$") ||
            client.Phone.Count(char.IsAsciiDigit) is < 7 or > 15)
            throw new ArgumentException("Enter a name, nationality and phone number with 7–15 digits.");
        client.Email = ValidateEmail(client.Email);

        if (client.Id == 0)
        {
            const string insert = """
                INSERT INTO Clients (FullName, Phone, Email, Nationality, PassportOrId, Status, Address, Notes)
                VALUES (@FullName, @Phone, @Email, @Nationality, @PassportOrId, @Status, @Address, @Notes);
                """;
            await Db.NonQueryAsync(insert, command => AddClientParameters(command, client));
            return;
        }

        const string update = """
            UPDATE Clients
            SET FullName = @FullName, Phone = @Phone, Email = @Email, Nationality = @Nationality,
                PassportOrId = @PassportOrId, Status = @Status, Address = @Address, Notes = @Notes,
                UpdatedAt = SYSUTCDATETIME()
            WHERE ClientId = @ClientId AND UpdatedAt = @UpdatedAt;
            """;
        var rows = await Db.NonQueryAsync(update, command => AddClientParameters(command, client)
            .With("@ClientId", SqlDbType.Int, client.Id)
            .With("@UpdatedAt", SqlDbType.DateTime2, client.UpdatedAt));
        if (rows == 0)
            throw new InvalidOperationException("The client was changed or deleted by someone else. Refresh and retry.");
    }

    private static SqlCommand AddClientParameters(SqlCommand command, Client client) => command
        .With("@FullName", SqlDbType.NVarChar, client.FullName, 100)
        .With("@Phone", SqlDbType.NVarChar, client.Phone, 25)
        .With("@Email", SqlDbType.NVarChar, client.Email, 254)
        .With("@Nationality", SqlDbType.NVarChar, client.Nationality, 50)
        .With("@PassportOrId", SqlDbType.NVarChar, Db.Optional(client.PassportOrId), 50)
        .With("@Status", SqlDbType.NVarChar, client.Status, 10)
        .With("@Address", SqlDbType.NVarChar, Db.Optional(client.Address), 200)
        .With("@Notes", SqlDbType.NVarChar, Db.Optional(client.Notes), 500);

    /// <summary>
    /// Hard-deletes a client without bookings. A client with bookings is kept for the booking and
    /// payment history and marked Inactive instead (soft delete).
    /// </summary>
    public async Task<string> DeleteClientAsync(int actor, int id)
    {
        await RequireManagementAsync(actor);
        var bookings = await Db.ScalarAsync<int>("SELECT COUNT(*) FROM Bookings WHERE ClientId = @ClientId;",
            command => command.With("@ClientId", SqlDbType.Int, id));
        if (bookings == 0)
        {
            // The FOREIGN KEY on Bookings.ClientId still protects us if a booking is added in between:
            // SQL Server rejects the DELETE with error 547, which the UI reports clearly.
            var deleted = await Db.NonQueryAsync("DELETE FROM Clients WHERE ClientId = @ClientId;",
                command => command.With("@ClientId", SqlDbType.Int, id));
            if (deleted == 0)
                throw new InvalidOperationException("The client no longer exists. Refresh the list.");
            return "The client was deleted.";
        }

        var updated = await Db.NonQueryAsync("""
            UPDATE Clients SET Status = N'Inactive', UpdatedAt = SYSUTCDATETIME() WHERE ClientId = @ClientId;
            """, command => command.With("@ClientId", SqlDbType.Int, id));
        if (updated == 0)
            throw new InvalidOperationException("The client no longer exists. Refresh the list.");
        return $"The client has {bookings} booking(s), so the record was kept and marked Inactive.";
    }

    private static string ValidateEmail(string input)
    {
        var email = input.Trim().ToLowerInvariant();
        if (email.Length > 254 || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
            throw new ArgumentException("Enter a valid email address.");
        return email;
    }
}
