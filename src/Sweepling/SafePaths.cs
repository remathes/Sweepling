using System.Text.RegularExpressions;
namespace Sweepling;

public static class SafePaths
{
    static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    static readonly List<string> ProgramDirs = Norm(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
    static readonly List<string> Protected = Build();

    static List<string> Norm(params string?[] p) =>
        p.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Path.TrimEndingDirectorySeparator(Path.GetFullPath(x!))).ToList();

    static List<string> Build()
    {
        static string G(Environment.SpecialFolder s) => Environment.GetFolderPath(s);
        var home = G(Environment.SpecialFolder.UserProfile);
        // Both the real (possibly redirected) user folders and the usual literal ones.
        string[] names = ["Desktop", "Documents", "Pictures", "Music", "Videos", "Downloads", "Saved Games", "Favorites", "Contacts"];
        var bases = new[] { home, Environment.GetEnvironmentVariable("OneDrive") }.Where(b => !string.IsNullOrWhiteSpace(b));
        var literal = bases.SelectMany(b => names.Select(n => Path.Combine(b!, n))).ToArray();
        return [.. Norm(literal), .. Known()];

        List<string> Known() => Norm(Windows, G(Environment.SpecialFolder.System), G(Environment.SpecialFolder.SystemX86),
            G(Environment.SpecialFolder.ProgramFiles), G(Environment.SpecialFolder.ProgramFilesX86),
            G(Environment.SpecialFolder.CommonApplicationData), home, Path.GetDirectoryName(home),
            Path.Combine(home, "AppData"), Path.Combine(home, @"AppData\LocalLow"),
            G(Environment.SpecialFolder.LocalApplicationData), G(Environment.SpecialFolder.ApplicationData),
            G(Environment.SpecialFolder.DesktopDirectory), G(Environment.SpecialFolder.MyDocuments),
            G(Environment.SpecialFolder.MyPictures), G(Environment.SpecialFolder.MyMusic), G(Environment.SpecialFolder.MyVideos),
            Path.Combine(home, "Downloads"), Environment.GetEnvironmentVariable("OneDrive"));
    }

    public static bool IsSameOrInside(string path, string root)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        root = Path.TrimEndingDirectorySeparator(root);
        return path.Equals(root, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Null when the folder may be cleaned, otherwise the reason it may not.</summary>
    public static string? WhyNot(string path, Rule rule)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\")) return "Only folders on a local drive can be cleaned.";
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (Path.GetPathRoot(path)!.TrimEnd('\\').Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return "A whole drive can't be cleaned.";
        foreach (var p in Protected)
            if (IsSameOrInside(p, path)) return $"That folder is, or contains, a protected folder ({p}).";
        if (rule.Custom)
        {
            if (Regex.IsMatch(path, @"~\d")) return "Use the folder's full name, not its short form.";
            if (IsSameOrInside(path, Windows)) return "Folders inside Windows can't be added.";
            if (ProgramDirs.Any(p => IsSameOrInside(path, p)) && rule.Patterns.Any(p => p.Trim() is "*" or "*.*" or "*.exe" or "*.dll"))
                return "Inside Program Files, name a specific file type such as *.dmp.";
        }
        return LinkIn(path) is { } l ? $"The path goes through a folder link ({l})." : null;
    }

    /// <summary>First link (junction, symlink, mount point) on the way to this path.</summary>
    public static string? LinkIn(string path)
    {
        for (var d = new DirectoryInfo(path); d?.Parent != null; d = d.Parent)
            if (d.Exists && (d.Attributes & FileAttributes.ReparsePoint) != 0) return d.FullName;
        return null;
    }
}
