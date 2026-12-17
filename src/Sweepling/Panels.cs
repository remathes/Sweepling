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
    readonly Button apply = Theme.Primary("Apply ticked..."), undo = Theme.Secondary("Undo ticked..."), suggested = Theme.Secondary("Tick suggested"), refresh = Theme.Secondary("Refresh"),
        play = Theme.Primary("Ready to play...");
    readonly Label status = Theme.Status("");
    readonly LinkLabel gpu = new() { AutoSize = true, Margin = new(12, 12, 3, 3), Font = Theme.Ui(), LinkColor = Theme.PurpleDark, ActiveLinkColor = Theme.Night, ForeColor = Theme.Muted };
    readonly ProgressBar working = Theme.Working();
    readonly List<Tweak> tweaks = Tweaks.Gaming();
    readonly Dictionary<string, bool> on = [];
    readonly TweakUndo u;
    readonly Settings set;
    bool busy, firstCheck = true;

    public GamingPanel(TweakUndo undoStore, Settings settings)
    {
        u = undoStore; set = settings; Dock = DockStyle.Fill; BackColor = Theme.PageBg;
        list.AddColumn("Tweak"); list.AddColumn("Now"); list.AddColumn("Needs"); list.AddColumn("What it does", fill: true);
        Controls.Add(Theme.Page("Tweaks for games, less going on in the background, and more privacy. Tick, then Apply: nothing changes until you do, and each one can be undone. " +
            "Security (Defender, Memory Integrity, Windows Update) is never touched.", list, Theme.Bar(apply, undo, suggested, refresh, play, working, status, gpu)));
        play.Click += async (_, _) => await ReadyToPlayAsync();
        gpu.LinkClicked += (_, _) => { if (gpu.Tag is string url) Links.Open(url); };
        _ = ShowGpuAsync();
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
        busy = b; apply.Enabled = undo.Enabled = refresh.Enabled = suggested.Enabled = play.Enabled = list.Enabled = !b;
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

    async Task ShowGpuAsync()
    {
        var g = (await Task.Run(Gpu.Find)).FirstOrDefault();
        if (g == null) return;
        var age = g.AgeDays is { } d ? d < 45 ? "up to date" : $"{d / 30} months old" : "date unknown";
        var old = g.AgeDays > 120;
        gpu.Text = $"Graphics: {g.Name}, driver {g.Display} ({age}).  {(old ? "Get a newer driver" : "Check for a newer driver")}";
        gpu.LinkArea = new(gpu.Text.LastIndexOf("  ", StringComparison.Ordinal) + 2, gpu.Text.Length);
        gpu.ForeColor = old ? Color.FromArgb(176, 96, 0) : Theme.Muted;
        gpu.Tag = g.DownloadUrl;
    }

    /// <summary>Closes background apps the user picks and switches to the High performance power plan.</summary>
    async Task ReadyToPlayAsync()
    {
        var running = PlayApps.Where(a => a.Exes.Any(IsRunning)).ToList();
        var power = tweaks.First(t => t.Power);
        var powerOn = on.TryGetValue("power", out var p) && p;
        if (running.Count == 0 && powerOn)
        {
            MessageBox.Show(this, "✨ All set: nothing is running in the background and the High performance plan is on. Have fun!", "Sweepling");
            return;
        }
        var chosen = set.PlayClose ?? [.. PlayApps.Where(a => a.Default).Select(a => a.Id)];
        using var f = new Form
        {
            Text = "Ready to play", StartPosition = FormStartPosition.CenterParent, Font = Theme.Ui(), BackColor = Theme.PageBg,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, AutoScaleMode = AutoScaleMode.Dpi,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new(14), Icon = Ui.AppIcon(SystemInformation.IconSize)
        };
        var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        col.Controls.Add(new Label { AutoSize = true, MaximumSize = new(f.LogicalToDeviceUnits(420), 0), ForeColor = Theme.Ink, Margin = new(0, 0, 0, 8),
            Text = running.Count == 0 ? "Nothing else is running that's worth closing." : "Close these while you play? Save anything open in them first. They open again normally later." });
        var boxes = running.Select(a => new CheckBox { Text = a.Name, Tag = a, Checked = chosen.Contains(a.Id), AutoSize = true, ForeColor = Theme.Ink }).ToList();
        col.Controls.AddRange([.. boxes]);
        var hp = new CheckBox { Text = "Switch to the High performance power plan (undo it on the list)", Checked = !powerOn && set.PlayPower, Enabled = !powerOn, AutoSize = true, ForeColor = Theme.Ink, Margin = new(3, 10, 3, 3) };
        if (powerOn) hp.Text = "High performance power plan: already on";
        col.Controls.Add(hp);
        var go = Theme.Primary("Get ready"); go.DialogResult = DialogResult.OK;
        var cancel = Theme.Secondary("Cancel"); cancel.DialogResult = DialogResult.Cancel;
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new(0, 12, 0, 0) }; buttons.Controls.AddRange([go, cancel]);
        col.Controls.Add(buttons);
        f.Controls.Add(col); f.AcceptButton = go; f.CancelButton = cancel;
        if (f.ShowDialog(this) != DialogResult.OK) return;

        var close = boxes.Where(b => b.Checked).Select(b => (PlayApp)b.Tag!).ToList();
        set.PlayClose = [.. chosen.Except(running.Select(a => a.Id)).Concat(close.Select(a => a.Id))];
        if (!powerOn) set.PlayPower = hp.Checked;
        Store.Save("settings.json", set);
        var log = new List<string>();
        Busy(true, "Getting ready...");
        try
        {
            if (close.Count > 0)
            {
                var still = await Task.Run(() => Engine.CloseApps(close.SelectMany(a => a.Exes), 5000));
                foreach (var a in close)
                    log.Add(a.Exes.Any(still.Contains) ? $"FAIL  Couldn't close {a.Name}" : $"OK    Closed {a.Name}");
            }
            if (!powerOn && hp.Checked)
                log.Add(await Task.Run(() =>
                {
                    try { Tweaks.Apply(power, u); Store.Save("tweaks-undo.json", u); return "OK    High performance power plan on"; }
                    catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { return "FAIL  Power plan: " + e.Message; }
                }));
        }
        finally { Store.Log(log.Select(l => "Play " + l)); Busy(false); }
        await RefreshAsync();
        Ui.ShowLog(this, "Sweepling", "Ready to play. Have fun!", log.Count > 0 ? log : ["Nothing needed changing."]);
    }

    sealed record PlayApp(string Id, string Name, string[] Exes, bool Default);

    /// <summary>Apps worth closing before a game. Game launchers, Discord voice and audio tools are left alone unless picked.</summary>
    static readonly List<PlayApp> PlayApps =
    [
        new("onedrive", "OneDrive (syncing pauses)", ["OneDrive"], true),
        new("teams", "Microsoft Teams", ["ms-teams", "Teams"], true),
        new("edge", "Microsoft Edge", ["msedge"], false),
        new("chrome", "Google Chrome", ["chrome"], false),
        new("brave", "Brave", ["brave"], false),
        new("firefox", "Firefox", ["firefox"], false),
        new("opera", "Opera", ["opera"], false),
        new("spotify", "Spotify", ["Spotify"], false),
        new("discord", "Discord", ["Discord"], false),
    ];

    static bool IsRunning(string exe) { var ps = System.Diagnostics.Process.GetProcessesByName(exe); foreach (var p in ps) p.Dispose(); return ps.Length > 0; }

    static void OpenTaskbarSettings()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:taskbar") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}

