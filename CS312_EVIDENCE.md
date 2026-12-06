# CS312 ADO.NET implementation evidence

| Requirement | Source |
|---|---|
| SQL schema, PK/FK, constraints, indexes and seed | `Database/CreateTables.sql`, `Database/InsertSampleData.sql` |
| ADO.NET configuration, connection and disposal | `App.config`, `Data/Db.cs`: `OpenAsync`, `TryOpenAsync` |
| Connected reads and scalar values | `Db.ReadStringsAsync`, `Db.ScalarAsync`, `AgencyStore.GetClientAsync` |
| Writes, keys and affected rows | `AgencyStore.SaveClientAsync`, `SaveTripAsync`, `DeleteClientAsync`, `DeleteTripAsync` |
| Parameterized search and SQL filtering | `AgencyStore.SearchClientsAsync`, `SearchTripsAsync`, `Db.With`, `WithSearch` |
| Disconnected data, binding, grid selection and refresh | `Db.FillAsync`, `RecordsPanel.BindTable`, `SelectedId`, `ClientsControl.RefreshAsync` |
| Editing and validation | `ClientsControl.ShowClientAsync`, `AgencyStore.SaveClientAsync`, `CreateBookingAsync`, `RegisterPaymentAsync` |
| Exceptions and user feedback | `Forms/UiOperation.cs`: `RunAsync` |
| Transactions | `Data/ReservationService.cs`: `CreateBookingAsync`, `CancelBookingAsync`, `RegisterPaymentAsync`; `Db.SafeRollback` |
| Reports and statistics | `Data/ReportService.cs`: `LoadDashboardAsync`, `GenerateReportAsync` |

Application paths above are relative to the `TravelAgencyManagementSystem` project. Single result sets use DataTable. The application has no multi-table DataSet workflow. See [TEST_REPORT.md](TEST_REPORT.md) for execution evidence.

## Multithreading, asynchronous programming and networking

| Requirement | Source |
|---|---|
| Background work, `Task.Run`, `async/await`, responsive GUI | `UserControls/DataToolsControl.cs` (`ExportButton_Click`, `ImportButton_Click`, `RunOperationAsync`), `Data/DataTransferService.cs` |
| Creating and starting a dedicated worker `Thread` (`new Thread`, `IsBackground`, `Start()`, `TaskCompletionSource` bridge to `await`) | `Data/BookingAnalysisService.cs` (`AnalyzeBookingsOnThreadAsync`), `DataToolsControl.AnalyzeButton_Click`, `ShowAnalysis` |
| Progress reporting (`IProgress<T>` / `Progress<T>`, `ProgressBar`, status label) | `DataToolsControl.OnProgress`, `TransferProgress` |
| Cancellation (`CancellationTokenSource`, `ThrowIfCancellationRequested`, rollback and cleanup) | `DataToolsControl.CancelButton_Click`, `ExportCsvAsync`, `ImportClientsAsync` |
| Thread-safe GUI updates (`InvokeRequired`, `Invoke`, `BeginInvoke`) | `DataToolsControl.SetState`, `AppendLog`; `ServerForm.RunOnUi`; `ClientForm.RunOnUi` |
| Synchronization (`lock`, `SemaphoreSlim`) | `DataToolsControl.gate`; `AgencyServer.sync`; `ClientSession.writeLock`; `AgencyClient.sync` |
| TCP server (`TcpListener`, `AcceptTcpClientAsync`, `Start`, `Stop`) | `TravelAgency.Server/AgencyServer.cs` |
| TCP client (`TcpClient`, `ConnectAsync`, `GetStream`) | `TravelAgency.Client/AgencyClient.cs` |
| `NetworkStream`, `ReadAsync`/`WriteAsync`, UTF-8, message framing | `TravelAgency.Network/MessageFramer.cs` |
| Multi-client handling, connected-client list, disconnect handling | `AgencyServer.AcceptLoopAsync`, `HandleClientAsync`, `RemoveClient` |
| Request/reply, echo, broadcast, notification | `AgencyServer.HandleRequestAsync`, `BroadcastAsync` |
| Network GUIs, logging, input validation | `ServerForm.cs`, `ClientForm.cs` |
| Graceful shutdown, `SocketException` / `IOException` handling | `AgencyServer.StopAsync`, `AgencyClient.CleanUp`, `ClientForm.GuardAsync` |

Manual test checklist: `NETWORK_TESTING.md`.
