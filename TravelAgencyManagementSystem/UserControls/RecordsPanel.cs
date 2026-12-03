using System.Data;
using TravelAgencyManagementSystem.Styling;

namespace TravelAgencyManagementSystem.UserControls;

/// <summary>A grid column bound to a DataTable column (DataPropertyName).</summary>
internal sealed record GridColumn(string Field, string Header, float Weight = 100, string? Format = null);

public partial class RecordsPanel : UserControl
{
    // DataTable -> BindingSource -> DataGridView
    private readonly BindingSource bindingSource = new();
    private readonly System.Windows.Forms.Timer searchDelay = new() { Interval = 350 };
    private string keyField = "";
    private string tableTitle = "Records";
    private string allGroupsText = "All categories";
    private bool suppressFilterEvents;

    public event EventHandler? AddRequested;
    public event EventHandler? EditRequested;
    public event EventHandler? DetailsRequested;
    public event EventHandler? DeleteRequested;

    /// <summary>Runs when the search text or a filter changes. The owner re-queries SQL Server.</summary>
    internal Func<Task>? FiltersChangedAsync { get; set; }

    public RecordsPanel()
    {
        InitializeComponent();
        AppTheme.StylePrimaryButton(addButton);
        AppTheme.StyleSecondaryButton(viewDetailsButton);
        AppTheme.StyleSecondaryButton(editButton);
        AppTheme.StyleSecondaryButton(deleteButton);
        deleteButton.ForeColor = Color.FromArgb(183, 65, 77);
        AppTheme.StyleGrid(recordsGrid);
        recordsGrid.AutoGenerateColumns = false;
        recordsGrid.DataSource = bindingSource;
        searchTextBox.PlaceholderText = "Search records...";
        recordsGrid.AccessibleName = "Records";
        searchDelay.Tick += (_, _) =>
        {
            searchDelay.Stop();
            RaiseFiltersChanged();
        };
        Disposed += (_, _) =>
        {
            searchDelay.Dispose();
            bindingSource.Dispose();
        };
        tablePanel.SizeChanged += (_, _) => tablePanel.Invalidate(true);
        groupComboBox.SizeChanged += (_, _) => groupComboBox.Invalidate();
        statusComboBox.SizeChanged += (_, _) => statusComboBox.Invalidate();
    }

    public string SearchText => searchTextBox.Text.Trim();
    public string? GroupFilter => groupComboBox.SelectedIndex > 0 ? groupComboBox.Text : null;
    public string? StatusFilter => statusComboBox.SelectedIndex > 0 ? statusComboBox.Text : null;

    /// <summary>The DataRowView behind the selected grid row.</summary>
    internal DataRowView? SelectedRow => recordsGrid.CurrentRow is { Visible: true } row ? row.DataBoundItem as DataRowView : null;

    /// <summary>Primary key of the selected record, used for update and delete.</summary>
    internal int? SelectedId => SelectedRow is { } row && row[keyField] is int id ? id : null;

    internal void Configure(string title, string description, string addText, string primaryKey, params GridColumn[] columns)
    {
        headingLabel.Text = title;
        descriptionLabel.Text = description;
        addButton.Text = addText;
        addButton.Visible = addText.Length > 0;
        tableTitle = title;
        keyField = primaryKey;
        recordsGrid.Columns.Clear();
        foreach (var column in columns)
        {
            var gridColumn = new DataGridViewTextBoxColumn
            {
                Name = column.Field, DataPropertyName = column.Field, HeaderText = column.Header,
                FillWeight = column.Weight, SortMode = DataGridViewColumnSortMode.Automatic
            };
            if (column.Format is not null)
                gridColumn.DefaultCellStyle.Format = column.Format;
            recordsGrid.Columns.Add(gridColumn);
        }
        recordsGrid.AccessibleName = title;
        SetStatusFilter();
    }

    /// <summary>Binds the rows returned by SqlDataAdapter.Fill to the grid.</summary>
    internal void BindTable(DataTable table)
    {
        bindingSource.DataSource = table;
        previewLabel.Text = "SQL Server records";
        countLabel.Text = table.Rows.Count == 1 ? "1 record" : $"{table.Rows.Count} records";
        tableTitleLabel.Text = table.Rows.Count == 0 ? "No records match these filters" : tableTitle;
        UpdateActions();
    }

    internal void SetNotice(string text) => previewLabel.Text = text;

    public void SetWriteAccess(bool allowed)
    {
        addButton.Enabled = allowed;
        editButton.Visible &= allowed;
        deleteButton.Visible &= allowed;
    }

    internal void SetGroupLabel(string label, string allText)
    {
        groupLabel.Text = label;
        groupComboBox.AccessibleName = $"{label} filter";
        allGroupsText = allText;
        SetGroupOptions([]);
    }

