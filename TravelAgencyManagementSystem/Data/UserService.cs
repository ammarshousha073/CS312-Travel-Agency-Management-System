using System.Data;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace TravelAgencyManagementSystem.Data;

internal sealed record UserProfile(int Id, string FullName, string Username, string Email,
    string Role, string Status, DateTime CreatedAt, DateTime UpdatedAt);

internal sealed partial class AgencyStore
{
    public static IReadOnlyList<string> Roles { get; } =
        Array.AsReadOnly(new[] { "Administrator", "Agent", "Accountant", "Viewer" });

    private static Task RequireAdministratorAsync(int actor) =>
        RequireRoleAsync(actor, "An active administrator account is required to manage users.", "Administrator");

    public async Task<DataTable> SearchUsersAsync(int actor, string search, string? role, string? status)
    {
        await RequireAdministratorAsync(actor);
        const string sql = """
            SELECT UserId, FullName, Username, Email, Role, Status
            FROM Users
            WHERE (@Search = N'' OR FullName LIKE @Pattern OR Username LIKE @Pattern OR Email LIKE @Pattern)
              AND (@Role IS NULL OR Role = @Role)
              AND (@Status IS NULL OR Status = @Status)
            ORDER BY FullName;
            """;
        return await Db.FillAsync(sql, command => command.WithSearch(search)
            .With("@Role", SqlDbType.NVarChar, role, 20)
            .With("@Status", SqlDbType.NVarChar, status, 10));
    }

    public async Task<UserProfile> GetUserAsync(int actor, int id)
    {
        await RequireAdministratorAsync(actor);
        const string sql = """
            SELECT UserId, FullName, Username, Email, Role, Status, CreatedAt, UpdatedAt
            FROM Users WHERE UserId = @UserId;
            """;
        await using var connection = await Db.OpenAsync();
        await using var command = new SqlCommand(sql, connection).With("@UserId", SqlDbType.Int, id);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            throw new InvalidOperationException("The user no longer exists. Refresh the list.");
        return new UserProfile(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
            reader.GetString(4), reader.GetString(5), reader.GetDateTime(6), reader.GetDateTime(7));
    }

    public async Task SaveUserAsync(int actor, UserProfile profile, string password)
    {
        await RequireAdministratorAsync(actor);
        var username = NormalizeUsername(profile.Username);
        var email = ValidateEmail(profile.Email);
        var fullName = profile.FullName.Trim();
        if (fullName.Length is 0 or > 100 || !Roles.Contains(profile.Role) || profile.Status is not ("Active" or "Inactive"))
            throw new ArgumentException("Enter a full name and select a valid role and status.");

        if (profile.Id == 0)
        {
            var hash = await HashPasswordAsync(password);
            const string insert = """
                INSERT INTO Users (FullName, Username, Email, PasswordHash, Role, Status)
                VALUES (@FullName, @Username, @Email, @PasswordHash, @Role, @Status);
                """;
            await Db.NonQueryAsync(insert, command => command
                .With("@FullName", SqlDbType.NVarChar, fullName, 100)
                .With("@Username", SqlDbType.NVarChar, username, 32)
                .With("@Email", SqlDbType.NVarChar, email, 254)
                .With("@PasswordHash", SqlDbType.NVarChar, hash, 200)
                .With("@Role", SqlDbType.NVarChar, profile.Role, 20)
                .With("@Status", SqlDbType.NVarChar, profile.Status, 10));
            return;
        }

        var current = await GetUserAsync(actor, profile.Id);
        if (current.UpdatedAt != profile.UpdatedAt)
            throw new InvalidOperationException("This account changed. Reopen it and retry.");
        if (current.Role == "Administrator" && current.Status == "Active" &&
            (profile.Role != "Administrator" || profile.Status != "Active"))
        {
            if (current.Id == actor)
                throw new InvalidOperationException("You cannot remove administrator access from your current account.");
            // The first active administrator (lowest UserId) is the primary account and must stay active.
            var primary = await Db.ScalarAsync<int>(
                "SELECT MIN(UserId) FROM Users WHERE Status = N'Active' AND Role = N'Administrator';");
            if (current.Id == primary)
                throw new InvalidOperationException("The primary administrator must remain active.");
        }

        var newHash = password.Length > 0 ? await HashPasswordAsync(password) : null;
        const string update = """
            UPDATE Users
            SET FullName = @FullName, Username = @Username, Email = @Email, Role = @Role, Status = @Status,
                PasswordHash = COALESCE(@PasswordHash, PasswordHash), UpdatedAt = SYSUTCDATETIME()
            WHERE UserId = @UserId AND UpdatedAt = @UpdatedAt;
            """;
        var rows = await Db.NonQueryAsync(update, command => command
            .With("@FullName", SqlDbType.NVarChar, fullName, 100)
            .With("@Username", SqlDbType.NVarChar, username, 32)
            .With("@Email", SqlDbType.NVarChar, email, 254)
            .With("@Role", SqlDbType.NVarChar, profile.Role, 20)
            .With("@Status", SqlDbType.NVarChar, profile.Status, 10)
            .With("@PasswordHash", SqlDbType.NVarChar, newHash, 200)
            .With("@UserId", SqlDbType.Int, profile.Id)
            .With("@UpdatedAt", SqlDbType.DateTime2, current.UpdatedAt));
        if (rows == 0)
            throw new InvalidOperationException("This account changed. Reopen it and retry.");
    }

    private static string NormalizeUsername(string input)
    {
        var username = input.Trim().ToLowerInvariant();
        if (!Regex.IsMatch(username, @"^[a-z0-9_.-]{3,32}$"))
            throw new ArgumentException("Use a username of 3–32 letters, digits, periods, hyphens, or underscores.");
        return username;
    }

    private static async Task<string> HashPasswordAsync(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 256)
            throw new ArgumentException("Use a password of 12–256 characters.");
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = await Task.Run(() => Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordIterations, HashAlgorithmName.SHA256, 32));
        return Convert.ToBase64String(salt) + "." + Convert.ToBase64String(hash);
    }
}
