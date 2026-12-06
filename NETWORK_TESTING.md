# Multithreading and network test checklist

Run these before submission and record the result in the last column.

Preparation: build the solution in Visual Studio, run the database scripts and create an administrator. The sample data includes open trips departing in 2027 and active clients, so it is enough for the booking tests while those dates are in the future.

### Results recorded on 6 December 2026

Two kinds of result appear below:

- **GUI:** run by hand in the Windows Forms application.
- **Code:** run by a test harness that compiles the project's real `Data/*.cs`, `AgencyServer.cs`, `ClientSession.cs` and `AgencyClient.cs` and calls them directly against a temporary copy of the database (schema and sample data). These runs check the behaviour behind the screens but do not exercise the forms. 31 of 31 checks passed.

An empty Result cell means the test has not been run yet. Section B was also run in the GUI with the Server window and two Client windows (Release build, port 5050, the real `TravelAgencyDB`). The GUI run added booking BK-000014 (Sharm El Sheikh, 1 traveler) to that database.

## A. Multithreading and asynchronous programming (Data Tools page)

| # | Test | Expected | Result |
|---|---|---|---|
| A1 | Export Bookings, Payments and Clients | A CSV file opens in Excel with the same row counts as the grid | Code: pass. Clients export wrote 2010 rows plus the header, matching the table count. Bookings and Payments not exported yet. |
| A2 | Import `Database/SampleClientsImport.csv` | About 2,000 clients added, 1 duplicate skipped, 2 invalid rows ignored; progress bar moves | Code: pass. 2000 added, 1 duplicate skipped, 2 invalid rows ignored (2003 rows). |
| A3 | Move and resize the window and open other pages during an import | The window stays responsive | |
| A4 | Click Cancel during an import | State shows Cancelled; the Clients page has no imported rows (rolled back); buttons are enabled again | Code: pass. Cancelled at 20%; OperationCanceledException; client count unchanged (rolled back). |
| A5 | Start the same import again after a cancel | It runs normally | Code: pass. The import after the cancel completed normally. |
| A6 | Cancel during an export | No half-written file is left | Code: pass. Cancelled after 500 rows; no file left behind. |
| A7 | Click Import while an import runs | Buttons are disabled (and the lock rejects a second run) | |
| A8 | Import as a Viewer or Accountant | Refused with a message | Code: pass. Viewer and Accountant are both refused ("Your account cannot manage trips, clients or bookings."); no rows added. |
| A9 | Import a file with a wrong header | Failed state with a clear message | Code: pass. "The header must contain FullName, Phone, Email and Nationality columns."; no rows added. |
| A10 | Stop SQL Server, then export | Failed state with a database message; no crash | |
| A11 | Click **Analyze bookings** | The log shows the worker thread name and id; progress reaches 100%; the grid lists each destination with its totals | GUI: pass. Log showed "Booking analysis worker" (id 15, background); progress 5, 10, 12 of 12; grid listed 8 destinations; Collected total EGP 250,200 matches the dashboard revenue. |
| A12 | Click Cancel during an analysis, then run it again | State shows Cancelled; the second run completes normally | Code: pass for cancel (task ends Cancelled). GUI: a second run started a new thread (id 16) and completed. Cancel could not be clicked in the GUI because 12 bookings finish instantly. |

## B. Network application

