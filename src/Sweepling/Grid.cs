namespace Sweepling;

/// <summary>A list with a tick box per row, group headings, and a last column whose text wraps so rows grow to fit it.
/// Each item row carries a Tag (the Rule, Tweak or app it shows); heading rows carry none.</summary>
public sealed class CheckGrid : DataGridView
{
    sealed class Heading { }
    static readonly Heading HeadingTag = new();
    bool quiet;

    /// <summary>Raised when the user ticks or unticks a row (not when code does).</summary>
    public event Action<object, bool>? TickChanged;

    public CheckGrid()
    {
        Dock = DockStyle.Fill;
        AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToResizeRows = AllowUserToOrderColumns = false;
        RowHeadersVisible = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        MultiSelect = false;
        BackgroundColor = Color.White;
        BorderStyle = BorderStyle.None;
        CellBorderStyle = DataGridViewCellBorderStyle.None;
        EnableHeadersVisualStyles = false;
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        ColumnHeadersDefaultCellStyle.BackColor = ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.Lavender;
        ColumnHeadersDefaultCellStyle.ForeColor = ColumnHeadersDefaultCellStyle.SelectionForeColor = Theme.Ink;
        ColumnHeadersDefaultCellStyle.Font = Theme.Semibold();
        ColumnHeadersDefaultCellStyle.Padding = new(2, 7, 6, 7);
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells; // rows grow when Notes wraps
        ShowCellToolTips = true;
        DoubleBuffered = true;
        Font = Theme.Ui();
        DefaultCellStyle.Padding = new(2, 4, 8, 4);
        DefaultCellStyle.ForeColor = Theme.Ink;
        DefaultCellStyle.SelectionBackColor = Theme.LavenderHi;
        DefaultCellStyle.SelectionForeColor = Theme.Ink;

        Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "", AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells, Resizable = DataGridViewTriState.False });

        // Tick boxes change at once, not when the cell loses focus.
        CurrentCellDirtyStateChanged += (_, _) => { if (IsCurrentCellDirty && CurrentCell is DataGridViewCheckBoxCell) CommitEdit(DataGridViewDataErrorContexts.Commit); };
        CellValueChanged += (_, e) =>
        {
            if (quiet || e.RowIndex < 0 || e.ColumnIndex != 0 || Rows[e.RowIndex].Tag is not { } tag || tag is Heading) return;
            TickChanged?.Invoke(tag, IsTicked(Rows[e.RowIndex]));
        };
        // Right-click selects the row first, so its menu acts on that row.
        CellMouseDown += (_, e) =>
        {
            if (e.RowIndex < 0 || Rows[e.RowIndex].Tag is Heading) return;
            if (e.Button == MouseButtons.Right) { ClearSelection(); Rows[e.RowIndex].Selected = true; CurrentCell = Rows[e.RowIndex].Cells[Math.Max(1, e.ColumnIndex)]; }
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Space || CurrentRow is not { } r || r.Tag is Heading || r.Cells[0].ReadOnly) return;
            r.Cells[0].Value = !IsTicked(r); e.Handled = true;
        };
        SelectionChanged += (_, _) =>
        {
            foreach (DataGridViewRow r in SelectedRows) if (r.Tag is Heading) r.Selected = false;
        };
        DataError += (_, e) => e.ThrowException = false;
    }

    /// <summary>Adds a text column. The last one added with fill:true takes the spare width and wraps.</summary>
    public void AddColumn(string header, bool right = false, bool fill = false)
    {
        var c = new DataGridViewTextBoxColumn { HeaderText = header, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable };
        if (right) c.DefaultCellStyle.Alignment = c.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
        if (fill)
        {
            c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            c.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            c.MinimumWidth = LogicalToDeviceUnits(160);
        }
        else c.AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells;
        Columns.Add(c);
    }

    public void Begin() { quiet = true; SuspendLayout(); Rows.Clear(); }
    public void End() { ResumeLayout(); quiet = false; }

    public void AddHeading(string name)
    {
        var i = Rows.Add();
        var r = Rows[i];
        r.Tag = HeadingTag;
        r.Cells[0] = new DataGridViewTextBoxCell();   // no tick box on a heading
        r.Cells[1].Value = name;
        r.ReadOnly = true;
        r.DefaultCellStyle.Font = Theme.Semibold(10.5f);
        r.DefaultCellStyle.ForeColor = r.DefaultCellStyle.SelectionForeColor = Theme.PurpleDark;
        r.DefaultCellStyle.SelectionBackColor = BackgroundColor;
        r.DefaultCellStyle.Padding = new(2, LogicalToDeviceUnits(8), 6, 2);
    }

    public DataGridViewRow AddItem(object tag, bool ticked, params string[] cells)
    {
        var i = Rows.Add([ticked, .. cells]);
        var r = Rows[i];
        r.Tag = tag;
        return r;
    }

    /// <summary>Greys a row out and stops it being ticked (e.g. an app that isn't installed).</summary>
    public static void Disable(DataGridViewRow r)
    {
        r.Cells[0].ReadOnly = true;
        r.DefaultCellStyle.ForeColor = r.DefaultCellStyle.SelectionForeColor = Color.FromArgb(160, 155, 180);
    }

    public IEnumerable<DataGridViewRow> Items => Rows.Cast<DataGridViewRow>().Where(r => r.Tag is not null and not Heading);
    public static bool IsTicked(DataGridViewRow r) => r.Cells[0].Value is true;
    public void SetTicked(DataGridViewRow r, bool v) { quiet = true; try { r.Cells[0].Value = v; } finally { quiet = false; } }
    public IEnumerable<T> Ticked<T>() => Items.Where(IsTicked).Select(r => r.Tag).OfType<T>();
    public object? SelectedTag => SelectedRows.Count > 0 && SelectedRows[0].Tag is not Heading ? SelectedRows[0].Tag : null;
}
