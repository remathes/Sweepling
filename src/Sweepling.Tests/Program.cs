using System.Diagnostics;
using System.Drawing.Imaging;
using Sweepling;

// Everything here works in a throwaway folder; no real cleanup location is ever cleaned.
int fails = 0;
void Ok(bool b, string what) { Console.WriteLine($"{(b ? "pass" : "FAIL")}  {what}"); if (!b) fails++; }

var work = args.Length > 0 ? args[0] : throw new ArgumentException("pass a scratch folder");
var box = Path.Combine(Path.GetFullPath(work), "sweep-" + Guid.NewGuid().ToString("N")[..8]);
Store.Dir = Path.Combine(box, "store");
string Dir(string n) => Directory.CreateDirectory(Path.Combine(box, n)).FullName;
string Put(string path, int size = 100, double ageHours = 0)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllBytes(path, new byte[size]);
    var t = DateTime.UtcNow.AddHours(-ageHours);
    File.SetCreationTimeUtc(path, t); File.SetLastWriteTimeUtc(path, t);
    return path;
}
Rule R(string p, params string[] pat) => new() { Id = "t", Name = "test", Custom = true, Paths = [p], Patterns = pat.Length == 0 ? ["*"] : [.. pat] };

var a = Dir("age"); var old = Put(a + @"\sub\old.tmp", 100, 100); var fresh = Put(a + @"\new.tmp");
var ra = R(a); ra.MinAgeHours = 48;
Engine.Clean(Engine.Scan(ra)); Ok(!File.Exists(old) && File.Exists(fresh), "age limit: old deleted, new kept");

var k = Dir("keep"); for (int i = 0; i < 6; i++) Put($@"{k}\{i}.dmp", 10, i); var txt = Put(k + @"\notes.txt");
var rk = R(k, "*.dmp"); rk.KeepNewest = 3; Engine.Clean(Engine.Scan(rk));
Ok(File.Exists(k + @"\0.dmp") && File.Exists(k + @"\2.dmp") && !File.Exists(k + @"\3.dmp") && File.Exists(txt), "keeps newest 3, other types untouched");