    /// <summary>Fills the group filter from a SELECT DISTINCT query and keeps the current choice if it still exists.</summary>
    internal void SetGroupOptions(IEnumerable<string> values)
    {
        suppressFilterEvents = true;
        try
        {
            var current = GroupFilter;
            groupComboBox.Items.Clear();
            groupComboBox.Items.Add(allGroupsText);
            groupComboBox.Items.AddRange(values.Cast<object>().ToArray());
            if (current is not null && groupComboBox.Items.Contains(current))
                groupComboBox.SelectedItem = current;
            else
                groupComboBox.SelectedIndex = 0;
        }
        finally
        {
            suppressFilterEvents = false;
        }
    }

    public void SetStatusFilter(params string[] statuses)
    {
        suppressFilterEvents = true;
        try
        {
            statusComboBox.Items.Clear();
            statusComboBox.Items.Add("All statuses");
            statusComboBox.Items.AddRange(statuses);
            statusComboBox.SelectedIndex = 0;
        }
        finally
        {
            suppressFilterEvents = false;
        }
    }

    public void SetActions(bool edit, bool delete)
    {
        editButton.Visible = edit;
        deleteButton.Visible = delete;
    }

    internal void SetDeleteText(string text)
    {
        deleteButton.Text = text;
        deleteButton.Width = Math.Max(deleteButton.Width, TextRenderer.MeasureText(text, deleteButton.Font).Width + 24);
    }

    public void SetSummary(params (string Label, string Value)[] metrics)
    {
        while (summaryLayout.Controls.Count > 0)
            summaryLayout.Controls[0].Dispose();
        summaryLayout.ColumnStyles.Clear();
        summaryLayout.RowStyles.Clear();
        pageLayout.RowStyles[1].Height = 106 * DeviceDpi / 96f;
        summaryLayout.Visible = true;
        summaryLayout.ColumnCount = metrics.Length;
        summaryLayout.RowCount = 1;
        summaryLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        foreach (var metric in metrics)
        {
            summaryLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / metrics.Length));
            var card = new MetricCard(metric.Label, metric.Value, "")
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, summaryLayout.Controls.Count == metrics.Length - 1 ? 0 : 14, 0)
            };
            summaryLayout.Controls.Add(card);
        }
    }

    private void Filters_Changed(object? sender, EventArgs e)
    {
        if (suppressFilterEvents)
            return;
        searchDelay.Stop();
        if (sender == searchTextBox)
            searchDelay.Start(); // wait until the user stops typing before querying the database
        else
            RaiseFiltersChanged();
    }

    private async void RaiseFiltersChanged()
    {
        if (FiltersChangedAsync is null || IsDisposed)
            return;
        Control? focused = searchTextBox.Focused ? searchTextBox
            : groupComboBox.Focused ? groupComboBox
            : statusComboBox.Focused ? statusComboBox : null;
        await FiltersChangedAsync();
        // The page is disabled while it queries; give focus back so typing can continue.
        if (focused is { IsDisposed: false, CanFocus: true })
            focused.Focus();
    }

    private void UpdateActions()
    {
        var selected = SelectedRow is not null;
        viewDetailsButton.Enabled = selected;
        editButton.Enabled = selected;
        deleteButton.Enabled = selected;
    }

    private void AddButton_Click(object? sender, EventArgs e) => AddRequested?.Invoke(this, e);
    private void EditButton_Click(object? sender, EventArgs e) => EditRequested?.Invoke(this, e);
    private void ViewDetailsButton_Click(object? sender, EventArgs e) => DetailsRequested?.Invoke(this, e);
    private void DeleteButton_Click(object? sender, EventArgs e) => DeleteRequested?.Invoke(this, e);
    private void RecordsGrid_SelectionChanged(object? sender, EventArgs e) => UpdateActions();

    private void RecordsGrid_CellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex >= 0)
            DetailsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void RecordsGrid_CellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
    {
        if (e.ColumnIndex < 0 || recordsGrid.Columns[e.ColumnIndex].DataPropertyName != "Status" || e.CellStyle is null)
            return;
        e.CellStyle.ForeColor = e.Value?.ToString() switch
        {
            "Open" or "Active" or "Confirmed" or "Paid" => Color.FromArgb(21, 128, 103),
            "Full" or "Pending" or "Partial" => Color.FromArgb(166, 111, 20),
            "Cancelled" or "Inactive" or "Unpaid" or "Refunded" => Color.FromArgb(183, 65, 77),
            _ => AppTheme.Text
        };
        e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
    }

    private void TablePanel_Paint(object? sender, PaintEventArgs e)
    {
        if (sender is not Control panel)
            return;
        using var border = new Pen(AppTheme.Border);
        e.Graphics.DrawRectangle(border, 0, 0, panel.Width - 1, panel.Height - 1);
    }
}
