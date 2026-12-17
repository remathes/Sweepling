using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
namespace Sweepling;

/// <summary>How much Sweepling has freed over time. Kept in its own file, since the weekly clean writes it too.</summary>
public sealed class Stats
{
    public long Freed { get; set; }
    public DateTime? Since { get; set; }
    public DateTime? LastClean { get; set; }
    public int Cleans { get; set; }

    public static Stats Load() => Store.Load<Stats>("stats.json");

    public static void Add(long bytes)
    {
        var s = Load();
        s.Freed += Math.Max(0, bytes); s.Since ??= DateTime.Now; s.LastClean = DateTime.Now; s.Cleans++;
        Store.Save("stats.json", s);
    }

    public string Summary() => Since == null ? "" :
        $"Swept {Fmt.Size(Freed)} since {Since:MMM d, yyyy}" + (LastClean is { } l ? $" · last clean {Ago(l)}" : "");

    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        return d.TotalMinutes < 2 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} minutes ago"
             : d.TotalDays < 1 ? $"{(int)d.TotalHours} hours ago" : d.TotalDays < 2 ? "yesterday" : $"{(int)d.TotalDays} days ago";
    }
}

/// <summary>Cleans the ticked rules once a week from a scheduled task, without any window.</summary>
public static class AutoClean
{
    public const string TaskName = "Sweepling weekly clean";

    public static bool Scheduled => Cmd.Run("schtasks.exe", $"/query /tn \"{TaskName}\"", 15000).Code == 0;

    /// <summary>Sundays at noon, or as soon as the PC is next on if it was off then.</summary>
    public static string? Set(bool on, string exe)
    {
        if (!on) { Cmd.Run("schtasks.exe", $"/delete /tn \"{TaskName}\" /f", 15000); return null; }
        var user = $"{Environment.UserDomainName}\\{Environment.UserName}";
        var (code, o) = Cmd.PowerShell($"""
            $ErrorActionPreference = 'Stop'
            $a = New-ScheduledTaskAction -Execute {Cmd.Quote(exe)} -Argument '--clean'
            $t = New-ScheduledTaskTrigger -Weekly -DaysOfWeek Sunday -At '12:00'
            $s = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 2)
            $p = New-ScheduledTaskPrincipal -UserId {Cmd.Quote(user)} -LogonType Interactive -RunLevel Highest
            Register-ScheduledTask -TaskName {Cmd.Quote(TaskName)} -Action $a -Trigger $t -Settings $s -Principal $p -Force | Out-Null
            """, 60000);
        return code == 0 ? null : o.Trim();
    }

    /// <summary>Cleans whatever is ticked. Anything whose program is open is skipped, never closed.</summary>
    public static List<string> Run(Settings set)
    {
        var log = new List<string> { "Weekly clean started" };
        long bytes = 0;
        foreach (var r in BuiltIn.All().Concat(set.Custom))
        {
            if (!(set.Ticks.TryGetValue(r.Id, out var t) ? t : r.Ticked)) continue;
            try
            {
                var s = Engine.Scan(r);
                if (s.Count == 0 || s.Blocked != null) continue;
                if (s.Running != null) { log.Add($"{r.Name}: skipped, {Engine.AppName(s.Running)} is open"); continue; }
                var c = Engine.Clean(s);
                log.AddRange(c.Log); bytes += c.Bytes;
            }
            catch (Exception e) { log.Add($"{r.Name}: failed, {e.Message}"); }
        }
        Stats.Add(bytes);
        log.Add($"Weekly clean finished: {Fmt.Size(bytes)} freed");
        return log;
    }
}

/// <summary>A program that starts when you sign in: from a Run key or a Startup folder.
/// Turning one off works like Task Manager's Startup tab: Windows' StartupApproved list, nothing deleted.</summary>
public sealed record StartupApp(string Name, string Command, string Publisher, bool Everyone, RegistryHive ApprovedHive, string ApprovedKey, string ValueName, bool Enabled);