| # | Test | Expected | Result |
|---|---|---|---|
| B1 | Start the server on 127.0.0.1:5050 | Status Listening; log shows Server started | GUI: pass. Status "Listening - 0 client(s)"; log "Server started. Listening on 127.0.0.1:5050". Code: pass. |
| B2 | Start the server a second time (second instance) | Message: port already in use | Code: pass. SocketException "Only one usage of each socket address…"; starting an already running server is also refused. |
| B3 | Connect a client, sign in | Welcome message; trips and clients load | GUI: pass. "Welcome Agency Administrator (Administrator)"; "Loaded 7 trip(s) and 10 client(s)". Code: pass; a request before sign-in is refused ("Sign in first."). |
| B4 | Connect two clients | Both appear in the server list; each signs in independently | GUI: pass. The server list showed both clients, first "(not signed in)", then testadmin after each sign-in. Code: pass; connecting an already connected client is refused. |
| B5 | Echo test and message to other clients | Echo reply; the other client shows the message | GUI: pass. Chat appeared in client 1; client 2 got "Message delivered to the other clients"; echo returned "Echo from server: echo check". Code: pass; Arabic text intact. |
| B6 | Request a booking from client 1 | Booking number shown; client 2's grid updates by itself; server log shows broadcast; the desktop app Bookings page shows the booking | GUI: pass. Client 2 booked BK-000014; client 1 logged "[Update] Sharm El Sheikh … 27 seat(s) left" and its grid changed from 28 to 27 without a refresh. Bookings page in the desktop app not checked. |
| B7 | Book more travelers than the available seats | Client message; nothing changes in the database | GUI: pass. 2 travelers on a trip with 1 seat: "Only 1 seat(s) are available on this trip." (checked by the client before sending). Code: pass; the server also refuses (29 > 28) and rolls back. |
| B8 | Broadcast an announcement from the server | Every client shows it | GUI: pass. Both clients showed "[Announcement from Server] Office closes at 6 pm"; log "Broadcast sent to 2 client(s)". Code: pass. |
| B9 | Disconnect client 1 | Client 2 keeps working; server list updates | Code: pass. The server list dropped to 1; client 2 kept working; sending from the disconnected client is refused. |
| B10 | Server: Disconnect selected | That client shows "Disconnected" and can reconnect | GUI: pass. Client #1 went to Disconnected ("The server closed the connection.") and the list dropped to 1; it reconnected later. Code: pass. Note: the server log words this as "connection lost (Unable to read data…)". |
| B11 | Stop the server while clients are connected | Clients report the shutdown and return to Disconnected; no crash | GUI: pass. Client 2 showed "[Server] The server is shutting down." and returned to Disconnected; no crash. Code: pass. |
| B12 | Restart the server; reconnect the clients | Works without restarting the programs | GUI: pass. Start server again; client 1 reconnected (listed as client #3). Code: pass. |
| B13 | Connect with an empty address, port 0 or port abc | Validation message; nothing is sent | GUI: pass. Port "abc": "Enter a port number between 1 and 65535."; empty address: "Enter the server address (for example 127.0.0.1)." |
| B14 | Connect to a port with no server | Clear "refused" message; GUI returns to Disconnected | GUI: pass. "The server refused the connection. Check that the server is running and the port is correct."; the client returned to Disconnected. Code: pass. |
| B15 | Connect to a wrong address (for example 10.255.255.1) | Timeout message after about 5 seconds; Disconnect cancels it sooner | GUI: pass for cancel. Disconnect stopped the pending connect after about 1 s ("Operation cancelled."). Code: pass; times out after 5.0 s with a clear message. |
| B16 | Kill the server process while a client is connected | Client reports the lost connection; no crash | |
| B17 | Close the server window while clients are connected | Clients are told, the listener stops, the process exits | GUI: pass. Closing the server window disconnected client 1 and the server process exited. |
| B18 | Send a message with no connection | Controls are disabled / message shown | GUI: pass. While disconnected, Send, Echo, Refresh trips, Check availability and Request booking are disabled. Code: pass; a request without a connection is refused. |
| B19 | Run the client on a second computer using the LAN IP | Works (firewall allowed) | |
| B20 | Sign in with a wrong password or an Inactive account | Error reply; the connection stays open | GUI: pass for a wrong password ("Incorrect username or password."); the client stayed connected and then signed in. Code: pass for an Inactive account ("This account is inactive."); the connection stays open. |

## C. Integration

| # | Test | Expected | Result |
|---|---|---|---|
| C1 | Existing screens (Trips, Clients, Bookings, Payments, Reports, Users) | Still work | |
| C2 | The solution builds in Release with no errors | Success | Pass. Debug and Release builds: 0 warnings, 0 errors. |
| C3 | 20 concurrent requests from two clients (framing and per-client write lock under load) | Every request gets its own reply | Code: pass. |