var u = Dir("use"); var used = Put(u + @"\used.tmp"); var shared = Put(u + @"\shared.tmp");
using (new FileStream(used, FileMode.Open, FileAccess.Read, FileShare.Read))
using (new FileStream(shared, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
{ var c = Engine.Clean(Engine.Scan(R(u))); Ok(c.Skipped == 2 && File.Exists(used) && File.Exists(shared), "files in use are skipped"); }

void Junction(string link, string target)
{
    var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { RedirectStandardOutput = true, UseShellExecute = false })!;
    p.WaitForExit();
    if (p.ExitCode != 0) throw new Exception("mklink failed");
}
var prec = Dir("precious"); var gem = Put(prec + @"\gem.txt", 100, 999);
var j = Dir("junc"); Junction(j + @"\link", prec); Engine.Clean(Engine.Scan(R(j)));
Ok(File.Exists(gem) && Directory.Exists(j + @"\link"), "folder links are not followed or removed");
Junction(Path.Combine(box, "rootlink"), prec);
Ok(Engine.Scan(R(Path.Combine(box, "rootlink"))).Count == 0, "a linked root is refused");

var sw = Dir("swap"); Put(sw + @"\d\gem.txt", 100, 999); File.SetLastWriteTimeUtc(sw + @"\d\gem.txt", File.GetLastWriteTimeUtc(gem)); File.SetCreationTimeUtc(sw + @"\d\gem.txt", File.GetCreationTimeUtc(gem));
var scanned = Engine.Scan(R(sw)); Directory.Delete(sw + @"\d", true); Junction(sw + @"\d", prec);
var sc = Engine.Clean(scanned); Ok(File.Exists(gem) && scanned.Count == 1 && sc.Skipped == 1, "folder swapped for a link after the scan is refused");

var ch = Dir("chg"); var cf = Put(ch + @"\f.tmp"); var cs = Engine.Scan(R(ch)); File.AppendAllText(cf, "x"); var late = Put(ch + @"\late.tmp");
Engine.Clean(cs); Ok(File.Exists(cf) && File.Exists(late), "changed or added since the scan: kept");

var ru = R(a); ru.NotWhileRunning = [Process.GetCurrentProcess().ProcessName];
Ok(Engine.Scan(ru).Running != null && Engine.Clean(Engine.Scan(ru)).Deleted == 0 && File.Exists(fresh), "not cleaned while its program runs, and the scan names it");
var dor = BuiltIn.All().Single(r => r.Id == "dosvc");
Ok(dor.DeliveryOptimization && !dor.Ticked && dor.Paths.All(p => SafePaths.WhyNot(Environment.ExpandEnvironmentVariables(p), dor) == null), "Delivery Optimization rule exists, unticked, path allowed");
var custom = System.Text.Json.JsonSerializer.Deserialize<Rule>("""{"Id":"x","DeliveryOptimization":true}""")!;
Ok(!custom.DeliveryOptimization, "settings file can't turn a custom rule into the Delivery Optimization command");
Ok(System.Text.Json.JsonSerializer.Deserialize<TweakUndo>("""{"RestorePoint":"2026-12-17T14:00:00"}""")!.RestorePoint != null &&
   System.Text.Json.JsonSerializer.Deserialize<TweakUndo>("{}")!.RestorePoint == null, "restore point date saved in undo file");
// --- 0.4.0 ---
var wc = Dir("epic"); Directory.CreateDirectory(wc + @"\Saved\webcache_4430"); Directory.CreateDirectory(wc + @"\Saved\webcache"); Directory.CreateDirectory(wc + @"\Saved\Config");
var wcx = Engine.Expand(wc + @"\Saved\webcache*");
Ok(wcx.Count == 2 && !wcx.Any(p => p.EndsWith("Config")), "folder wildcard like webcache* matches only those folders");
Ok(BuiltIn.All().Where(r => r.Group == "Game launchers" && r.Id != "steam-web").All(r => r.NotWhileRunning.Count > 0 && r.MinAgeHours >= 24 && r.Paths.All(p => SafePaths.WhyNot(Environment.ExpandEnvironmentVariables(p).Replace("*", "x"), r) == null)),
   "game launcher rules: close-first, 1 day old, paths allowed");
Ok(!BuiltIn.All().Any(r => r.Id == "epic") || Directory.Exists(Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\EpicGamesLauncher")), "launcher rules only listed when installed");

Ok(Stats.Load().Since == null && Stats.Load().Summary() == "", "no savings shown before the first clean");
Stats.Add(3L << 30); Stats.Add(1L << 30);
var st = Stats.Load();
Ok(st.Freed == 4L << 30 && st.Cleans == 2 && st.Summary().StartsWith("Swept 4.00 GB since"), "savings add up across cleans");
File.Delete(Path.Combine(Store.Dir, "stats.json")); // so screenshots don't show the test's made-up total

// Weekly clean: only a throwaway custom rule is ticked; every built-in one is unticked so nothing real is cleaned.
var wk = Dir("weekly"); var wkOld = Put(wk + @"\old.tmp", 1000, 100); var wkLocked = Dir("weekly-locked"); var wkKeep = Put(wkLocked + @"\x.tmp", 1000, 100);
var wkRule = R(wk); wkRule.Id = "wk"; var wkBusy = R(wkLocked); wkBusy.Id = "wkb"; wkBusy.NotWhileRunning = [Process.GetCurrentProcess().ProcessName];
var wkSet = new Settings { Custom = [wkRule, wkBusy], Ticks = BuiltIn.All().ToDictionary(r => r.Id, _ => false) };
wkSet.Ticks["wk"] = wkSet.Ticks["wkb"] = true;
var wkLog = AutoClean.Run(wkSet);
Ok(!File.Exists(wkOld) && File.Exists(wkKeep) && wkLog.Any(l => l.Contains("skipped")) && Stats.Load().Freed >= 1000, "weekly clean cleans what's ticked, skips open programs, adds to the total");
File.Delete(Path.Combine(Store.Dir, "stats.json"));

var stRegs = @"Software\SweeplingTest\Approved";
var fakeApp = new StartupApp("Test", "x.exe", "", false, Microsoft.Win32.RegistryHive.CurrentUser, stRegs, "Test", true);
Ok(Startup.IsEnabled(fakeApp.ApprovedHive, stRegs, "Test"), "startup app with no record counts as on");
Startup.SetEnabled(fakeApp, false); var offNow = !Startup.IsEnabled(fakeApp.ApprovedHive, stRegs, "Test");
Startup.SetEnabled(fakeApp, true); var onNow = Startup.IsEnabled(fakeApp.ApprovedHive, stRegs, "Test");
Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\SweeplingTest\Approved", false);
Ok(offNow && onNow, "startup app turned off and back on, the way Task Manager does it");
Ok(Startup.ExeOf("\"C:\\Program Files\\App\\app.exe\" --min") == @"C:\Program Files\App\app.exe" && Startup.ExeOf(@"C:\Tools\run.exe /tray") == @"C:\Tools\run.exe", "startup command's program found");
Ok(Startup.All() is { } sa && sa.All(x => x.Name.Length > 0), $"reads this PC's startup apps ({Startup.All().Count})");

Ok(new Gpu("NVIDIA GeForce RTX 4070", "32.0.15.6636", null).Display == "566.36" && new Gpu("AMD Radeon RX 7800 XT", "31.0.24027.1012", null).Display == "31.0.24027.1012", "driver version shown NVIDIA's way");
var gpus = Gpu.Find();
Ok(gpus.All(g => g.Vendor != ""), $"graphics found: {string.Join("; ", gpus.Select(g => $"{g.Name} {g.Display} {g.AgeDays} days"))}");

Ok(Updates.Parse("v0.10.2") is { } pv && pv > Updates.Parse("v0.9.9")! && Updates.Parse("nonsense") == null, "release tags compare as versions");
var gt = Tweaks.Gaming();
Ok(gt.Where(t => t.Group == "Privacy").Count() == 5 && gt.Select(t => t.Id).Distinct().Count() == gt.Count, "privacy tweaks listed, ids unique");
Ok(Bloat.All().All(b => b.Setting != null || b.Id is "skype" or "promo" || Bloat.GetAgainUrl(b) != null) && Bloat.GetAgainUrl(Bloat.All().Single(b => b.Id == "skype")) == null,
   "every removable app has a way back (except retired Skype)");
Ok(Engine.AppName("brave") == "Brave" && BuiltIn.All().Any(r => r.Id == "brave") && BuiltIn.All().Any(r => r.Id == "opera") && BuiltIn.All().Any(r => r.Id == "firefox") && BuiltIn.All().Any(r => r.Id == "chrome"), "Chrome, Edge, Firefox, Brave and Opera rules exist");
var dummy = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;
Ok(Engine.CloseApps(["PING"], 2000).Count == 0 && dummy.WaitForExit(5000), "closes a running program it was asked to close");

var rb = Dir("bin"); var bf = Put(rb + @"\sweepling-test.tmp"); var rr = R(rb); rr.Recycle = true;
Ok(Engine.Clean(Engine.Scan(rr)).Deleted == 1 && !File.Exists(bf), "recycle works (leaves one tiny test file in the bin)");

string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
foreach (var bad in new[] { @"C:\", @"C:\Users", home, win, win + @"\System32", win + @"\Temp\x", pf, pf + @"\Foo", home + @"\Documents", home + @"\AppData\Local", home + @"\Downloads\..", @"\\server\share", @"\\?\C:\Windows", "relative", @"C:\PROGRA~1\Foo", home.ToUpperInvariant() + "\\" })
    Ok(SafePaths.WhyNot(bad, R(bad)) != null, "refuses " + bad);
Ok(SafePaths.WhyNot(pf + @"\Foo", R(pf + @"\Foo", "*.dmp")) == null, "Program Files allowed for *.dmp only");
foreach (var r in BuiltIn.All()) foreach (var p in r.Paths.SelectMany(Engine.Expand))
    if (SafePaths.WhyNot(p, r) is { } why) Ok(false, $"built-in {r.Name}: {p}: {why}");

long GB = 1L << 30; var t0 = DateTime.UtcNow; var w = new Watcher([]);
w.Add("x", 32 * GB, t0); w.Add("x", 0, t0.AddMinutes(10)); w.Add("x", 2 * GB, t0.AddMinutes(20));
Ok(w.Growth("x", TimeSpan.FromHours(1), t0.AddMinutes(20)) == 2 * GB, "growth is seen right after a clean-up");
w.Add("y", 9 * GB, t0); Ok(w.Growth("y", TimeSpan.FromHours(1), t0) == 0, "first sample is not growth");
var gr = Dir("grow"); var rg = R(gr); var gs = new Settings { AlertGB = 0.001, DriveAlertGB = 1e9 };
var w2 = new Watcher([]); w2.Check([rg], gs, t0); Put(gr + @"\big.dmp", 3 << 20);
Ok(w2.Check([rg], gs, t0.AddMinutes(10)).Count == 1, "alert raised on growth"); Put(gr + @"\big2.dmp", 3 << 20);
Ok(w2.Check([rg], gs, t0.AddMinutes(20)).Count == 0, "same alert not repeated within 6 hours");

if (BuiltIn.SteamPath() is { } steam && Directory.Exists(steam + @"\dumps"))
{
    var d = Engine.Walk(steam + @"\dumps").Where(f => f.Extension == ".dmp" && f.Length > 0).OrderByDescending(f => f.LastWriteTime).FirstOrDefault();
    if (d != null) Ok(Minidump.Program(d.FullName) == "steamwebhelper.exe", "names the program behind a real Steam dump");
}
Store.Save("settings.json", new Settings { AlertGB = 2 }); Ok(Store.Load<Settings>("settings.json").AlertGB == 2, "settings round-trip");

// Tweaks: apply and undo against a throwaway HKCU key only.
{
    const string tk = @"Software\SweeplingTest";
    var cu = Microsoft.Win32.RegistryHive.CurrentUser;
    using (var regk = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(tk)) { regk.SetValue("Mix", "Other=5;SwapEffectUpgradeEnable=0;"); regk.SetValue("D", 7); }
    var t = new Tweak { Id = "t", Regs = [new(cu, tk, "D", 0, 1), new(cu, tk, "S", "0", "1"), new(cu, tk, "Absent", 3, null),
                                          new(cu, tk, "Mix", "SwapEffectUpgradeEnable=1", null, Part: true)] };
    var tu = new TweakUndo();
    Ok(!Tweaks.IsOn(t, tu), "tweak starts off");
    Tweaks.Apply(t, tu);
    using (var regk = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(tk)!)
        Ok(Tweaks.IsOn(t, tu) && (int)regk.GetValue("D")! == 0 && (string)regk.GetValue("S")! == "0" && (string)regk.GetValue("Mix")! == "Other=5;SwapEffectUpgradeEnable=1;", "tweak applied, other parts of a list kept");
    Tweaks.Apply(t, tu); // applying twice must not overwrite the saved originals
    Tweaks.Undo(t, tu);
    using (var regk = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(tk)!)
        Ok((int)regk.GetValue("D")! == 7 && regk.GetValue("S") == null && regk.GetValue("Absent") == null && (string)regk.GetValue("Mix")! == "Other=5;SwapEffectUpgradeEnable=0;",
           "undo restores exact old values, removes added ones");
    Tweaks.Apply(t, tu); tu.Old.Clear(); Tweaks.Undo(t, tu); // nothing saved: falls back to Windows defaults
    using (var regk = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(tk)!)
        Ok((int)regk.GetValue("D")! == 1 && (string)regk.GetValue("S")! == "1" && (string)regk.GetValue("Mix")! == "Other=5;", "undo without saved values uses defaults");
    Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(tk);

    // Read-only checks against the real PC.
    var real = Tweaks.Gaming().Select(g => $"{g.Name}: {(Tweaks.IsOn(g, new()) ? "on" : "off")}").ToList();
    Console.WriteLine("      real tweaks: " + string.Join("; ", real));
    var inst = Bloat.Find();
    Ok(inst.Packages.Count > 10 && inst.Programs.Count > 5, $"lists installed apps ({inst.Packages.Count} Store, {inst.Programs.Count} desktop)");
    Console.WriteLine("      bloat found: " + string.Join("; ", Bloat.All().Where(b => Bloat.IsPresent(b, inst, new())).Select(b =>
        b.Name + " [" + string.Join(",", Bloat.PackagesFor(b, inst).Concat(Bloat.ProgramsFor(b, inst).Select(p => p.Name + " => " + p.Command))) + "]")));
    Ok(Bloat.Wild("Facebook.Instagram*").IsMatch("Facebook.InstagramBeta") && !Bloat.Wild("Microsoft.Teams*").IsMatch("MicrosoftTeams"), "wildcards");
    Ok(!Bloat.All().SelectMany(b => b.Appx).Any(a => Bloat.Wild(a).IsMatch("Microsoft.XboxGamingOverlay") || Bloat.Wild(a).IsMatch("Microsoft.WindowsStore") || Bloat.Wild(a).IsMatch("Microsoft.ZuneMusic")),
       "never targets Xbox, Store or Media Player");
}

// The grid: headings can't be ticked, items can, disabled items can't be ticked by the user.
{
    using var g = new CheckGrid();
    g.AddColumn("Name"); g.AddColumn("Notes", fill: true);
    g.Begin(); g.AddHeading("Group"); var aItem = g.AddItem("a", false, "A", "note"); var bItem = g.AddItem("b", true, "B", ""); CheckGrid.Disable(bItem); g.End();
    Ok(g.Items.Count() == 2 && g.Rows[0].Cells[0] is not DataGridViewCheckBoxCell, "heading row has no tick box");
    g.SetTicked(aItem, true);
    Ok(g.Ticked<string>().OrderBy(x => x).SequenceEqual(["a", "b"]) && bItem.Cells[0].ReadOnly, "ticks read back; disabled row is read-only");
    Ok(g.Columns[^1].DefaultCellStyle.WrapMode == DataGridViewTriState.True && g.Columns[^1].AutoSizeMode == DataGridViewAutoSizeColumnMode.Fill, "notes column wraps and fills");
}

// Picture of the real window after a real scan. Scanning only.
if (args.Length > 1)
{
    var th = new Thread(() =>
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); Application.EnableVisualStyles();
        using var f = new MainForm(new Settings(), new Watcher([]));
        f.Shown += async (_, _) => { await f.ScanAsync(); using var b = new Bitmap(f.Width, f.Height); f.DrawToBitmap(b, new(0, 0, f.Width, f.Height)); b.Save(args[1], ImageFormat.Png);
            for (int ti = 1; ti < 4; ti++)
            {
                f.ShowPage(ti); await Task.Delay(ti == 2 ? 8000 : 2000);
                using var tb = new Bitmap(f.Width, f.Height); f.DrawToBitmap(tb, new(0, 0, f.Width, f.Height));
                tb.Save(Path.ChangeExtension(args[1], $".tab{ti}.png"), ImageFormat.Png);
            }
            // Narrow window: notes should wrap onto more lines rather than cut off.
            f.ShowPage(1); f.Width = f.LogicalToDeviceUnits(820); await Task.Delay(1500);
            using (var nb = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(nb, new(0, 0, f.Width, f.Height)); nb.Save(Path.ChangeExtension(args[1], ".narrow.png"), ImageFormat.Png); }
            Application.Exit(); };
        Application.Run(f);
    });
    th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
}
Directory.Delete(j + @"\link"); Directory.Delete(Path.Combine(box, "rootlink")); Directory.Delete(sw + @"\d");
Directory.Delete(box, true);
Console.WriteLine(fails == 0 ? "ALL PASSED" : $"{fails} FAILED");
return fails;
