using Microsoft.Win32;
namespace Sweepling;

public sealed class Rule
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Group { get; set; } = "Custom";
    /// <summary>Folders to look in. Environment variables and whole-segment * wildcards allowed.</summary>
    public List<string> Paths { get; set; } = [];
    public List<string> Patterns { get; set; } = ["*"];
    public double MinAgeHours { get; set; }
    public int KeepNewest { get; set; }
    public bool Recycle { get; set; }
    public bool Ticked { get; set; }
    public bool Custom { get; set; }
    public bool RecycleBin { get; set; }
    /// <summary>Delivery Optimization's cache: measured like a folder, cleaned by Windows' own command.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool DeliveryOptimization { get; set; }
    public List<string> NotWhileRunning { get; set; } = [];
    public string Note { get; set; } = "";
}

public static class BuiltIn
{
    public static List<Rule> All()
    {
        const string L = "%LOCALAPPDATA%", W = "%SystemRoot%";
        var r = new List<Rule>
        {
            new() { Id="user-temp", Name="Your temp files", Group="Windows", Paths=[L+@"\Temp"], MinAgeHours=48, Ticked=true, Note="Older than 2 days" },
            new() { Id="win-temp", Name="Windows temp files", Group="Windows", Paths=[W+@"\Temp"], MinAgeHours=48, Note="Older than 2 days; needs administrator" },
            new() { Id="wer", Name="Windows error reports", Group="Windows", Paths=[@"%ProgramData%\Microsoft\Windows\WER\ReportArchive", @"%ProgramData%\Microsoft\Windows\WER\ReportQueue", L+@"\Microsoft\Windows\WER\ReportArchive", L+@"\Microsoft\Windows\WER\ReportQueue"], MinAgeHours=24, Note="May need administrator" },
            new() { Id="minidump", Name="Blue screen minidumps", Group="Windows", Paths=[W+@"\Minidump"], Patterns=["*.dmp"], KeepNewest=3, Note="Keeps newest 3; needs administrator" },
            new() { Id="wu", Name="Windows Update downloads", Group="Windows", Paths=[W+@"\SoftwareDistribution\Download"], MinAgeHours=240, Note="Older than 10 days; needs administrator" },
            new() { Id="dosvc", Name="Delivery Optimization files", Group="Windows", DeliveryOptimization=true,
                    Paths=[W+@"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"],
                    Note="Update files Windows keeps to share with other PCs; needs administrator" },
            new() { Id="bin",Name="Recycle Bin", Group="Windows", RecycleBin=true, Note="Empties it for good" },
            new() { Id="appdumps", Name="App crash dumps", Group="Crash dumps", Paths=[L+@"\CrashDumps"], Patterns=["*.dmp"], KeepNewest=3, Ticked=true, Note="Keeps newest 3" },
            new() { Id="d3d", Name="DirectX shader cache", Group="Shader caches", Paths=[L+@"\D3DSCache"], MinAgeHours=168, Note="Unused 7 days; may stutter while rebuilding" },
            new() { Id="nv", Name="NVIDIA shader cache", Group="Shader caches", Paths=[L+@"\NVIDIA\DXCache", L+@"\NVIDIA\GLCache", @"%USERPROFILE%\AppData\LocalLow\NVIDIA\PerDriverVersion\DXCache"], MinAgeHours=168, Note="Unused 7 days; may stutter while rebuilding" },
        };
        Browser("chrome", "Chrome cache", L + @"\Google\Chrome\User Data");
        Browser("msedge", "Edge cache", L + @"\Microsoft\Edge\User Data");
        Browser("brave", "Brave cache", L + @"\BraveSoftware\Brave-Browser\User Data");
        r.Add(new()
        {
            Id = "opera", Name = "Opera and Opera GX cache", Group = "Browsers", Ticked = true, NotWhileRunning = ["opera"],
            Paths = [.. new[] { "Opera Stable", "Opera GX Stable" }.SelectMany(o => new[] {
                $@"{L}\Opera Software\{o}\Cache", $@"{L}\Opera Software\{o}\*\Cache", $@"{L}\Opera Software\{o}\*\Code Cache", $@"{L}\Opera Software\{o}\*\GPUCache" })],
            Note = "Cookies, logins and history are untouched"
        });
        r.Add(new() { Id="firefox", Name="Firefox cache", Group="Browsers", Paths=[L+@"\Mozilla\Firefox\Profiles\*\cache2"], NotWhileRunning=["firefox"], Ticked=true });

        if (SteamPath() is { } steam)
        {
            r.Add(new() { Id="steam-dumps", Name="Steam crash dumps", Group="Crash dumps", Paths=[steam+@"\dumps"], Patterns=["*.dmp"], KeepNewest=3, Ticked=true, Note="Keeps newest 3" });
            r.Add(new() { Id="steam-web", Name="Steam web cache", Group="Game launchers", Paths=[L+@"\Steam\htmlcache\Cache", L+@"\Steam\htmlcache\Code Cache", L+@"\Steam\htmlcache\*\Cache", L+@"\Steam\htmlcache\*\Code Cache"], NotWhileRunning=["steam","steamwebhelper"] });
        }
        // Other launchers: listed only when installed. Their web caches and old logs rebuild on their own.
        const string P = "%ProgramData%", X86 = "%ProgramFiles(x86)%";
        Launcher("battlenet", "Battle.net cache and logs", L + @"\Battle.net", ["Battle.net"],
            [L + @"\Battle.net\BrowserCaches", L + @"\Battle.net\Cache", L + @"\Battle.net\Logs", P + @"\Battle.net\Agent\Logs"]);
        Launcher("epic", "Epic Games cache and logs", L + @"\EpicGamesLauncher", ["EpicGamesLauncher", "EpicWebHelper"],
            [L + @"\EpicGamesLauncher\Saved\webcache*", L + @"\EpicGamesLauncher\Saved\Logs"]);
        Launcher("ea", "EA app cache and logs", L + @"\Electronic Arts\EA Desktop", ["EADesktop", "EABackgroundService"],
            [L + @"\Electronic Arts\EA Desktop\CEF\BrowserCache", L + @"\Electronic Arts\EA Desktop\Logs"]);
        Launcher("gog", "GOG Galaxy cache and logs", P + @"\GOG.com\Galaxy", ["GalaxyClient", "GalaxyClient Helper"],
            [P + @"\GOG.com\Galaxy\webcache", P + @"\GOG.com\Galaxy\logs"]);
        Launcher("ubisoft", "Ubisoft Connect cache and logs", X86 + @"\Ubisoft\Ubisoft Game Launcher", ["upc", "UplayWebCore"],
            [X86 + @"\Ubisoft\Ubisoft Game Launcher\cache\http", X86 + @"\Ubisoft\Ubisoft Game Launcher\logs"]);
        Launcher("riot", "Riot Client logs", L + @"\Riot Games\Riot Client", ["RiotClientServices", "RiotClientUx"],
            [L + @"\Riot Games\Riot Client\Logs"]);
        return r;

        void Launcher(string id, string name, string home, List<string> exes, List<string> paths)
        {
            if (!Directory.Exists(Environment.ExpandEnvironmentVariables(home))) return;
            r.Add(new() { Id = id, Name = name, Group = "Game launchers", Paths = paths, NotWhileRunning = exes, MinAgeHours = 24, Note = "Older than 1 day. Games and sign-ins are untouched" });
        }

        void Browser(string exe, string name, string data) => r.Add(new()
        {
            Id = exe, Name = name, Group = "Browsers", Ticked = true, NotWhileRunning = [exe],
            Paths = [data + @"\*\Cache", data + @"\*\Code Cache", data + @"\*\GPUCache"],
            Note = "Cookies, logins and history are untouched"
        });
    }

    public static string? SteamPath()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        var p = k?.GetValue("SteamPath") as string;
        return string.IsNullOrWhiteSpace(p) ? null : Path.GetFullPath(p);
    }
}
