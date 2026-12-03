# Travel Agency Management System

CS312 – Modern Development Tools. This Windows desktop application manages trips, clients, bookings, payments, accounts, and operating reports.

## Requirements

- Windows with the .NET 8 Desktop Runtime.
- The .NET 8 SDK or a compatible SDK for command-line builds. For Visual Studio, install the .NET desktop development workload.
- SQL Server Express or another SQL Server instance, with Windows authentication and access to the application database. Use SSMS or sqlcmd to run the setup scripts.

## Set up the database

Run these scripts in order on the instance configured in the application. Use an account allowed to create the database and its schema. From PowerShell in the repository root, for a local SQL Server Express instance:

```powershell
sqlcmd -S '.\SQLEXPRESS' -E -C -b -i Database/CreateDatabase.sql
sqlcmd -S '.\SQLEXPRESS' -E -C -b -i Database/CreateTables.sql
sqlcmd -S '.\SQLEXPRESS' -E -C -b -i Database/InsertSampleData.sql
```

The third step is optional. It inserts demo clients, trips, bookings, and payments with fixed dates for historical reporting. For a live booking demo, create a trip with a future departure. Table creation refuses to overwrite an existing agency schema. The sample script requires empty agency records and can be skipped entirely.

The main project reads the `TravelAgencyDB` connection string in `TravelAgencyManagementSystem/App.config`. The default targets `.\SQLEXPRESS` and uses Windows authentication. For a different instance, edit `Server` and rebuild. For LocalDB, use `Server=(localdb)\MSSQLLocalDB` and run the setup scripts on that same instance. The development connection trusts the local SQL Server certificate. For a deployment with a trusted certificate, configure certificate validation and grant the application identity access only to its database. Keep credentials out of source control.

## Build and run

```powershell
dotnet restore TravelAgencyManagementSystem.sln
dotnet build TravelAgencyManagementSystem.sln -c Release --no-restore
dotnet run --project TravelAgencyManagementSystem/TravelAgencyManagementSystem.csproj -c Release --no-build
```

In Visual Studio, open the root solution and run the Windows Forms project. On an empty Users table, select **Sign in** to create the first administrator, then sign in with the credentials you chose. Passwords must be 12–256 characters and are stored as salted PBKDF2-SHA256 hashes. The sample script creates no accounts.

## Data model and access

| Table | Key and relationships |
|---|---|
| Users | `UserId` PK, unique username and email, role and active status |
| Clients | `ClientId` PK, unique email |
| Trips | `TripId` PK, departure date, price, capacity and available seats |
| Bookings | `BookingId` PK, `ClientId` and `TripId` FKs, booking number, amounts and status |
| Payments | `PaymentId` PK, `BookingId` FK, receipt, amount, method and timestamp |

The `Database` directory owns setup. In the application, `Forms` and `UserControls` contain WinForms and GDI+ UI. `Data/Db.cs` centralizes ADO.NET connections, typed parameters, readers, scalar queries, write commands and disconnected table loading. The partial `AgencyStore` separates account, reservation and report operations. Sources are disposable, and nullable SQL values are handled at the data boundary.

- **CRUD.** Users can add, read and edit clients and trips according to their role. Unreferenced records can be deleted. Referenced clients are deactivated, and a referenced trip can be cancelled when it has no active bookings. Booking changes use the cancellation workflow. Payments are registered and viewed, with no edit, deletion or refund workflow.
- **Search and grid.** SQL-backed search and filters use typed parameters. `SqlDataAdapter.Fill` loads a `DataTable`, which the shared record grid displays through `BindingSource`. The grid selects records by their SQL keys and screens reload after successful saves.
- **Transactions.** Booking creation and seat updates, cancellation and seat restoration, and payment and balance updates run in SQL transactions. A failed operation rolls back the related writes.
- **Reports.** The dashboard and date-range report use SQL aggregates. Booking counts and destination rankings cover all bookings in scope, including cancelled bookings. Revenue uses recorded payments.
- **Validation.** The application checks required input, field formats, roles, dates, capacity and balances. SQL constraints enforce key relationships and uniqueness. The UI maps connection, constraint and validation errors to user messages.

## Troubleshooting and verification

If the application cannot connect, check the SQL Server service, instance name, Windows login permissions and database name. If it reports missing tables, run setup on the configured instance using the order above. If setup reports existing tables, verify the existing schema before continuing. For details of the Release build, isolated SQL tests, application tests and remaining checks, see [TEST_REPORT.md](TEST_REPORT.md).
