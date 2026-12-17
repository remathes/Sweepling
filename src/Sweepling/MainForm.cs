using System.Diagnostics;
namespace Sweepling;

public sealed class MainForm : Form
{
    readonly CheckGrid list = new();
    readonly Button scan = Theme.Secondary("Scan"), clean = Theme.Primary("Clean ticked..."), add = Theme.Secondary("Add folder..."), admin = Theme.Secondary("Restart as administrator");
    readonly Label total = Theme.Status("Press Scan to start. Scanning deletes nothing.");
    readonly Label saved = new() { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new(12, 12, 3, 3), ForeColor = Theme.Muted, Font = Theme.Ui() };
    readonly CheckBox weekly = new() { Text = "Clean ticked items every week", AutoSize = true, Margin = new(8, 11, 3, 3), ForeColor = Theme.Ink };
    readonly ProgressBar working = Theme.Working();
    readonly Banner banner = new("Clean up", "Optimize for gaming", "Remove bloatware", "Startup apps");
    readonly Panel updateBar = new() { Dock = DockStyle.Top, Visible = false, BackColor = Color.FromArgb(255, 246, 214), Padding = new(16, 6, 16, 6), AutoSize = true };
    bool settingWeekly;
    readonly List<Control> pages = [];
    readonly Settings set;
    readonly Watcher watch;
    readonly Dictionary<string, ScanResult> results = [];
    bool filling, busy, cleaning;

    /// <summary>Shows page 0 (clean up), 1 (gaming), 2 (bloatware) or 3 (startup apps).</summary>
    public void ShowPage(int i) => banner.Selected = i;

    public MainForm(Settings s, Watcher w)
    {
        set = s; watch = w;
        Text = "Sweepling" + (Environment.IsPrivilegedProcess ? " (administrator)" : "");
        Font = Theme.Ui();
        BackColor = Theme.PageBg;
        AutoScaleMode = AutoScaleMode.Dpi;
        // Sizes are in 100% pixels: scale them for the display, but never bigger than the screen.
        var work = Screen.PrimaryScreen?.WorkingArea.Size ?? new Size(1280, 720);
        ClientSize = new(Math.Min(LogicalToDeviceUnits(1100), work.Width * 9 / 10), Math.Min(LogicalToDeviceUnits(700), work.Height * 9 / 10));
        MinimumSize = new(Math.Min(LogicalToDeviceUnits(700), work.Width), Math.Min(LogicalToDeviceUnits(450), work.Height));
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Ui.AppIcon(SystemInformation.IconSize);
        list.AddColumn("What"); list.AddColumn("Can free", right: true); list.AddColumn("Files", right: true);
        list.AddColumn("Last hour", right: true); list.AddColumn("Last day", right: true); list.AddColumn("Notes", fill: true);
        admin.Visible = !Environment.IsPrivilegedProcess;
        clean.Enabled = false;
        var undo = Store.Load<TweakUndo>("tweaks-undo.json");
        pages.Add(Theme.Page("Scan finds junk your PC no longer needs. Nothing is deleted until you press Clean, and Sweepling asks first. " +
            "Right-click a row to see its files.", list, Theme.Bar(clean, scan, add, admin, weekly, working, total, saved)));
        pages.Add(new GamingPanel(undo, set));
        pages.Add(new BloatPanel(undo));
        pages.Add(new StartupPanel());
        var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.PageBg };
        foreach (var p in pages) { p.Dock = DockStyle.Fill; p.Visible = false; content.Controls.Add(p); }
        pages[0].Visible = true;
        banner.PageChanged += i => { for (int k = 0; k < pages.Count; k++) pages[k].Visible = k == i; };
        Controls.Add(content); Controls.Add(updateBar); Controls.Add(banner);
        ShowSaved();
        weekly.CheckedChanged += (_, _) => SetWeekly();
        Shown += async (_, _) =>
        {
            settingWeekly = true; weekly.Checked = await Task.Run(() => AutoClean.Scheduled); settingWeekly = false;
            await CheckForUpdateAsync();
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("Show files...", null, (_, _) => ShowFiles());
        menu.Items.Add("Open folder", null, (_, _) => OpenFolder());
        var remove = menu.Items.Add("Remove custom folder", null, (_, _) => RemoveCustom());
        menu.Opening += (_, e) => { if (Sel == null) e.Cancel = true; else remove.Enabled = Sel.Custom; };
        list.ContextMenuStrip = menu;
        list.TickChanged += (tag, on) =>
        {
            if (filling || tag is not Rule r) return;
            set.Ticks[r.Id] = on; Store.Save("settings.json", set); UpdateTotal();
        };
        scan.Click += async (_, _) => await ScanAsync();
        clean.Click += async (_, _) => await CleanAsync();
        add.Click += (_, _) => AddCustom();
        admin.Click += (_, _) => Restart();
        FormClosing += (_, e) =>
        {
            if (!cleaning || e.CloseReason == CloseReason.WindowsShutDown) return;
            e.Cancel = true;
            MessageBox.Show(this, "Cleaning is still running. Close Sweepling when it finishes.", "Sweepling");
        };
        FormClosed += (_, _) => Application.ExitThread();
        Fill();
    }

