namespace Sweepling;

static class Ui
{
    /// <summary>The wizard icon at a given size (window: large, tray: small).</summary>
    public static Icon AppIcon(Size size)
    {
        using var s = typeof(Ui).Assembly.GetManifestResourceStream("Sweepling.ico");
        return s == null ? SystemIcons.Shield : new Icon(s, size);
    }

    /// <summary>A wrapped line of text across the top that grows tall enough for its text at any width and scaling.</summary>
    public static Label Intro(string t)
    {
        var l = new Label { Dock = DockStyle.Top, AutoSize = false, Padding = new(2, 0, 2, 10), Text = t, ForeColor = Theme.Muted, Font = Theme.Ui(), BackColor = Theme.PageBg };
        void Size()
        {
            var w = Math.Max(50, l.Width - l.Padding.Horizontal);
            var h = TextRenderer.MeasureText(l.Text, l.Font, new Size(w, int.MaxValue), TextFormatFlags.WordBreak).Height + l.Padding.Vertical;
            if (l.Height != h) l.Height = h;
        }
        l.SizeChanged += (_, _) => Size();
        l.FontChanged += (_, _) => Size();
        l.HandleCreated += (_, _) => Size();
        return l;
    }

    public static void ShowLog(IWin32Window owner, string title, string head, IEnumerable<string> lines)
    {
        using var f = new Form
        {
            Text = title, StartPosition = FormStartPosition.CenterParent, Font = Theme.Ui(), BackColor = Theme.PageBg,
            Icon = AppIcon(SystemInformation.IconSize), AutoScaleMode = AutoScaleMode.Dpi, Padding = new(14), MinimizeBox = false
        };
        f.ClientSize = new(f.LogicalToDeviceUnits(780), f.LogicalToDeviceUnits(420));
        var top = new Label { Dock = DockStyle.Top, AutoSize = false, Height = f.LogicalToDeviceUnits(34), Text = "✨ " + head, Font = Theme.Semibold(11), ForeColor = Theme.Ink };
        var box = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill,
            Font = new Font("Consolas", 9.5f), BorderStyle = BorderStyle.None, BackColor = Color.White, ForeColor = Theme.Ink,
            Text = string.Join("\r\n", lines)
        };
        var frame = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Line, Padding = new(1) };
        var inner = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new(8) };
        inner.Controls.Add(box); frame.Controls.Add(inner);
        var ok = Theme.Primary("Close"); ok.DialogResult = DialogResult.OK;
        var bar = Theme.Bar(ok); bar.FlowDirection = FlowDirection.RightToLeft;
        f.Controls.Add(frame); f.Controls.Add(bar); f.Controls.Add(top);
        f.AcceptButton = ok; f.CancelButton = ok;
        box.Select(0, 0);
        f.ShowDialog(owner);
    }

    public static bool NeedsAdmin(IWin32Window owner, bool needed)
    {
        if (!needed || Environment.IsPrivilegedProcess) return false;
        MessageBox.Show(owner, "Some of these need administrator. Close Sweepling and open it again, answering Yes to the Windows prompt.", "Sweepling");
        return true;
    }
}

public sealed class GamingPanel : UserControl
{
    readonly CheckGrid list = new();
    readonly Dictionary<string, DataGridViewRow> rows = [];
    readonly Button apply = Theme.Primary("Apply ticked..."), undo = Theme.Secondary("Undo ticked..."), suggested = Theme.Secondary("Tick suggested"), refresh = Theme.Secondary("Refresh");
    readonly Label status = Theme.Status("");
    readonly ProgressBar working = Theme.Working();
    readonly List<Tweak> tweaks = Tweaks.Gaming();
    readonly Dictionary<string, bool> on = [];
    readonly TweakUndo u;
    bool busy, firstCheck = true;

    public GamingPanel(TweakUndo undoStore)
    {
        u = undoStore; Dock = DockStyle.Fill; BackColor = Theme.PageBg;
        list.AddColumn("Tweak"); list.AddColumn("Now"); list.AddColumn("Needs"); list.AddColumn("What it does", fill: true);
        Controls.Add(Theme.Page("Tick tweaks, then Apply. Nothing changes until you press Apply, and each one can be undone later. " +
            "Security (Defender, Memory Integrity, Windows Update) is never touched.", list, Theme.Bar(apply, undo, suggested, refresh, working, status)));
        apply.Click += async (_, _) => await Run(true);
        undo.Click += async (_, _) => await Run(false);
        refresh.Click += async (_, _) => await RefreshAsync();
        suggested.Click += (_, _) => { foreach (var r in list.Items) list.SetTicked(r, ((Tweak)r.Tag!).Ticked); };
        list.Begin();
        foreach (var g in tweaks.GroupBy(t => t.Group))
        {
            list.AddHeading(g.Key);
            foreach (var t in g)
            {
                var needs = string.Join(", ", new[] { t.Admin ? "admin" : "", t.After }.Where(s => s != ""));
                rows[t.Id] = list.AddItem(t, t.Ticked, t.Name, "", needs, t.Note);
            }
        }
        list.End();
        _ = RefreshAsync();
    }

