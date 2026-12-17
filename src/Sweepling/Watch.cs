using System.Text;
using System.Text.Json;
namespace Sweepling;

public sealed class Settings
{
    public List<Rule> Custom { get; set; } = [];
    public Dictionary<string, bool> Ticks { get; set; } = [];
    public int WatchMinutes { get; set; } = 10;
    public double AlertGB { get; set; } = 1;
    public double DriveAlertGB { get; set; } = 15;
    public bool Paused { get; set; }
    /// <summary>Look for a newer Sweepling on GitHub when the window opens.</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>A newer version the user chose to skip.</summary>
    public string? SkipVersion { get; set; }
    /// <summary>What "Ready to play" closed last time (app ids), so it remembers.</summary>
    public List<string>? PlayClose { get; set; }
    public bool PlayPower { get; set; } = true;
}

public sealed record Sample(DateTime T, long B);
public sealed record Alert(string Key, string Title, string Text);

public static class Store
{
    public static string Dir { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sweepling");
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public static T Load<T>(string name) where T : new()
    {
        var f = Path.Combine(Dir, name);
        try { if (File.Exists(f)) return JsonSerializer.Deserialize<T>(File.ReadAllText(f)) ?? new(); }
        catch (JsonException) { File.Copy(f, f + ".bad", true); } // keep the unreadable file, start fresh
        return new();
    }

    public static void Save<T>(string name, T value)
    {
        Directory.CreateDirectory(Dir);
        var f = Path.Combine(Dir, name);
        File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(value, Opt));
        File.Move(f + ".tmp", f, true);
    }

    public static void Log(IEnumerable<string> lines)
    {
        Directory.CreateDirectory(Dir);
        File.AppendAllLines(Path.Combine(Dir, "log.txt"), lines.Select(l => $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {l}"));
    }
}

/// <summary>Remembers sizes over time and reports anything that jumps.</summary>
public sealed class Watcher
{
    readonly Dictionary<string, List<Sample>> history;
    readonly Dictionary<string, DateTime> lastAlert = [];

    public Watcher(Dictionary<string, List<Sample>>? h = null) => history = h ?? Store.Load<Dictionary<string, List<Sample>>>("history.json");

    /// <summary>Growth over a period, measured from its lowest point so a clean-up doesn't hide new growth.</summary>
    public long Growth(string key, TimeSpan span, DateTime now)
    {
        if (!history.TryGetValue(key, out var h) || h.Count < 2) return 0;
        var w = h.Where(s => s.T >= now - span).ToList();
        return w.Count < 2 ? 0 : w[^1].B - w.Min(s => s.B);
    }

    public long? Latest(string key) => history.TryGetValue(key, out var h) && h.Count > 0 ? h[^1].B : null;

    public void Add(string key, long bytes, DateTime now)
    {
        if (!history.TryGetValue(key, out var h)) history[key] = h = [];
        h.Add(new(now, bytes));
        h.RemoveAll(s => s.T < now.AddDays(-7));
    }

    public List<Alert> Check(IEnumerable<Rule> rules, Settings set, DateTime now)
    {
        var alerts = new List<Alert>();
        foreach (var r in rules.Where(r => !r.RecycleBin))
        {
            var files = Engine.Find(r, new ScanResult { Rule = r });
            Add(r.Id, files.Sum(f => f.Size), now);
            var g = Growth(r.Id, TimeSpan.FromHours(1), now);
            if (g < set.AlertGB * (1L << 30) || !Due(r.Id, now)) continue;
            var writer = files.Where(f => f.Path.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase) && f.Size > 0)
                .OrderByDescending(f => f.Touched).Take(4).Select(f => Minidump.Program(f.Path)).FirstOrDefault(p => p != null);
            alerts.Add(new(r.Id, $"{r.Name}: +{Fmt.Size(g)} in the last hour",
                $"Now {Fmt.Size(Latest(r.Id) ?? 0)}." + (writer == null ? "" : $" The newest dumps are from {writer}.")));
        }
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var key = "drive:" + d.Name;
            Add(key, d.TotalSize - d.TotalFreeSpace, now);
            var g = Growth(key, TimeSpan.FromHours(1), now);
            if (g >= set.DriveAlertGB * (1L << 30) && Due(key, now))
                alerts.Add(new(key, $"Drive {d.Name} used {Fmt.Size(g)} in the last hour", $"{Fmt.Size(d.TotalFreeSpace)} free. A game download or install can also cause this."));
        }
        return alerts;
    }

    bool Due(string key, DateTime now)
    {
        if (lastAlert.TryGetValue(key, out var t) && now - t < TimeSpan.FromHours(6)) return false;
        lastAlert[key] = now;
        return true;
    }

    public void Save() => Store.Save("history.json", history);
}

public static class Minidump
{
    /// <summary>Name of the program a minidump came from (its first module), or null.</summary>
    public static string? Program(string file)
    {
        try
        {
            using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var b = new BinaryReader(s);
            if (b.ReadUInt32() != 0x504D444D) return null; // "MDMP"
            b.ReadUInt32();
            uint n = b.ReadUInt32(), dir = b.ReadUInt32();
            for (uint i = 0; i < Math.Min(n, 200); i++)
            {
                s.Position = dir + i * 12;
                if (b.ReadUInt32() != 4) continue; // ModuleListStream
                b.ReadUInt32();
                s.Position = b.ReadUInt32();
                if (b.ReadUInt32() == 0) return null;
                s.Position += 20; // base, size, checksum, timestamp
                s.Position = b.ReadUInt32();
                int len = b.ReadInt32();
                if (len is <= 0 or > 2000) return null;
                return Path.GetFileName(Encoding.Unicode.GetString(b.ReadBytes(len)));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }
}
