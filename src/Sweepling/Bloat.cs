using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
namespace Sweepling;

/// <summary>An app to remove: Store packages (name wildcards), and/or desktop programs (DisplayName regex), or a setting.</summary>
public sealed class BloatItem
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Group { get; init; } = "";
    public string Note { get; init; } = "";
    public List<string> Appx { get; init; } = [];
    public string? Program { get; init; }
    public Tweak? Setting { get; init; }
    /// <summary>Where to get it back: a web page or Store search. Empty means there is nowhere (retired).</summary>
    public string? GetAgain { get; init; }
    public bool Ticked { get; init; }
}

public sealed record Installed(List<string> Packages, List<Uninstall> Programs);
public sealed record Uninstall(string Name, string Command);

public static class Bloat
{
    const string TeamsUrl = "https://www.microsoft.com/microsoft-teams/download-app";
    const string Asked = "Most often removed", Other = "Other preinstalled apps", Promo = "Promoted third-party apps";

    public static List<BloatItem> All() =>
    [
        new() { Id="skype", Group=Asked, Ticked=true, Name="Skype", Appx=["Microsoft.SkypeApp"], Program=@"^Skype( version [\d.]+)?$", GetAgain="" },
        new() { Id="teams", Group=Asked, Ticked=true, Name="Microsoft Teams (personal and work)", Appx=["MicrosoftTeams", "MSTeams", "Microsoft.Teams*"],
            Program=@"^(Microsoft Teams( classic)?|Teams Machine-Wide Installer)$", GetAgain=TeamsUrl },
        new() { Id="teamsaddin", Group=Asked, Ticked=true, Name="Teams Meeting add-in for Outlook", Program=@"^Microsoft Teams Meeting Add-in", GetAgain=TeamsUrl },
        new() { Id="onedrive", Group=Asked, Ticked=true, Name="OneDrive", Program=@"^Microsoft OneDrive$", GetAgain="https://www.microsoft.com/microsoft-365/onedrive/download",
            Note="Files that are only in the cloud stop showing in File Explorer. They stay safe online at onedrive.com." },
        new() { Id="linkedin", Group=Asked, Ticked=true, Name="LinkedIn", Appx=["7EE7776C.LinkedInforWindows"] },
        new() { Id="bingapps", Group=Asked, Ticked=true, Name="Bing apps (News, Weather, Search and others)",
            Appx=["Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.BingSearch", "Microsoft.BingFinance", "Microsoft.BingSports",
                  "Microsoft.BingTravel", "Microsoft.BingFoodAndDrink", "Microsoft.BingHealthAndFitness", "Microsoft.BingTranslator"], GetAgain=Links.StoreSearch("MSN Weather") },
        new() { Id="bingsearch", Group=Asked, Ticked=true, Name="Bing web results in Start search", Setting=Tweaks.BingSearch(),
            Note="A setting, not an app: Start search shows only what's on your PC." },

        new() { Id="copilot", Group=Other, Name="Copilot app", Appx=["Microsoft.Copilot", "Microsoft.Windows.Ai.Copilot.Provider"] },
        new() { Id="officehub", Group=Other, Name="Microsoft 365 (Office) hub", Appx=["Microsoft.MicrosoftOfficeHub"], GetAgain=Links.StoreSearch("Microsoft 365"), Note="Only the ad app; installed Office stays." },
        new() { Id="clipchamp", Group=Other, Name="Clipchamp video editor", Appx=["Clipchamp.Clipchamp"] },
        new() { Id="solitaire", Group=Other, Name="Solitaire Collection", Appx=["Microsoft.MicrosoftSolitaireCollection"] },
        new() { Id="tips", Group=Other, Name="Get Help and Tips", Appx=["Microsoft.GetHelp", "Microsoft.Getstarted"], GetAgain=Links.StoreSearch("Get Help") },
        new() { Id="feedback", Group=Other, Name="Feedback Hub", Appx=["Microsoft.WindowsFeedbackHub"] },
        new() { Id="mail", Group=Other, Name="Mail, Calendar and new Outlook", Appx=["microsoft.windowscommunicationsapps", "Microsoft.OutlookForWindows"], GetAgain=Links.StoreSearch("Outlook for Windows"),
            Note="Leave this if you read email in these apps." },
        new() { Id="maps", Group=Other, Name="Maps", Appx=["Microsoft.WindowsMaps"] },
        new() { Id="people", Group=Other, Name="People", Appx=["Microsoft.People"] },
        new() { Id="todo", Group=Other, Name="Microsoft To Do", Appx=["Microsoft.Todos"] },
        new() { Id="powerauto", Group=Other, Name="Power Automate", Appx=["Microsoft.PowerAutomateDesktop"] },
        new() { Id="family", Group=Other, Name="Microsoft Family", Appx=["MicrosoftCorporationII.MicrosoftFamily"] },
        new() { Id="movies", Group=Other, Name="Movies & TV", Appx=["Microsoft.ZuneVideo"] },
        new() { Id="devhome", Group=Other, Name="Dev Home", Appx=["Microsoft.Windows.DevHome"] },
        new() { Id="cortana", Group=Other, Name="Cortana", Appx=["Microsoft.549981C3F5F10"] },

        new() { Id="promo", Group=Promo, Name="Promoted apps (Spotify, TikTok, Disney+ and others)",
            Appx=["SpotifyAB.SpotifyMusic", "Disney.37853FA22FAF4", "BytedancePte.Ltd.TikTok", "Facebook.Instagram*", "Facebook.Facebook*",
                  "AmazonVideo.PrimeVideo", "king.com.*"], GetAgain="", Note="Spotify, Disney+, TikTok, Instagram, Facebook, Prime Video, Candy Crush, and their Start menu placeholders." },
    ];

