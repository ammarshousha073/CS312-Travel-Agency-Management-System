# Travel Agency Management System

CS312 – Modern Development Tools. This Windows desktop application manages trips, clients, bookings, payments, accounts, and operating reports. The solution now has three applications that share one SQL Server database: the **management application**, a **Reception TCP Server** and a **Reception TCP Client** (multithreading, asynchronous programming and network module).

## Problem definition

Small travel agencies often manage trips, clients, reservations and payments with paper forms and spreadsheets. This leads to double-booked seats, unclear remaining balances, slow reporting, and no way for front-desk staff on other computers to see live seat availability. This project replaces that with one desktop system on one SQL Server database, plus a reception client/server module so several desks can book over the network and see seat changes immediately.

## Project objectives

- Manage trips, clients, bookings and payments from one application.
- Keep data consistent: seat counts and balances always match bookings and payments (SQL transactions).
- Give each user role only the actions it needs.
- Provide live statistics, date-range reports and charts.
- Keep the interface responsive during long operations (CSV import/export, booking analysis) with progress and cancellation.
- Let several reception desks connect over TCP, book trips, and receive live seat updates.

## Target users and main actors

| Actor | What they do |
|---|---|
| Administrator | Full access, including managing user accounts and roles. |
| Agent | Manages trips, clients and bookings; uses the reception client to book. |
| Accountant | Registers payments; views records and reports. |
| Viewer | Read-only access to records and reports. |
| Reception desk (TCP client) | Signs in from another computer, checks availability, requests bookings, receives seat notifications. |
| Server operator | Starts/stops the reception server, monitors connected clients and logs, broadcasts announcements. |

## Main functional requirements

1. Sign in with hashed passwords; create the first administrator on an empty database.
2. Create, read, update, search and filter trips and clients; deactivate or delete records safely.
3. Create bookings that reserve seats, and cancel bookings that restore seats, inside SQL transactions.
4. Register payments that update the booking balance in the same transaction.
5. Show a dashboard and date-range reports with GDI+ charts (revenue, booking activity, top destinations).
6. Manage user accounts and roles (administrators only).
7. Export tables to CSV, import clients from CSV, and analyze bookings in the background with progress, cancellation and error handling.
8. Run a TCP reception server that serves at least two clients at once, handles booking requests, and broadcasts seat updates, echo, chat and announcements.

## Main modules and features

| Module | Screens / projects | Features |
|---|---|---|
| Authentication & users | LoginForm, UsersControl | PBKDF2-SHA256 password hashing, first-admin setup, roles and active status |
| Dashboard | DashboardControl, MetricCard, RevenueChart | Totals, recent bookings, revenue chart (GDI+) |
| Trips & clients | TripsControl, ClientsControl, RecordsPanel, dialogs | CRUD, parameterized search and filters, DataGridView binding, validation |
| Bookings & payments | BookingsControl, PaymentsControl, ReservationService | Transactional booking, cancellation and payment |
| Reports | ReportsControl, BookingsChart, ReportService | Date-range statistics and charts |
| Data Tools | DataToolsControl, DataTransferService, BookingAnalysisService | Async CSV export/import, dedicated worker Thread, progress, cancellation |
| Network | TravelAgency.Server, TravelAgency.Client, TravelAgency.Network | TCP client/server, framing, multi-client, broadcast, graceful shutdown |

## Technologies used

- C# and .NET 8 (Windows Forms, GDI+)
- SQL Server Express with ADO.NET (`Microsoft.Data.SqlClient`)
- Tasks, `async`/`await`, `Thread`, `CancellationToken`, `IProgress<T>`, `lock`, `SemaphoreSlim`
- `TcpListener`, `TcpClient`, `NetworkStream`, UTF-8 JSON messages
- Visual Studio 2022, Git and GitHub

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

In Visual Studio, open the root solution. To run all three applications together, right-click the solution, choose **Configure Startup Projects**, select **Multiple startup projects**, and set `TravelAgencyManagementSystem`, `TravelAgency.Server` and `TravelAgency.Client` to **Start**. The Client project can be started more than once (right-click it, **Debug > Start New Instance**) to test several clients. On an empty Users table, select **Sign in** to create the first administrator, then sign in with the credentials you chose. Passwords must be 12–256 characters and are stored as salted PBKDF2-SHA256 hashes. The sample script creates no accounts.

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

## Multithreading and asynchronous programming

The management application has a **Data Tools** page (`UserControls/DataToolsControl.cs`, data code in `Data/DataTransferService.cs`):

