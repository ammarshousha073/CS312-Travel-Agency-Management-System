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
