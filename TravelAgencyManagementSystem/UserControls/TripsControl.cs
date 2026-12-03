using TravelAgencyManagementSystem.Data;
using TravelAgencyManagementSystem.Forms;

namespace TravelAgencyManagementSystem.UserControls;

public partial class TripsControl : UserControl
{
    private Account? account;

    public TripsControl()
    {
        InitializeComponent();
        recordsPanel.Configure("Explore your trips", "Organize destinations, departures, and travel experiences.", "+  Add trip",
            "TripId",
            new GridColumn("TripId", "Trip ID", 60),
            new GridColumn("Destination", "Destination", 150),
            new GridColumn("DepartureDate", "Departure", 105, "dd MMM yyyy"),
            new GridColumn("Duration", "Days", 60),
            new GridColumn("Price", "Price (EGP)", 95, "N2"),
            new GridColumn("Seats", "Booked / Total", 100),
            new GridColumn("Status", "Status", 80));
        recordsPanel.SetGroupLabel("Destination", "All destinations");
        recordsPanel.SetStatusFilter("Open", "Full", "Cancelled");
        recordsPanel.SetDeleteText("Delete trip");
        recordsPanel.FiltersChangedAsync = async () =>
        {
            if (account is { } actor)
                await RefreshAsync(actor);
        };
        recordsPanel.AddRequested += async (_, _) => await ShowTripAsync("Add trip", null);
        recordsPanel.EditRequested += async (_, _) => await ShowTripAsync("Edit trip", recordsPanel.SelectedId);
        recordsPanel.DetailsRequested += async (_, _) => await ShowTripAsync("Trip details", recordsPanel.SelectedId, true);
        recordsPanel.DeleteRequested += async (_, _) => await DeleteAsync();
    }

    /// <summary>Reloads the grid from SQL Server using the current search text and filters.</summary>
    internal Task<bool> RefreshAsync(Account actor) => UiOperation.RunAsync(this, async () =>
    {
        account = actor;
        recordsPanel.SetWriteAccess(actor.Role is "Administrator" or "Agent");
        recordsPanel.SetGroupOptions(await AgencyStore.Current.LoadDestinationsAsync());
        var table = await AgencyStore.Current.SearchTripsAsync(
            recordsPanel.SearchText, recordsPanel.GroupFilter, recordsPanel.StatusFilter);
        if (!IsDisposed)
            recordsPanel.BindTable(table);
    });

    private async Task ShowTripAsync(string title, int? id, bool readOnly = false)
    {
        if (account is not { } actor || (id is null && title != "Add trip"))
            return;
        Trip? trip = null;
        // Load the selected record by its primary key so the dialog shows the current database values.
        if (id is { } tripId && !await UiOperation.RunAsync(this, async () => trip = await AgencyStore.Current.GetTripAsync(tripId)))
            return;
        using var dialog = new TripDialog(title, trip, readOnly);
        dialog.SaveAsync = value => AgencyStore.Current.SaveTripAsync(actor.Id, value);
        if (dialog.ShowDialog(this) == DialogResult.OK)
            await RefreshAsync(actor);
    }

    private async Task DeleteAsync()
    {
        if (account is not { } actor || recordsPanel.SelectedRow is not { } row || recordsPanel.SelectedId is not { } id)
            return;
        if (MessageBox.Show(this,
                $"Delete the trip to {row["Destination"]}?\n\nA trip that was never booked is deleted permanently. " +
                "A trip with booking history is kept and marked Cancelled instead.",
                "Delete trip", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        var result = "";
        if (await UiOperation.RunAsync(this, async () => result = await AgencyStore.Current.DeleteTripAsync(actor.Id, id)))
        {
            MessageBox.Show(this, result, "Delete trip", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await RefreshAsync(actor);
        }
    }
}