    /// <summary>Where to get an app back, or null when there is nowhere.</summary>
    public static string? GetAgainUrl(BloatItem b) => b.GetAgain is { } g ? (g.Length > 0 ? g : null) : b.Appx.Count > 0 ? Links.StoreSearch(b.Name) : null;

    // ---- what's installed ----

    public static Installed Find()
    {
        var (code, json) = Cmd.PowerShell("ConvertTo-Json -Compress -InputObject @(Get-AppxPackage | ForEach-Object Name)", 120000);
        var pk = new List<string>();
        if (code == 0)
        {
            var start = json.IndexOf('[');
            if (start >= 0) pk = JsonSerializer.Deserialize<List<string>>(json[start..].Trim()) ?? [];
        }
        return new(pk, Programs());
    }

    public static List<Uninstall> Programs()
    {
        var list = new List<Uninstall>();
        void From(RegistryHive h, RegistryView v)
        {
            using var b = RegistryKey.OpenBaseKey(h, v);
            using var root = b.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
            if (root == null) return;
            foreach (var n in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(n);
                if (k?.GetValue("DisplayName") is not string name || (k.GetValue("SystemComponent") is int sc && sc == 1)) continue;
                var cmd = k.GetValue("QuietUninstallString") as string ?? k.GetValue("UninstallString") as string;
                if (!string.IsNullOrWhiteSpace(cmd)) list.Add(new(name.Trim(), Quiet(cmd.Trim())));
            }
        }
        From(RegistryHive.LocalMachine, RegistryView.Registry64);
        From(RegistryHive.LocalMachine, RegistryView.Registry32);
        From(RegistryHive.CurrentUser, RegistryView.Registry64);
        return [.. list.DistinctBy(u => u.Name + "|" + u.Command)];
    }

    /// <summary>Turns an MSI "install/repair" entry into a silent uninstall.</summary>
    static string Quiet(string cmd)
    {
        var m = Regex.Match(cmd, @"^\s*""?(?:[^""]*\\)?msiexec(?:\.exe)?""?\s+/[IX]\s*(\{[0-9A-Fa-f-]{36}\})", RegexOptions.IgnoreCase);
        return m.Success ? $"MsiExec.exe /X{m.Groups[1].Value} /qn /norestart" : cmd;
    }

    public static Regex Wild(string pattern) => new("^" + Regex.Escape(pattern).Replace(@"\*", ".*") + "$", RegexOptions.IgnoreCase);

    public static List<string> PackagesFor(BloatItem b, Installed i) =>
        [.. i.Packages.Where(p => b.Appx.Any(a => Wild(a).IsMatch(p))).Distinct(StringComparer.OrdinalIgnoreCase)];

    public static List<Uninstall> ProgramsFor(BloatItem b, Installed i) =>
        b.Program == null ? [] : [.. i.Programs.Where(p => Regex.IsMatch(p.Name, b.Program, RegexOptions.IgnoreCase))];

    public static bool IsPresent(BloatItem b, Installed i, TweakUndo u) =>
        b.Setting != null ? !Tweaks.IsOn(b.Setting, u) : PackagesFor(b, i).Count > 0 || ProgramsFor(b, i).Count > 0;

    // ---- removal ----

    public static List<string> Remove(BloatItem b, Installed i, bool everyone, TweakUndo u)
    {
        var log = new List<string>();
        if (b.Setting != null) { Tweaks.Apply(b.Setting, u); log.Add($"OK    {b.Name}: turned off"); return log; }

        foreach (var name in PackagesFor(b, i))
        {
            var q = Cmd.Quote(name);
            var script = $"$ErrorActionPreference='Stop'; Get-AppxPackage -Name {q} {(everyone ? "-AllUsers " : "")}| Remove-AppxPackage {(everyone ? "-AllUsers " : "")}";
            if (everyone) script += $"; Get-AppxProvisionedPackage -Online | Where-Object DisplayName -eq {q} | Remove-AppxProvisionedPackage -Online | Out-Null";
            var (code, o) = Cmd.PowerShell(script);
            log.Add(code == 0 ? $"OK    {b.Name}: removed {name}" : $"FAIL  {b.Name}: {name}: {Short(o)}");
        }
        foreach (var p in ProgramsFor(b, i))
        {
            if (b.Id == "onedrive") Cmd.Run("taskkill.exe", "/f /im OneDrive.exe", 15000);
            var (code, o) = Cmd.Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{p.Command}\"");
            // 3010 = done, restart needed; 1605 = already gone
            log.Add(code is 0 or 3010 or 1605 ? $"OK    {b.Name}: uninstalled {p.Name}{(code == 3010 ? " (restart to finish)" : "")}"
                                             : $"FAIL  {b.Name}: {p.Name} (exit {code}) {Short(o)}");
        }
        if (log.Count == 0) log.Add($"SKIP  {b.Name}: not installed");
        return log;
    }

    static string Short(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 300 ? s[..300] + "..." : s;
    }
}