    async Task RefreshAsync()
    {
        if (busy) return;
        Busy(true, "Checking your current settings...");
        try
        {
            var states = await Task.Run(() => tweaks.ToDictionary(t => t.Id, t => { try { return Tweaks.IsOn(t, u); } catch { return false; } }));
            foreach (var t in tweaks)
            {
                var r = rows[t.Id];
                on[t.Id] = states[t.Id];
                var cell = r.Cells[2];
                cell.Value = states[t.Id] ? "✓ On" : "Off";
                cell.Style.ForeColor = cell.Style.SelectionForeColor = states[t.Id] ? Theme.Good : Theme.Muted;
                cell.Style.Font = states[t.Id] ? Theme.Semibold() : null;
                // Ticks show what should be on: anything already on starts ticked, alongside the suggestions.
                if (firstCheck && states[t.Id]) list.SetTicked(r, true);
            }
            firstCheck = false;
            var n = states.Count(s => s.Value);
            status.Text = n == tweaks.Count ? "✨ Every tweak is on." : $"{n} of {tweaks.Count} on";
        }
        finally { Busy(false); }
    }

    void Busy(bool b, string? text = null)
    {
        busy = b; apply.Enabled = undo.Enabled = refresh.Enabled = suggested.Enabled = list.Enabled = !b;
        working.Visible = b;
        if (text != null) status.Text = text;
    }

