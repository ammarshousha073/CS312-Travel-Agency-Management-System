# CS312 Release test report

Testing used SQL Server Express 16 on a dedicated database whose name was substituted into scratch copies of the scripts and app configuration. Tests invoked the shipped data methods and drove real WinForms controls with a dedicated test runner. The normal release config targets a local instance and was kept in the repository.

| Test | Expected | Actual | Result |
|---|---|---|---|
| Setup and seed | Five tables, three FKs and valid demo rows | Five tables, three FKs, 10 clients, 9 trips, 12 bookings, 11 payments and zero users at setup | PASS |
| Setup re-run | Protect existing records | Schema and seed scripts refused with 50001 and 50002 | PASS |
| Connection | Connect using Windows authentication and validate schema | Application initialization and SQL queries succeeded | PASS |
| Login and permissions | Bootstrap an administrator, reject bad credentials and restrict Viewer | Bootstrap and sign-in worked, bad password and Viewer access rejected, login opened MainForm through the login button | PASS |
| Client CRUD and search | Insert, read, edit, find and delete by key, preserve referenced records | Literal percent search and filters matched one record, editing persisted, unused client deleted and referenced client deactivated | PASS |
| Trip CRUD and search | Search, edit and delete unused trip, preserve active bookings | SQL search and edit succeeded, unused trip deleted and active trip deletion rejected | PASS |
| Booking and payment | Add reservation and receipt, update seats and balance, cancel unpaid booking | Booking used two seats, payment of 50 left balance of 150, unpaid cancellation restored seats and paid cancellation was rejected | PASS |
| SQL binding and selection | Bind DataTable data, select the primary key, rebind | Real grid selected SQL key, and rebind cleared stale selection | PASS |
| Screen navigation and client edit | Open records in all seven main screens, save in actual dialog and refresh | Every screen loaded SQL rows, client search selected row, edit saved and refreshed grid | PASS |
| Validation and SQL errors | Reject invalid required fields and duplicate email | ArgumentException and SQL 2627 observed from the data layer | PASS |
| Invalid connection | Initialization fails when the configured database cannot be opened | SqlException observed with a missing database | PASS |
| Transaction commit | Persist both parts of each operation | Verified booking and seat count, receipt and remaining balance from SQL | PASS |
| Controlled rollback | Force seat-update failure after booking insert, preserve prior rows and seats | Identity advanced once, row count stayed the same and seat count stayed at two | PASS |
| Reports | Totals agree with persisted records | Same-day report returned two bookings including the cancelled booking and revenue of 50. Dashboard had 14 bookings and the seed revenue plus 50 | PASS |
| Persistence | Reopen from a separate process and read saved records | A new test process saw 14 bookings and the persisted revenue | PASS |
| All write buttons and error dialogs | Repeat every operation solely through its GUI and inspect modal errors | Login, navigation, client search and client edit exercised through controls. Other writes and connection/duplicate failures were checked through the data layer | NOT TESTED for remaining full-GUI cases |
| Chart appearance | Visually compare charts to SQL totals | Verified query totals and screen load. No separate visual comparison | NOT TESTED |

Bookings have creation and cancellation workflows. Payments have creation and reading workflows. Editing bookings or payments and issuing refunds are outside the existing workflows.
