using TravelAgencyManagementSystem.Data;
using TravelAgencyManagementSystem.Forms;

namespace TravelAgencyManagementSystem.UserControls;

public partial class UsersControl : UserControl
{
    private Account? account;

    public UsersControl()
    {
        InitializeComponent();
        recordsPanel.Configure("Your agency team", "View team members, their roles, and account status.", "+  Add user",
            "UserId",
            new GridColumn("UserId", "User ID", 60),
            new GridColumn("FullName", "Full name", 140),
            new GridColumn("Username", "Username", 120),
            new GridColumn("Email", "Email", 180),
            new GridColumn("Role", "Role", 110),
            new GridColumn("Status", "Status", 80));
        recordsPanel.SetGroupLabel("Role", "All roles");
        recordsPanel.SetGroupOptions(AgencyStore.Roles);
        recordsPanel.SetStatusFilter("Active", "Inactive");
        recordsPanel.SetActions(true, false);
        recordsPanel.SetWriteAccess(false);
        recordsPanel.FiltersChangedAsync = async () =>
        {
            if (account is { } actor)
                await RefreshAsync(actor);
        };
        recordsPanel.AddRequested += async (_, _) => await ShowEditorAsync(null);
        recordsPanel.EditRequested += async (_, _) =>
        {
            if (recordsPanel.SelectedId is { } id)
                await ShowEditorAsync(id);
        };
        recordsPanel.DetailsRequested += async (_, _) => await ShowDetailsAsync();
    }

    internal Task<bool> RefreshAsync(Account actor) => UiOperation.RunAsync(this, async () =>
    {
        if (actor.Role != "Administrator")
        {
            account = null;
            recordsPanel.SetWriteAccess(false);
            recordsPanel.BindTable(new System.Data.DataTable());
            recordsPanel.SetNotice("Only administrators can view user accounts.");
            return;
        }
        var table = await AgencyStore.Current.SearchUsersAsync(
            actor.Id, recordsPanel.SearchText, recordsPanel.GroupFilter, recordsPanel.StatusFilter);
        if (IsDisposed)
            return;
        account = actor;
        recordsPanel.SetActions(true, false);
        recordsPanel.SetWriteAccess(true);
        recordsPanel.BindTable(table);
    });

    private async Task ShowEditorAsync(int? id)
    {
        if (account is not { } actor)
            return;
        UserProfile? user = null;
        if (id is { } userId && !await UiOperation.RunAsync(this, async () => user = await AgencyStore.Current.GetUserAsync(actor.Id, userId)))
            return;

        var fullName = RecordDialog.TextInput(user?.FullName ?? "");
        var username = RecordDialog.TextInput(user?.Username ?? "");
        var email = RecordDialog.TextInput(user?.Email ?? "");
        var role = RecordDialog.ChoiceInput(user?.Role ?? "Agent", AgencyStore.Roles.ToArray());
        var status = RecordDialog.ChoiceInput(user?.Status ?? "Active", "Active", "Inactive");
        var password = RecordDialog.TextInput();
        password.UseSystemPasswordChar = true;
        password.MaxLength = 256;
        fullName.MaxLength = 100;
        username.MaxLength = 32;
        email.MaxLength = 254;
        if (user?.Id == actor.Id)
            role.Enabled = status.Enabled = false;

        using var dialog = new RecordDialog(user is null ? "Add user" : "Edit user",
            user?.Username ?? "New team member", false,
            ("Full name", fullName), ("Username", username), ("Email", email), ("Role", role), ("Status", status),
            (user is null ? "Password (12+ characters)" : "New password (optional)", password));

        dialog.SaveAsync = () => AgencyStore.Current.SaveUserAsync(actor.Id,
            new UserProfile(user?.Id ?? 0, fullName.Text, username.Text, email.Text, role.Text,
                status.Text, user?.CreatedAt ?? default, user?.UpdatedAt ?? default), password.Text);
        if (dialog.ShowDialog(this) == DialogResult.OK)
            await RefreshAsync(actor);
    }

    private async Task ShowDetailsAsync()
    {
        if (account is not { } actor || recordsPanel.SelectedId is not { } id)
            return;
        UserProfile? user = null;
        if (!await UiOperation.RunAsync(this, async () => user = await AgencyStore.Current.GetUserAsync(actor.Id, id)) || user is null)
            return;
        using var dialog = new RecordDialog("User details", $"User #{user.Id}", true,
            ("Full name", RecordDialog.TextInput(user.FullName)), ("Username", RecordDialog.TextInput(user.Username)),
            ("Email", RecordDialog.TextInput(user.Email)), ("Role", RecordDialog.TextInput(user.Role)),
            ("Status", RecordDialog.TextInput(user.Status)),
            ("Created", RecordDialog.TextInput(DateTime.SpecifyKind(user.CreatedAt, DateTimeKind.Utc).ToLocalTime().ToString("g"))),
            ("Last updated", RecordDialog.TextInput(DateTime.SpecifyKind(user.UpdatedAt, DateTimeKind.Utc).ToLocalTime().ToString("g"))));
        dialog.ShowDialog(this);
    }
}