- **Export to CSV** (Bookings, Payments or Clients) streams rows with `SqlDataReader.ReadAsync` and writes them with `StreamWriter.WriteLineAsync`.
- **Import clients from CSV** validates every row and inserts the rows in one SQL transaction. A duplicate email is skipped, an invalid row is counted and ignored, and a cancel or failure rolls everything back. Use `Database/SampleClientsImport.csv` (2,000 valid rows, one duplicate and two invalid rows) to try it.
- **Booking analysis on a dedicated Thread** (`Data/BookingAnalysisService.cs`): **Analyze bookings** creates a worker with `new Thread(...)` (`IsBackground = true`) and calls `Start()`. The thread reads every booking with blocking ADO.NET calls and totals bookings, cancellations, travelers, booked, collected and outstanding amounts per destination. A `TaskCompletionSource` hands the result back so the button handler can `await` it, and the results fill a `DataGridView`. Cancel also cancels the running SQL command.
- Export and import run through `Task.Run` and `async/await`. All three operations leave the window free to move, resize and navigate while they run.
- **Progress:** `Progress<TransferProgress>` updates a `ProgressBar`, a percentage and a status label from real row counts. States shown: Ready, Processing, Cancelling, Completed, Cancelled, Failed.
- **Cancellation:** the Cancel button calls `CancellationTokenSource.Cancel()`; the code uses `ThrowIfCancellationRequested`, handles `OperationCanceledException` separately from errors, deletes a half-written export file, rolls back an import, and re-enables the buttons so the operation can be started again.
- **Thread safety:** UI changes from other threads go through `InvokeRequired`, `Invoke` and `BeginInvoke`; the shared "an operation is running" flag is protected with `lock`.
- **Exceptions:** `try/catch/finally` everywhere; errors are logged and shown, never swallowed.

## Network module (TCP Client/Server)

| Project | Role |
|---|---|
| `TravelAgency.Network` | Shared library: `NetMessage`, message types and `MessageFramer` (4-byte length prefix + UTF-8 JSON, so message boundaries survive the TCP byte stream). |
| `TravelAgency.Server` | Reception server (WinForms). Uses `TcpListener`, `AcceptTcpClientAsync`, one Task per client, and the same ADO.NET data layer and database as the management application. |
| `TravelAgency.Client` | Reception client (WinForms). Uses `TcpClient`, `ConnectAsync`, `GetStream`, `ReadAsync`/`WriteAsync` in a continuous receive loop. |

**Feature:** a reception desk (client) signs in with an account from the Users table, lists bookable trips with live seat counts, checks the availability of a trip and requests a booking. The server runs the same transactional `CreateBookingAsync` used by the desktop application, replies with the booking number, and **broadcasts a seat-count notification** to every connected client, whose trip grid refreshes automatically. Clients can also send a message to the other clients, use an echo test, and receive announcements broadcast by the server operator.

### Start the server and connect a client

1. Set up the database and create an administrator (see above). An account with the role Administrator or Agent can book; Accountant and Viewer accounts can sign in and look but not book.
2. Start `TravelAgency.Server`. The default listen address is `127.0.0.1` and the port is `5050`. Click **Start server**.
3. Start `TravelAgency.Client` (start it twice to test two clients). Enter the server address `127.0.0.1` and port `5050`, click **Connect**, sign in, and use **Refresh trips**, **Check availability**, **Request booking** and the message buttons.
4. To test on two computers on the same network, start the server with the listen address `0.0.0.0`, allow the port in Windows Firewall, and enter the server computer's LAN IP address in the client.

Notes: passwords are sent over plain TCP, as taught in the labs, so use this only on a trusted network; a real deployment would add TLS (`SslStream`). The server needs the same `TravelAgencyDB` connection string as the management application (`TravelAgency.Server/App.config`).

### Implemented network features

- Multi-client server: each client is handled by an independent Task; the connected-client list, task list and counters are protected by `lock`; each client has a `SemaphoreSlim` write lock so concurrent writes cannot interleave frames.
- Bidirectional continuous communication: request/reply (matched by `RequestId`) plus server pushes (notification, broadcast, chat, shutdown notice) on one open connection.
- Responsive GUIs: every network call is `async`; background events reach the UI through `BeginInvoke`.
- Server GUI: start/stop, address and port, connected clients (with signed-in user), activity log, broadcast, disconnect a selected client, message counters.
- Client GUI: address and port, connect/disconnect (disconnect also cancels a pending connect), sign in, trips grid, booking, messages, communication history, controls enabled by connection state.
- Validation before any network call (empty or invalid address, invalid port, empty message, not connected, already connected, server already running).
- Error handling: refused connection, wrong address, timeout, port in use, lost connection, server shutdown with clients connected, invalid frames; the GUI returns to a usable state after each.
- Graceful shutdown: the server tells clients it is stopping, cancels the receive loops, stops the listener and closes the sockets; closing either window releases its connections. The server can be restarted and clients can reconnect.

See `NETWORK_TESTING.md` for the manual test checklist.

## Troubleshooting and verification

If the application cannot connect, check the SQL Server service, instance name, Windows login permissions and database name. If it reports missing tables, run setup on the configured instance using the order above. If setup reports existing tables, verify the existing schema before continuing. For details of the Release build, isolated SQL tests, application tests and remaining checks, see [TEST_REPORT.md](TEST_REPORT.md).

## Team

CS312 – Modern Development Tools, Group 41.

Project documentation: [docs/Travel_Agency_Documentation.docx](docs/Travel_Agency_Documentation.docx)