    async Task Run(bool applying)
    {
        var todo = list.Ticked<Tweak>().Where(t => on.TryGetValue(t.Id, out var o) && o != applying).ToList();
        if (todo.Count == 0)
        {
            MessageBox.Show(this, applying ? "Every ticked tweak is already on." : "None of the ticked tweaks are on.", "Sweepling");
            return;
        }
        if (Ui.NeedsAdmin(this, todo.Any(t => t.Admin))) return;
        var firstTime = applying && u.RestorePoint == null;
        var text = (applying ? "Turn these on?" : "Undo these, putting back what was there before?") + "\n\n" +
                   string.Join("\n", todo.Select(t => "  " + t.Name)) +
                   (firstTime ? "\n\nFirst, Sweepling makes a Windows restore point, so you can roll the whole PC back if anything goes wrong." : "");
        if (MessageBox.Show(this, text, "Sweepling", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

        var log = new List<string>();
        if (firstTime)
        {
            Busy(true, "Making a restore point (this can take a minute)...");
            var (res, detail) = await Task.Run(() => Restore.Make(false));
            Busy(false);
            if (res == RestoreResult.Off)
            {
                var a = MessageBox.Show(this, "System Restore is turned off on this PC, so there is nothing to roll back to.\n\n" +
                    "Turn System Restore on for the Windows drive and make a restore point now? It uses a little disk space (Windows manages how much).\n\n" +
                    "Yes: turn it on and make one.   No: carry on without one.   Cancel: change nothing.",
                    "Sweepling", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (a == DialogResult.Cancel) return;
                if (a == DialogResult.Yes)
                {
                    Busy(true, "Turning on System Restore and making a restore point...");
                    (res, detail) = await Task.Run(() => Restore.Make(true));
                    Busy(false);
                }
            }
            switch (res)
            {
                case RestoreResult.Made: log.Add("OK    Made a restore point: \"Before Sweepling tweaks\""); break;
                case RestoreResult.Recent: log.Add("OK    Windows already made a restore point in the last 24 hours, so that one covers this"); break;
                case RestoreResult.Off: log.Add("NOTE  No restore point: System Restore is off"); break;
                default:
                    if (MessageBox.Show(this, $"Sweepling couldn't make a restore point:\n{detail}\n\nApply the tweaks anyway? Each one can still be undone.",
                        "Sweepling", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                    log.Add($"NOTE  No restore point: {detail}");
                    break;
            }
            if (res is RestoreResult.Made or RestoreResult.Recent) { u.RestorePoint = DateTime.Now; Store.Save("tweaks-undo.json", u); }
        }

        Busy(true, applying ? "Working a little magic..." : "Putting things back...");
        var openTaskbarSettings = false;
        try
        {
            await Task.Run(() =>
            {
                foreach (var t in todo)
                {
                    try
                    {
                        if (applying) Tweaks.Apply(t, u); else Tweaks.Undo(t, u);
                        log.Add($"OK    {(applying ? "on " : "off")}  {t.Name}");
                    }
                    catch (UnauthorizedAccessException) when (t.Regs.Any(r => r.Admin) && Environment.IsPrivilegedProcess)
                    {
                        // Even administrators are refused: Windows' User Choice Protection guards this setting.
                        if (t.Id == "widgets") openTaskbarSettings = true;
                        log.Add($"SKIP  {t.Name}: Windows protects this setting from apps. " +
                                (t.Id == "widgets" ? "Taskbar settings will open so you can switch Widgets off there." : "Change it in Windows Settings instead."));
                    }
                    catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException or IOException)
                    {
                        log.Add($"FAIL  {t.Name}: {e.Message}");
                    }
                    Store.Save("tweaks-undo.json", u);
                }
            });
        }
        finally { Store.Log(log.Select(l => "Tweak " + l)); Busy(false); }
        await RefreshAsync();
        if (!applying) foreach (var t in todo) if (!on[t.Id]) list.SetTicked(rows[t.Id], false);
        var after = todo.Select(t => t.After).Where(a => a != "").Distinct().ToList();
        var head = after.Contains("restart") ? "Done. Restart the PC to finish." : after.Contains("sign out") ? "Done. Sign out and back in to finish." : "Done.";
        Ui.ShowLog(this, "Sweepling", head, log);
        if (openTaskbarSettings) OpenTaskbarSettings();
    }

    static void OpenTaskbarSettings()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:taskbar") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}

public sealed class BloatPanel : UserControl
{
    readonly CheckGrid list = new();
    readonly Button scan = Theme.Secondary("Check what's installed"), remove = Theme.Primary("Remove ticked...");
    readonly CheckBox everyone = new() { Text = "Also for other and new user accounts", Checked = true, AutoSize = true, Margin = new(8, 12, 3, 3), ForeColor = Theme.Ink };
    readonly Label status = Theme.Status("Press Check what's installed. Checking removes nothing.");
    readonly ProgressBar working = Theme.Working();
    readonly List<BloatItem> items = Bloat.All();
    readonly TweakUndo u;
    Installed? found;
    bool busy, scanned;

    public BloatPanel(TweakUndo undoStore)
    {
        u = undoStore; Dock = DockStyle.Fill; BackColor = Theme.PageBg;
        list.AddColumn("App"); list.AddColumn("Status"); list.AddColumn("Notes", fill: true);
        Controls.Add(Theme.Page("Xbox, Microsoft Store, Game Bar, Photos and Calculator are not listed: games and Windows rely on them. " +
            "Anything removed here can be reinstalled from the Microsoft Store or the maker's website.", list, Theme.Bar(remove, scan, everyone, working, status)));
        remove.Enabled = false;
        scan.Click += async (_, _) => await ScanAsync();
        remove.Click += async (_, _) => await RemoveAsync();
        VisibleChanged += async (_, _) => { if (Visible && !scanned) await ScanAsync(); };
        Fill();
    }

    void Fill()
    {
        list.Begin();
        string? group = null;
        foreach (var b in items)
        {
            if (b.Group != group) list.AddHeading(group = b.Group);
            var present = found == null ? (bool?)null : Bloat.IsPresent(b, found, u);
            var state = present switch { null => "", true => b.Setting != null ? "On" : "Installed", false => b.Setting != null ? "✓ Off" : "✓ Not installed" };
            var row = list.AddItem(b, b.Ticked && present != false, b.Name, state, b.Note);
            if (present == false) CheckGrid.Disable(row); // nothing left to remove
        }
        list.End();
    }

    async Task ScanAsync()
    {
        if (busy) return;
        scanned = true;
        Busy(true, "Looking for bloatware...");
        try
        {
            found = await Task.Run(Bloat.Find);
            Fill();
            var n = items.Count(b => Bloat.IsPresent(b, found, u));
            status.Text = n == 0 ? "✨ Nothing to remove. This PC is clean." : $"{n} of {items.Count} found on this PC";
        }
        finally { Busy(false); }
    }

    void Busy(bool b, string? text = null)
    {
        busy = b; scan.Enabled = everyone.Enabled = list.Enabled = !b;
        remove.Enabled = !b && found != null;
        working.Visible = b;
        if (text != null) status.Text = text;
    }

    async Task RemoveAsync()
    {
        if (found == null) return;
        var todo = list.Ticked<BloatItem>().Where(b => Bloat.IsPresent(b, found, u)).ToList();
        if (todo.Count == 0) { MessageBox.Show(this, "Tick at least one app that is installed.", "Sweepling"); return; }
        if (Ui.NeedsAdmin(this, true)) return;
        var text = "Remove these?\n\n" + string.Join("\n", todo.Select(b => "  " + b.Name)) +
                   (todo.Any(b => b.Id == "onedrive") ? "\n\nOneDrive: files that live only in the cloud will stop showing on this PC. They stay safe at onedrive.com." : "") +
                   "\n\nClose these apps first. This can take a few minutes.";
        if (MessageBox.Show(this, text, "Sweepling", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;

        Busy(true, "Sweeping away bloatware...");
        var log = new List<string>();
        var all = everyone.Checked;
        try
        {
            foreach (var b in todo)
            {
                status.Text = $"Removing {b.Name}...";
                var inst = found;
                log.AddRange(await Task.Run(() =>
                {
                    try { var l = Bloat.Remove(b, inst, all, u); Store.Save("tweaks-undo.json", u); return l; }
                    catch (Exception e) { return [$"FAIL  {b.Name}: {e.Message}"]; }
                }));
            }
        }
        finally { Store.Log(log.Select(l => "Bloat " + l)); Busy(false); }
        scanned = false;
        await ScanAsync();
        Ui.ShowLog(this, "Sweepling", "Finished. Restart the PC if anything still shows in the Start menu.", log);
    }
}