    public List<Rule> Rules() => [.. BuiltIn.All(), .. set.Custom];
    Rule? Sel => list.SelectedTag as Rule;
    bool IsTicked(Rule r) => set.Ticks.TryGetValue(r.Id, out var t) ? t : r.Ticked;

    public void Fill()
    {
        filling = true;
        list.Begin();
        string? group = null;
        var now = DateTime.UtcNow;
        foreach (var r in Rules().GroupBy(x => x.Group).SelectMany(g => g)) // keep each group together under one heading
        {
            if (r.Group != group) list.AddHeading(group = r.Group);
            results.TryGetValue(r.Id, out var res);
            var note = res?.Blocked ?? (res?.Denied > 0 ? $"{res.Denied} folders need administrator. " + r.Note : r.Note);
            if (res?.Running is { } open) note = $"{Engine.AppName(open)} is open and will be closed to clean this. " + note;
            long h = watch.Growth(r.Id, TimeSpan.FromHours(1), now), d = watch.Growth(r.Id, TimeSpan.FromDays(1), now);
            var row = list.AddItem(r, IsTicked(r), r.Name, res == null ? "" : Fmt.Size(res.Bytes), res == null ? "" : res.Count.ToString("N0"),
                h > 0 ? "+" + Fmt.Size(h) : "", d > 0 ? "+" + Fmt.Size(d) : "", note);
            row.Cells[1].ToolTipText = string.Join("\n", r.Paths);
        }
        list.End(); filling = false; UpdateTotal();
    }

    IEnumerable<ScanResult> Chosen() => Rules().Where(r => IsTicked(r) && results.ContainsKey(r.Id)).Select(r => results[r.Id]).Where(r => r.Count > 0 && r.Blocked == null);

    void UpdateTotal()
    {
        if (results.Count == 0) return;
        var c = Chosen().ToList();
        total.Text = c.Count == 0 ? "✨ Nothing ticked needs sweeping." : $"✨ {Fmt.Size(c.Sum(x => x.Bytes))} ready to sweep ({c.Sum(x => x.Count):N0} files)";
        clean.Enabled = !busy && c.Count > 0;
    }

    void Busy(bool b, string? text = null)
    {
        busy = b; scan.Enabled = add.Enabled = admin.Enabled = list.Enabled = !b;
        working.Visible = b;
        if (b) clean.Enabled = false;
        if (text != null) total.Text = text;
    }

    public async Task ScanAsync()
    {
        if (busy) return;
        Busy(true, "Looking for junk...");
        try
        {
            results.Clear();
            foreach (var r in Rules())
            {
                total.Text = $"Looking in {r.Name}...";
                results[r.Id] = await Task.Run(() => Engine.Scan(r));
            }
        }
        finally { Busy(false); Fill(); }
    }