public sealed class BloatPanel : UserControl
{
    readonly CheckGrid list = new();
    readonly Button scan = Theme.Secondary("Check what's installed"), remove = Theme.Primary("Remove ticked..."), back = Theme.Secondary("Get one back...");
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
            "Changed your mind? Select an app and press Get one back.", list, Theme.Bar(remove, scan, back, everyone, working, status)));
        remove.Enabled = false;
        back.Click += (_, _) => GetBack();
        var menu = new ContextMenuStrip();
        var again = menu.Items.Add("Get it back...", null, (_, _) => GetBack());
        menu.Opening += (_, e) =>
        {
            if (list.SelectedTag is not BloatItem b) { e.Cancel = true; return; }
            again.Text = b.Setting != null ? "Turn it back on" : "Get it back...";
            again.Enabled = b.Setting != null || Bloat.GetAgainUrl(b) != null;
        };
        list.ContextMenuStrip = menu;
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
        busy = b; scan.Enabled = everyone.Enabled = back.Enabled = list.Enabled = !b;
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

    /// <summary>Reinstall: opens the app's Store search or download page, or turns a setting back on.</summary>
    void GetBack()
    {
        if (list.SelectedTag is not BloatItem b) { MessageBox.Show(this, "Select an app in the list first.", "Sweepling"); return; }
        if (b.Setting != null)
        {
            if (MessageBox.Show(this, $"Turn {b.Name} back on?", "Sweepling", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { Tweaks.Undo(b.Setting, u); Store.Save("tweaks-undo.json", u); Store.Log([$"Bloat OK    {b.Name}: turned back on"]); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { MessageBox.Show(this, e.Message, "Sweepling"); }
            if (found != null) Fill();
            return;
        }
        if (Bloat.GetAgainUrl(b) is { } url) Links.Open(url);
        else MessageBox.Show(this, b.Id == "skype" ? "Microsoft retired Skype in May 2025, so it can't be installed again. Microsoft Teams (free) replaced it."
                                                   : "Search the Microsoft Store for the app you want back.", "Sweepling");
    }
}

/// <summary>What starts when you sign in. Untick to stop it starting, like Task Manager's Startup tab: nothing is deleted.</summary>
public sealed class StartupPanel : UserControl
{
    readonly CheckGrid list = new();
    readonly Button apply = Theme.Primary("Apply changes..."), refresh = Theme.Secondary("Refresh"), more = Theme.Secondary("Windows startup settings");
    readonly Label status = Theme.Status("");
    bool loaded;

    public StartupPanel()
    {
        Dock = DockStyle.Fill; BackColor = Theme.PageBg;
        list.AddColumn("App"); list.AddColumn("Publisher"); list.AddColumn("Starts", fill: true);
        Controls.Add(Theme.Page("Ticked apps start when you sign in. Untick the ones you don't need straight away, then Apply: " +
            "they are not uninstalled, still open normally, and can be ticked again any time. Store apps' startup switches are in Windows startup settings.",
            list, Theme.Bar(apply, refresh, more, status)));
        apply.Click += (_, _) => ApplyChanges();
        refresh.Click += (_, _) => Fill();
        more.Click += (_, _) => Links.Open("ms-settings:startupapps");
        list.TickChanged += (_, _) => ShowChanges();
        VisibleChanged += (_, _) => { if (Visible && !loaded) Fill(); };
    }

    public void Fill()
    {
        loaded = true;
        var apps = Startup.All();
        list.Begin();
        bool? group = null;
        foreach (var a in apps)
        {
            if (a.Everyone != group) list.AddHeading((group = a.Everyone) == true ? "For everyone on this PC" : "For you");
            var row = list.AddItem(a, a.Enabled, a.Name, a.Publisher, a.Command);
            if (!a.Enabled) row.DefaultCellStyle.ForeColor = row.DefaultCellStyle.SelectionForeColor = Theme.Muted;
        }
        list.End();
        var on = apps.Count(a => a.Enabled);
        status.Text = apps.Count == 0 ? "Nothing starts with Windows from here." : $"{on} of {apps.Count} start with Windows";
        apply.Enabled = false;
    }

    List<(StartupApp App, bool On)> Changes() =>
        [.. list.Items.Where(r => r.Tag is StartupApp a && CheckGrid.IsTicked(r) != a.Enabled).Select(r => ((StartupApp)r.Tag!, CheckGrid.IsTicked(r)))];

    void ShowChanges()
    {
        var n = Changes().Count;
        apply.Enabled = n > 0;
        if (n > 0) status.Text = $"{n} change{(n == 1 ? "" : "s")} to apply";
    }

    void ApplyChanges()
    {
        var c = Changes();
        if (c.Count == 0) return;
        if (Ui.NeedsAdmin(this, c.Any(x => x.App.Everyone))) return;
        var text = string.Join("\n", c.Select(x => $"  {x.App.Name}: {(x.On ? "start with Windows" : "don't start with Windows")}"));
        if (MessageBox.Show(this, "Make these changes? They take effect next time you sign in.\n\n" + text, "Sweepling", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        var log = new List<string>();
        foreach (var (a, on) in c)
        {
            try { Startup.SetEnabled(a, on); log.Add($"OK    {a.Name}: {(on ? "starts" : "won't start")} with Windows"); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { log.Add($"FAIL  {a.Name}: {e.Message}"); }
        }
        Store.Log(log.Select(l => "Startup " + l));
        Fill();
        Ui.ShowLog(this, "Sweepling", "Done. Changes take effect next time you sign in.", log);
    }
}
