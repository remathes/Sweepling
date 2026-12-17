using Microsoft.Win32;
namespace Sweepling;

static class Program
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    [STAThread]
    static void Main(string[] args)
    {
        // --report <file>: scan everything, write a summary, delete nothing.
        if (args is ["--report", var file]) { Report(file); return; }
        // --clean: the weekly scheduled task. Cleans what is ticked, with no window, and logs it.
        if (args is ["--clean"]) { Store.Log(AutoClean.Run(Store.Load<Settings>("settings.json"))); return; }

        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Sweepling.Show");
        using var mutex = new Mutex(false, @"Local\Sweepling.Single");
        bool mine;
        try { mine = mutex.WaitOne(args.Contains("--replace") ? 10000 : 0); }
        catch (AbandonedMutexException) { mine = true; }
        if (!mine) { show.Set(); return; }

        ApplicationConfiguration.Initialize();
        try { MoveOldAutostart(); } catch (Exception e) { Store.Log([$"Autostart move failed: {e.Message}"]); }
        using var app = new Tray(show, startHidden: args.Contains("--tray"));
        Application.Run(app);
        mutex.ReleaseMutex();
    }

    static void Report(string file)
    {
        var rules = BuiltIn.All();
        rules.AddRange(Store.Load<Settings>("settings.json").Custom);
        File.WriteAllLines(file, rules.Select(r =>
        {
            var s = Engine.Scan(r);
            return $"{(r.Ticked ? "[x]" : "[ ]")} {r.Name,-26}{Fmt.Size(s.Bytes),12}{s.Count,10:N0} files  denied {s.Denied}  {s.Blocked}";
        }));
    }

    // Sweepling runs as administrator, which the Run key can't start, so sign-in uses a scheduled task instead.
    const string TaskName = "Sweepling";

    public static bool StartsWithWindows
    {
        get => Cmd.Run("schtasks.exe", $"/query /tn {TaskName}", 15000).Code == 0;
        set
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.DeleteValue("Sweepling", false);
            if (value)
            {
                var user = $"{Environment.UserDomainName}\\{Environment.UserName}";
                var (code, o) = Cmd.Run("schtasks.exe", $"/create /tn {TaskName} /tr \"\\\"{Environment.ProcessPath}\\\" --tray\" /sc onlogon /ru \"{user}\" /it /rl highest /f", 15000);
                if (code != 0) MessageBox.Show("Couldn't set Sweepling to start with Windows.\n\n" + o, "Sweepling");
            }
            else Cmd.Run("schtasks.exe", $"/delete /tn {TaskName} /f", 15000);
        }
    }

    /// <summary>Older versions used the Run key; move that to the task.</summary>
    static void MoveOldAutostart()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        if (k?.GetValue("Sweepling") != null && Environment.IsPrivilegedProcess) StartsWithWindows = true;
    }
}

sealed class Tray : ApplicationContext
{
    readonly NotifyIcon icon;
    readonly MainForm form;
    readonly Settings set = Store.Load<Settings>("settings.json");
    readonly Watcher watch = new();
    readonly System.Windows.Forms.Timer timer = new();
    readonly RegisteredWaitHandle wait;
    bool checking;

    public Tray(EventWaitHandle show, bool startHidden)
    {
        form = new MainForm(set, watch);
        _ = form.Handle; // so other threads can post to it while it is hidden
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Sweepling", null, (_, _) => Open());
        var pause = new ToolStripMenuItem("Pause watching") { Checked = set.Paused, CheckOnClick = true };
        pause.CheckedChanged += (_, _) => { set.Paused = pause.Checked; Store.Save("settings.json", set); };
        var start = new ToolStripMenuItem("Start with Windows") { Checked = Program.StartsWithWindows, CheckOnClick = true };
        start.CheckedChanged += (_, _) => Program.StartsWithWindows = start.Checked;
        menu.Items.AddRange([pause, start, new ToolStripSeparator()]);
        menu.Items.Add("Exit", null, (_, _) => Application.Exit());
        icon = new NotifyIcon { Icon = Ui.AppIcon(SystemInformation.SmallIconSize), Text = "Sweepling", ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += (_, _) => Open();
        icon.BalloonTipClicked += (_, _) => Open();
        wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => form.BeginInvoke(Open), null, -1, false);
        timer.Interval = Math.Clamp(set.WatchMinutes, 1, 1440) * 60000;
        timer.Tick += async (_, _) => await CheckAsync();
        timer.Start();
        if (!startHidden) Open();
        _ = CheckAsync();
    }

    void Open()
    {
        form.Show();
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        form.Activate();
    }

    async Task CheckAsync()
    {
        if (checking || set.Paused) return;
        checking = true;
        try
        {
            var rules = form.Rules();
            var alerts = await Task.Run(() => { var a = watch.Check(rules, set, DateTime.UtcNow); watch.Save(); return a; });
            if (alerts.Count == 0) return;
            Store.Log(alerts.Select(a => $"ALERT {a.Title}. {a.Text}"));
            icon.ShowBalloonTip(15000, alerts[0].Title, alerts[0].Text + (alerts.Count > 1 ? $" (and {alerts.Count - 1} more)" : ""), ToolTipIcon.Warning);
        }
        catch (Exception e) { Store.Log([$"Watch failed: {e.Message}"]); }
        finally { checking = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { wait.Unregister(null); timer.Dispose(); icon.Visible = false; icon.Dispose(); form.Dispose(); }
        base.Dispose(disposing);
    }
}