    async Task CleanAsync()
    {
        var todo = Chosen().ToList();
        if (todo.Count == 0) return;
        var lines = todo.Select(t => $"  {t.Rule.Name}: {Fmt.Size(t.Bytes)}, {t.Count:N0} files{(t.Rule.Recycle ? " (to Recycle Bin)" : "")}");
        var text = "Clean these?\n\n" + string.Join("\n", lines) + "\n\nAnything not marked Recycle Bin is deleted for good. Files in use or changed since the scan are skipped.";
        if (MessageBox.Show(this, text, "Sweepling", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        // Browsers and launchers lock their caches, so they have to close first. Ask, by name.
        var open = todo.SelectMany(t => t.Rule.NotWhileRunning).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(n => { var ps = Process.GetProcessesByName(n); foreach (var p in ps) p.Dispose(); return ps.Length > 0; }).ToList();
        var close = false;
        if (open.Count > 0)
        {
            var apps = open.Select(Engine.AppName).Distinct().ToList();
            var names = apps.Count == 1 ? apps[0] : string.Join(", ", apps.SkipLast(1)) + " and " + apps[^1];
            var ask = $"{names} {(apps.Count == 1 ? "is" : "are")} open and will be closed to clean {(apps.Count == 1 ? "it" : "them")}.\n\n" +
                      "Save anything you're working on first (forms, downloads, messages). Browsers offer to restore your tabs when you open them again.\n\n" +
                      $"Yes: close {names} and clean everything ticked.\nNo: leave {(apps.Count == 1 ? "it" : "them")} open and clean the rest.";
            var a = MessageBox.Show(this, ask, "Sweepling - close programs?", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (a == DialogResult.Cancel) return;
            close = a == DialogResult.Yes;
            if (!close) todo = todo.Where(t => !t.Rule.NotWhileRunning.Any(n => open.Contains(n, StringComparer.OrdinalIgnoreCase))).ToList();
            if (todo.Count == 0) return;
        }

        Busy(true, "Sweeping...");
        cleaning = true;
        var log = new List<string>(); long bytes = 0; int skipped = 0;
        try
        {
            if (close)
            {
                total.Text = "Closing " + string.Join(", ", open.Select(Engine.AppName).Distinct()) + "...";
                var still = await Task.Run(() => Engine.CloseApps(open));
                log.Add("Closed " + string.Join(", ", open.Select(Engine.AppName).Distinct()) +
                        (still.Count > 0 ? $" (couldn't close {string.Join(", ", still.Select(Engine.AppName).Distinct())})" : ""));
            }
            foreach (var t in todo)
            {
                total.Text = $"Sweeping {t.Rule.Name}...";
                var c = await Task.Run(() => Engine.Clean(t));
                log.AddRange(c.Log); bytes += c.Bytes; skipped += c.Skipped;
            }
        }
        finally { cleaning = false; Store.Log(log); Busy(false); }
        Stats.Add(bytes); ShowSaved();
        await ScanAsync();
        Ui.ShowLog(this, "Sweepling", $"Swept away {Fmt.Size(bytes)}." + (skipped > 0 ? $" Skipped {skipped:N0} files that were in use." : ""), log);
    }

    void ShowSaved() => saved.Text = Stats.Load().Summary();

    void SetWeekly()
    {
        if (settingWeekly) return;
        var on = weekly.Checked;
        if (on)
        {
            var ticked = Rules().Where(IsTicked).Select(r => "  " + r.Name).ToList();
            var ask = "Clean these every Sunday at noon (or the next time the PC is on)?\n\n" + string.Join("\n", ticked) +
                      "\n\nIt uses whatever is ticked at the time. Programs that are open are skipped, never closed. " +
                      "Results go in Sweepling's log, and the total shows here.";
            if (MessageBox.Show(this, ask, "Sweepling", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            { settingWeekly = true; weekly.Checked = false; settingWeekly = false; return; }
        }
        if (AutoClean.Set(on, Environment.ProcessPath!) is { } err)
        {
            MessageBox.Show(this, "Couldn't set up the weekly clean.\n\n" + err, "Sweepling", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            settingWeekly = true; weekly.Checked = !on; settingWeekly = false;
            return;
        }
        Store.Log([on ? "Weekly clean turned on" : "Weekly clean turned off"]);
    }

    async Task CheckForUpdateAsync()
    {
        if (!set.CheckForUpdates || await Updates.CheckAsync() is not { } u || u.Version.ToString() == set.SkipVersion) return;
        var text = new Label { AutoSize = true, Text = $"✨ Sweepling {u.Version} is out (you have {Updates.Current}).", ForeColor = Theme.Ink, Font = Theme.Semibold(), Margin = new(0, 6, 8, 0) };
        var get = Theme.Primary("Get it"); var skip = Theme.Secondary("Skip this version"); var never = Theme.Secondary("Don't check");
        get.Click += (_, _) => Links.Open(u.Url);
        skip.Click += (_, _) => { set.SkipVersion = u.Version.ToString(); Store.Save("settings.json", set); updateBar.Visible = false; };
        never.Click += (_, _) => { set.CheckForUpdates = false; Store.Save("settings.json", set); updateBar.Visible = false; };
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        row.Controls.AddRange([text, get, skip, never]);
        updateBar.Controls.Add(row);
        updateBar.Visible = true;
    }

    void ShowFiles()
    {
        if (Sel is not { } r || !results.TryGetValue(r.Id, out var res)) { MessageBox.Show(this, "Scan first.", "Sweepling"); return; }
        using var f = new Form { Text = r.Name, ClientSize = new(820, 480), StartPosition = FormStartPosition.CenterParent, Font = Font };
        var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, MaxLength = 0 };
        const int max = 5000;
        box.Text = string.Join("\r\n", res.Items.OrderByDescending(i => i.Size).Take(max).Select(i => $"{Fmt.Size(i.Size),12}  {i.Touched.ToLocalTime():yyyy-MM-dd HH:mm}  {i.Path}"))
            + (res.Items.Count > max ? $"\r\n... and {res.Items.Count - max:N0} smaller files" : "");
        box.Select(0, 0);
        f.Controls.Add(box); f.ShowDialog(this);
    }

    void OpenFolder()
    {
        if (Sel?.Paths.SelectMany(Engine.Expand).FirstOrDefault() is { } p) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { p } });
    }

    void RemoveCustom()
    {
        if (Sel is not { Custom: true } r) return;
        set.Custom.Remove(r); set.Ticks.Remove(r.Id); results.Remove(r.Id);
        Store.Save("settings.json", set); Fill();
    }

    void AddCustom()
    {
        using var d = new CustomDialog();
        if (d.ShowDialog(this) != DialogResult.OK || d.Result == null) return;
        set.Custom.Add(d.Result); Store.Save("settings.json", set); Fill();
    }

    void Restart()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--replace") { UseShellExecute = true, Verb = "runas" });
            Application.Exit();
        }
        catch (System.ComponentModel.Win32Exception) { } // the user said no
    }
}

public sealed class CustomDialog : Form
{
    readonly TextBox name = new() { Width = 320 }, path = new() { Width = 320 }, types = new() { Width = 320, Text = "*.dmp" };
    readonly NumericUpDown days = new() { Maximum = 3650, Value = 7 }, keep = new() { Maximum = 1000 };
    readonly CheckBox bin = new() { Text = "Send to Recycle Bin (safer, but frees space only once emptied)", Checked = true, AutoSize = true };
    public Rule? Result { get; private set; }

