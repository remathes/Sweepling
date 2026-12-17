using System.Diagnostics;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
namespace Sweepling;

public sealed record Item(string Path, string Root, long Size, DateTime Touched);

public sealed class ScanResult
{
    public required Rule Rule { get; init; }
    public List<Item> Items { get; } = [];
    public List<string> Roots { get; } = [];
    public long Bytes { get; set; }
    public long Count { get; set; }
    public int Denied { get; set; }
    public string? Blocked { get; set; }
    /// <summary>A program that must close before this can be cleaned, if one was open at scan time.</summary>
    public string? Running { get; set; }
}

public sealed class CleanResult
{
    public int Deleted, Skipped;
    public long Bytes;
    public List<string> Log { get; } = [];
}

public static class Engine
{
    static bool IsIo(Exception e) => e is IOException or UnauthorizedAccessException;

    public static string? RunningBlocker(Rule r)
    {
        foreach (var n in r.NotWhileRunning)
        {
            var ps = Process.GetProcessesByName(n);
            foreach (var p in ps) p.Dispose();
            if (ps.Length > 0) return n;
        }
        return null;
    }

    public static List<string> Expand(string path)
    {
        var parts = Environment.ExpandEnvironmentVariables(path).Replace('/', '\\').Split('\\');
        if (parts[0].Length != 2 || parts[0][1] != ':') return [];
        var cur = new List<string> { parts[0] + "\\" };
        foreach (var s in parts.Skip(1).Where(s => s.Length > 0))
        {
            if (!s.Contains('*')) { cur = cur.Select(c => Path.Combine(c, s)).ToList(); continue; }
            var next = new List<string>();
            foreach (var c in cur)
                try { next.AddRange(new DirectoryInfo(c).EnumerateDirectories().Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0 && FileSystemName.MatchesSimpleExpression(s, d.Name)).Select(d => d.FullName)); }
                catch (Exception e) when (IsIo(e)) { }
            cur = next;
        }
        return cur.Where(Directory.Exists).Select(Path.GetFullPath).ToList();
    }

    /// <summary>Walks a folder without ever entering or returning a link.</summary>
    public static IEnumerable<FileInfo> Walk(string root, Action? denied = null, CancellationToken ct = default)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            FileSystemInfo[] entries;
            try { entries = new DirectoryInfo(stack.Pop()).GetFileSystemInfos(); }
            catch (Exception e) when (IsIo(e)) { denied?.Invoke(); continue; }
            foreach (var e in entries)
            {
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (e is FileInfo f) yield return f; else stack.Push(e.FullName);
            }
        }
    }

    public static bool Matches(Rule r, string name) =>
        r.Patterns.Any(p => p is "*" or "*.*" || FileSystemName.MatchesSimpleExpression(p, name));

    static DateTime Touched(FileSystemInfo f) => f.LastWriteTimeUtc > f.CreationTimeUtc ? f.LastWriteTimeUtc : f.CreationTimeUtc;

    /// <summary>All files a rule covers, ignoring its age and keep-newest limits.</summary>
    public static List<Item> Find(Rule r, ScanResult res, CancellationToken ct = default)
    {
        foreach (var root in r.Paths.SelectMany(Expand).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (SafePaths.WhyNot(root, r) is { } why) { res.Blocked = why; continue; }
            res.Roots.Add(root);
        }
        // Drop roots nested in another root so nothing is counted twice.
        var roots = res.Roots.ToList();
        res.Roots.RemoveAll(a => roots.Any(b => !a.Equals(b, StringComparison.OrdinalIgnoreCase) && SafePaths.IsSameOrInside(a, b)));
        var all = new List<Item>();
        foreach (var root in res.Roots)
            foreach (var f in Walk(root, () => res.Denied++, ct))
                if (Matches(r, f.Name)) all.Add(new(f.FullName, root, f.Length, Touched(f)));
        return all;
    }

    public static ScanResult Scan(Rule r, CancellationToken ct = default)
    {
        var res = new ScanResult { Rule = r };
        if (r.RecycleBin) { (res.Bytes, res.Count) = Shell.QueryBin(); return res; }
        var cutoff = DateTime.UtcNow.AddHours(-r.MinAgeHours);
        res.Items.AddRange(Find(r, res, ct).OrderByDescending(i => i.Touched).Skip(r.KeepNewest)
            .Where(i => r.MinAgeHours <= 0 || i.Touched < cutoff));
        res.Bytes = res.Items.Sum(i => i.Size);
        res.Count = res.Items.Count;
        res.Running = RunningBlocker(r);
        return res;
    }

    static readonly Dictionary<string, string> AppNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome", ["msedge"] = "Edge", ["firefox"] = "Firefox", ["brave"] = "Brave", ["opera"] = "Opera",
        ["steam"] = "Steam", ["steamwebhelper"] = "Steam",
        ["Battle.net"] = "Battle.net", ["EpicGamesLauncher"] = "Epic Games", ["EpicWebHelper"] = "Epic Games",
        ["EADesktop"] = "EA app", ["EABackgroundService"] = "EA app", ["GalaxyClient"] = "GOG Galaxy", ["GalaxyClient Helper"] = "GOG Galaxy",
        ["upc"] = "Ubisoft Connect", ["UplayWebCore"] = "Ubisoft Connect", ["RiotClientServices"] = "Riot Client", ["RiotClientUx"] = "Riot Client",
        ["OneDrive"] = "OneDrive", ["ms-teams"] = "Teams", ["Teams"] = "Teams", ["Spotify"] = "Spotify", ["Discord"] = "Discord",
    };
    public static string AppName(string exe) => AppNames.TryGetValue(exe, out var n) ? n : exe;

    /// <summary>Asks each program to close like clicking X, then ends what is still running after the wait. Returns what is still open.</summary>
    public static List<string> CloseApps(IEnumerable<string> exes, int waitMs = 10000)
    {
        var names = exes.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // Steam closes cleanly only through its own command.
        if (names.Contains("steam", StringComparer.OrdinalIgnoreCase) && BuiltIn.SteamPath() is { } sp && File.Exists(sp + @"\steam.exe"))
            try { Process.Start(new ProcessStartInfo(sp + @"\steam.exe", "-shutdown") { UseShellExecute = false })?.Dispose(); } catch (Exception e) when (e is System.ComponentModel.Win32Exception) { }
        foreach (var p in names.SelectMany(Process.GetProcessesByName)) using (p) try { p.CloseMainWindow(); } catch (InvalidOperationException) { }
        var until = DateTime.UtcNow.AddMilliseconds(waitMs);
        while (DateTime.UtcNow < until && names.Any(Running)) Thread.Sleep(500);
        foreach (var p in names.SelectMany(Process.GetProcessesByName))
            using (p) try { p.Kill(true); p.WaitForExit(5000); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return [.. names.Where(Running)];

        static bool Running(string n) { var ps = Process.GetProcessesByName(n); foreach (var p in ps) p.Dispose(); return ps.Length > 0; }
    }

    /// <summary>Deletes only what the scan listed, rechecking each file first.</summary>
    public static CleanResult Clean(ScanResult s, CancellationToken ct = default)
    {
        var c = new CleanResult();
        var r = s.Rule;
        if (RunningBlocker(r) is { } n) { c.Skipped = (int)s.Count; c.Log.Add($"{r.Name}: skipped, {AppName(n)} is still open"); return c; }
        if (r.RecycleBin)
        {
            if (Shell.EmptyBin()) { c.Deleted = (int)s.Count; c.Bytes = s.Bytes; } else c.Skipped = (int)s.Count;
            c.Log.Add($"{r.Name}: {(c.Skipped == 0 ? "emptied" : "could not be emptied")}, {Fmt.Size(c.Bytes)}");
            return c;
        }
        if (r.DeliveryOptimization)
        {
            // The Delivery Optimization service owns these files; its own command clears them safely.
            var (code, outp) = Cmd.PowerShell("Delete-DeliveryOptimizationCache -Force");
            var left = s.Roots.SelectMany(root => Walk(root)).Sum(f => { try { return f.Length; } catch (IOException) { return 0L; } });
            c.Bytes = Math.Max(0, s.Bytes - left);
            c.Deleted = (int)s.Count;
            if (code != 0) { c.Deleted = 0; c.Skipped = (int)s.Count; }
            c.Log.Add(code == 0 ? $"{r.Name}: cleared {Fmt.Size(c.Bytes)}" : $"{r.Name}: could not be cleared ({outp.Trim()})");
            return c;
        }
        var okDirs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var batch = new List<Item>();
        foreach (var i in s.Items)
        {
            if (ct.IsCancellationRequested) break;
            if (!StillSafe(i, r, okDirs)) { c.Skipped++; continue; }
            if (r.Recycle)
            {
                batch.Add(i);
                if (batch.Count >= 100) Flush();
                continue;
            }
            try
            {
                // Opening this way fails if any other program is using the file.
                using (new FileStream(i.Path, FileMode.Open, FileAccess.Read, FileShare.Delete)) File.Delete(i.Path);
                c.Deleted++; c.Bytes += i.Size;
            }
            catch (Exception e) when (IsIo(e)) { c.Skipped++; }
        }
        Flush();
        if (!r.Recycle && r.Patterns.Contains("*"))
            foreach (var root in s.Roots)
                if (SafePaths.WhyNot(root, r) == null) RemoveEmpty(root, DateTime.UtcNow.AddHours(-r.MinAgeHours));
        c.Log.Add($"{r.Name}: {(r.Recycle ? "recycled" : "deleted")} {c.Deleted:N0} files, {Fmt.Size(c.Bytes)}; skipped {c.Skipped:N0}");
        return c;

        void Flush()
        {
            if (batch.Count == 0) return;
            Shell.Recycle(batch.Select(b => b.Path));
            foreach (var b in batch) if (File.Exists(b.Path)) c.Skipped++; else { c.Deleted++; c.Bytes += b.Size; }
            batch.Clear();
        }
    }

    static bool StillSafe(Item i, Rule r, Dictionary<string, bool> okDirs)
    {
        try
        {
            var full = Path.GetFullPath(i.Path);
            if (!SafePaths.IsSameOrInside(full, i.Root)) return false;
            var dir = Path.GetDirectoryName(full)!;
            if (!okDirs.TryGetValue(dir, out var ok))
                okDirs[dir] = ok = SafePaths.WhyNot(i.Root, r) == null && SafePaths.LinkIn(dir) == null;
            var f = new FileInfo(full);
            return ok && f.Exists && (f.Attributes & FileAttributes.ReparsePoint) == 0
                && f.Length == i.Size && Touched(f) == i.Touched; // changed since the scan: leave it
        }
        catch (Exception e) when (IsIo(e)) { return false; }
    }

    static void RemoveEmpty(string root, DateTime cutoff)
    {
        DirectoryInfo[] subs;
        try { subs = new DirectoryInfo(root).GetDirectories(); }
        catch (Exception e) when (IsIo(e)) { return; }
        foreach (var d in subs)
        {
            if ((d.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            RemoveEmpty(d.FullName, cutoff);
            if (d.CreationTimeUtc > cutoff) continue;
            try { if (!d.EnumerateFileSystemInfos().Any()) d.Delete(false); }
            catch (Exception e) when (IsIo(e)) { }
        }
    }
}

public static class Fmt
{
    public static string Size(long b)
    {
        double a = Math.Abs((double)b);
        string s = b < 0 ? "-" : "";
        return a >= 1L << 30 ? $"{s}{a / (1L << 30):0.00} GB" : a >= 1 << 20 ? $"{s}{a / (1 << 20):0.0} MB" : $"{s}{a / 1024:0} KB";
    }
}

static class Shell
{
    [StructLayout(LayoutKind.Sequential)]
    struct BinInfo { public int cb; public long size, items; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FileOp
    {
        public IntPtr hwnd; public uint func;
        public string from; public string? to;
        public ushort flags; public bool aborted;
        public IntPtr map; public string? title;
    }

    [DllImport("shell32", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] static extern int SHQueryRecycleBin(string? root, ref BinInfo info);
    [DllImport("shell32", CharSet = CharSet.Unicode, EntryPoint = "SHEmptyRecycleBinW")] static extern int SHEmptyRecycleBin(IntPtr h, string? root, uint flags);
    [DllImport("shell32", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] static extern int SHFileOperation(ref FileOp op);

    public static (long, long) QueryBin()
    {
        var i = new BinInfo { cb = Marshal.SizeOf<BinInfo>() };
        return SHQueryRecycleBin(null, ref i) == 0 ? (i.size, i.items) : (0, 0);
    }

    public static bool EmptyBin() => SHEmptyRecycleBin(0, null, 7) == 0; // the app has already asked

    public static void Recycle(IEnumerable<string> files)
    {
        // ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI | WANTNUKEWARNING:
        // Windows still asks if a file can't go to the bin.
        var op = new FileOp { func = 3, from = string.Join('\0', files) + "\0\0", flags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000 };
        SHFileOperation(ref op);
    }
}
