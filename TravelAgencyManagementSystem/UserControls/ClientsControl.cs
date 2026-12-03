using TravelAgencyManagementSystem.Data;
using TravelAgencyManagementSystem.Forms;

namespace TravelAgencyManagementSystem.UserControls;

public partial class ClientsControl : UserControl
{
    private Account? account;

    public ClientsControl()
    {
        InitializeComponent();
        recordsPanel.Configure("Your travelers", "Keep client information clear, organized, and easy to find.", "+  Add client",
            "ClientId",
            new GridColumn("ClientId", "Client ID", 60),
            new GridColumn("FullName", "Client name", 130),
            new GridColumn("Phone", "Phone", 115),
            new GridColumn("Email", "Email", 180),
            new GridColumn("Nationality", "Nationality", 90),
            new GridColumn("Status", "Status", 70));
        recordsPanel.SetGroupLabel("Nationality", "All nationalities");
        recordsPanel.SetStatusFilter("Active", "Inactive");
        recordsPanel.SetDeleteText("Delete client");
        recordsPanel.FiltersChangedAsync = async () =>
        {
            if (account is { } actor)
                await RefreshAsync(actor);
        };
        recordsPanel.AddRequested += async (_, _) => await ShowClientAsync("Add client", null);
        recordsPanel.EditRequested += async (_, _) => await ShowClientAsync("Edit client", recordsPanel.SelectedId);
        recordsPanel.DetailsRequested += async (_, _) => await ShowClientAsync("Client details", recordsPanel.SelectedId, true);
        recordsPanel.DeleteRequested += async (_, _) => await DeleteAsync();
    }

    internal Task<bool> RefreshAsync(Account actor) => UiOperation.RunAsync(this, async () =>
    {
        account = actor;
        recordsPanel.SetWriteAccess(actor.Role is "Administrator" or "Agent");
        recordsPanel.SetGroupOptions(await AgencyStore.Current.LoadNationalitiesAsync());
        var table = await AgencyStore.Current.SearchClientsAsync(
            recordsPanel.SearchText, recordsPanel.GroupFilter, recordsPanel.StatusFilter);
        if (!IsDisposed)
            recordsPanel.BindTable(table);
    });

    private async Task ShowClientAsync(string title, int? id, bool readOnly = false)
    {
        if (account is not { } actor || (id is null && title != "Add client"))
            return;
        Client? client = null;
        if (id is { } clientId && !await UiOperation.RunAsync(this, async () => client = await AgencyStore.Current.GetClientAsync(clientId)))
            return;

        var name = RecordDialog.TextInput(client?.FullName ?? "");
        var phone = RecordDialog.TextInput(client?.Phone ?? "");
        var email = RecordDialog.TextInput(client?.Email ?? "");
        var nationality = RecordDialog.TextInput(client?.Nationality ?? "Egyptian");
        var document = RecordDialog.TextInput(client?.PassportOrId ?? "");
        var status = RecordDialog.ChoiceInput(client?.Status ?? "Active", "Active", "Inactive");
        var address = RecordDialog.TextInput(client?.Address ?? "");
        var notes = RecordDialog.TextInput(client?.Notes ?? "");
        name.MaxLength = 100;
        phone.MaxLength = 25;
        email.MaxLength = 254;
        nationality.MaxLength = 50;
        document.MaxLength = 50;
        address.MaxLength = 200;
        notes.MaxLength = 500;
        using var dialog = new RecordDialog(title, client is null ? "New client" : $"Client #{client.Id}", readOnly,
            ("Full name", name), ("Phone number", phone), ("Email address", email), ("Nationality", nationality),
            ("Passport / ID", document), ("Status", status), ("Address", address), ("Notes", notes));
        dialog.SaveAsync = () => AgencyStore.Current.SaveClientAsync(actor.Id, new Client
        {
            Id = client?.Id ?? 0, UpdatedAt = client?.UpdatedAt ?? default, FullName = name.Text, Phone = phone.Text,
            Email = email.Text, Nationality = nationality.Text, PassportOrId = document.Text,
            Status = status.Text, Address = address.Text, Notes = notes.Text
        });
        if (dialog.ShowDialog(this) == DialogResult.OK)
            await RefreshAsync(actor);
    }

    private async Task DeleteAsync()
    {
        if (account is not { } actor || recordsPanel.SelectedRow is not { } row || recordsPanel.SelectedId is not { } id)
            return;
        if (MessageBox.Show(this,
                $"Delete {row["FullName"]}?\n\nA client without bookings is deleted permanently. " +
                "A client with bookings is kept for the booking history and marked Inactive instead.",
                "Delete client", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        var result = "";
        if (await UiOperation.RunAsync(this, async () => result = await AgencyStore.Current.DeleteClientAsync(actor.Id, id)))
        {
            MessageBox.Show(this, result, "Delete client", MessageBoxButtons.OK, MessageBoxIcon.Information);
            await RefreshAsync(actor);
        }
    }
}