    public CustomDialog()
    {
        Text = "Add folder"; Font = new Font("Segoe UI", 9f); AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var t = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Padding = new(10), Dock = DockStyle.Fill };
        var browse = new Button { Text = "Browse...", AutoSize = true };
        browse.Click += (_, _) => { using var b = new FolderBrowserDialog(); if (b.ShowDialog(this) == DialogResult.OK) path.Text = b.SelectedPath; };
        void Row(string label, Control c, Control? extra = null)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            t.Controls.Add(c); t.Controls.Add(extra ?? new Label { AutoSize = true });
        }
        Row("Folder", path, browse); Row("Name", name); Row("File types", types, new Label { Text = "e.g. *.dmp; *.log", AutoSize = true, Anchor = AnchorStyles.Left });
        Row("Older than (days)", days); Row("Always keep newest", keep); Row("", bin);
        var ok = new Button { Text = "Add", AutoSize = true }; var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var f = new FlowLayoutPanel { AutoSize = true }; f.Controls.AddRange([ok, cancel]); Row("", f);
        ok.Click += (_, _) => Accept();
        AcceptButton = ok; CancelButton = cancel; Controls.Add(t);
    }

    void Accept()
    {
        var p = path.Text.Trim().TrimEnd('\\');
        var r = new Rule
        {
            Id = "custom-" + Guid.NewGuid().ToString("N"), Custom = true, Paths = [p],
            Name = name.Text.Trim() is { Length: > 0 } n ? n : Path.GetFileName(p),
            Patterns = [.. types.Text.Split([';', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)],
            MinAgeHours = (double)days.Value * 24, KeepNewest = (int)keep.Value, Recycle = bin.Checked
        };
        r.Note = (days.Value > 0 ? $"Older than {days.Value} days. " : "") + (keep.Value > 0 ? $"Keeps newest {keep.Value}. " : "") + (bin.Checked ? "To Recycle Bin." : "Deleted for good.");
        var why = p.Contains('*') || p.Contains('%') ? "Pick one folder, without * or %."
            : r.Patterns.Count == 0 ? "Enter at least one file type."
            : !Path.IsPathFullyQualified(p) || !Directory.Exists(p) ? "That folder doesn't exist."
            : SafePaths.WhyNot(p, r);
        if (why != null) { MessageBox.Show(this, why, "Can't add that folder", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        Result = r; DialogResult = DialogResult.OK;
    }
}