public static class Startup
{
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static List<StartupApp> All()
    {
        var list = new List<StartupApp>();
        FromKey(RegistryHive.CurrentUser, RegistryView.Registry64, "Run", false);
        FromKey(RegistryHive.LocalMachine, RegistryView.Registry64, "Run", true);
        FromKey(RegistryHive.LocalMachine, RegistryView.Registry32, "Run32", true);
        FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), RegistryHive.CurrentUser, false);
        FromFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), RegistryHive.LocalMachine, true);
        return [.. list.OrderBy(a => a.Everyone).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)];

        void FromKey(RegistryHive hive, RegistryView view, string approved, bool everyone)
        {
            using var b = RegistryKey.OpenBaseKey(hive, view);
            using var k = b.OpenSubKey(Run);
            if (k == null) return;
            foreach (var n in k.GetValueNames().Where(n => n.Length > 0))
            {
                if (k.GetValue(n) is not string cmd || string.IsNullOrWhiteSpace(cmd)) continue;
                var exe = ExeOf(cmd);
                list.Add(new(Describe(exe) ?? n, cmd, Publisher(exe), everyone, hive, Approved + approved, n, IsEnabled(hive, Approved + approved, n)));
            }
        }

        void FromFolder(string dir, RegistryHive hive, bool everyone)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir).Where(f => !Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)))
            {
                var file = Path.GetFileName(f);
                var exe = f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? f : null;
                list.Add(new(Describe(exe) ?? Path.GetFileNameWithoutExtension(f), f, Publisher(exe), everyone, hive, Approved + "StartupFolder", file,
                    IsEnabled(hive, Approved + "StartupFolder", file)));
            }
        }
    }

    /// <summary>Windows marks a disabled entry with an odd first byte (3) and an enabled one with an even byte (2), or no entry at all.</summary>
    public static bool IsEnabled(RegistryHive hive, string key, string name)
    {
        using var b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var k = b.OpenSubKey(key);
        return k?.GetValue(name) is not byte[] { Length: > 0 } v || (v[0] & 1) == 0;
    }

    public static void SetEnabled(StartupApp a, bool on)
    {
        using var b = RegistryKey.OpenBaseKey(a.ApprovedHive, RegistryView.Registry64);
        using var k = b.CreateSubKey(a.ApprovedKey, true);
        var v = new byte[12];
        v[0] = on ? (byte)2 : (byte)3;
        if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(v, 4);
        k.SetValue(a.ValueName, v, RegistryValueKind.Binary);
    }

    /// <summary>The program a command line starts: the quoted path, or everything up to ".exe".</summary>
    public static string? ExeOf(string cmd)
    {
        cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
        var m = cmd.StartsWith('"') ? Regex.Match(cmd, "^\"([^\"]+)\"") : Regex.Match(cmd, @"^(.+?\.exe)\b", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>The program's own name ("Microsoft Edge"), when it has one: friendlier than the entry's name.</summary>
    static string? Describe(string? exe)
    {
        try { return exe != null && File.Exists(exe) && FileVersionInfo.GetVersionInfo(exe).FileDescription?.Trim() is { Length: > 1 } d ? d : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    static string Publisher(string? exe)
    {
        try { return exe != null && File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).CompanyName?.Trim() ?? "" : ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
    }
}

/// <summary>The graphics card and how old its driver is.</summary>
public sealed record Gpu(string Name, string Version, DateTime? Date)
{
    public string Vendor => Regex.IsMatch(Name, "NVIDIA|GeForce|Quadro", RegexOptions.IgnoreCase) ? "NVIDIA"
        : Regex.IsMatch(Name, "AMD|Radeon", RegexOptions.IgnoreCase) ? "AMD" : Regex.IsMatch(Name, "Intel", RegexOptions.IgnoreCase) ? "Intel" : "";

    /// <summary>NVIDIA's own number (566.36) from Windows' (32.0.15.6636); others as Windows shows them.</summary>
    public string Display
    {
        get
        {
            if (Vendor != "NVIDIA") return Version;
            var p = Version.Split('.');
            if (p.Length < 4) return Version;
            var d = (p[2] + p[3].PadLeft(4, '0'));
            return d.Length >= 5 ? d[^5..^2] + "." + d[^2..] : Version;
        }
    }

    public int? AgeDays => Date is { } d ? (int)(DateTime.Now - d).TotalDays : null;

    public string DownloadUrl => Vendor switch
    {
        "NVIDIA" => "https://www.nvidia.com/en-us/drivers/",
        "AMD" => "https://www.amd.com/en/support/download/drivers.html",
        "Intel" => "https://www.intel.com/content/www/us/en/support/detect.html",
        _ => "ms-settings:windowsupdate"
    };

    public static List<Gpu> Find()
    {
        var (code, o) = Cmd.PowerShell("Get-CimInstance Win32_VideoController | ForEach-Object { '{0}|{1}|{2}' -f $_.Name, $_.DriverVersion, $(if ($_.DriverDate) { $_.DriverDate.ToString('yyyy-MM-dd') }) }", 60000);
        if (code != 0) return [];
        return [.. o.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split('|')).Where(p => p.Length == 3)
            .Select(p => new Gpu(p[0], p[1], DateTime.TryParse(p[2], out var d) ? d : null))
            .Where(g => g.Vendor != "")
            .OrderBy(g => g.Vendor == "Intel")]; // a separate graphics card before the built-in one
    }
}

/// <summary>Asks GitHub whether a newer Sweepling has been released. Sends nothing about the PC.</summary>
public static class Updates
{
    public const string Repo = "remathes/Sweepling";
    public static Version Current => typeof(Updates).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, Math.Max(0, v.Build)) : new(0, 0, 0);

    public static async Task<(Version Version, string Url)?> CheckAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Sweepling-update-check");
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
            var url = doc.RootElement.GetProperty("html_url").GetString() ?? $"https://github.com/{Repo}/releases/latest";
            return Parse(tag) is { } v && v > Current ? (v, url) : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    public static Version? Parse(string tag) => Version.TryParse(tag.TrimStart('v', 'V'), out var v) ? new(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
}

public static class Links
{
    /// <summary>Opens a web page, Store page or Settings page with whatever Windows uses for it.</summary>
    public static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    public static string StoreSearch(string q) => "ms-windows-store://search/?query=" + Uri.EscapeDataString(q);
}
