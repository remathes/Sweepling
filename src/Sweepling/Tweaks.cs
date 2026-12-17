using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
namespace Sweepling;

/// <summary>One registry value a tweak sets. Value/Default are int (DWORD) or string; Default null means "value absent".
/// Part: the value is a "Name=x;Name2=y;" list and only the entry named in Value is changed.</summary>
public sealed record RegSet(RegistryHive Hive, string Key, string Name, object Value, object? Default, bool Part = false)
{
    public string Id => $"{Hive}\\{Key}\\{Name}" + (Part ? "\\" + Tweaks.PartName((string)Value) : "");
    public bool Admin => Hive == RegistryHive.LocalMachine;
}

public sealed class Tweak
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Group { get; init; } = "";
    public string Note { get; init; } = "";
    public List<RegSet> Regs { get; init; } = [];
    public bool Power { get; init; }
    public bool Ticked { get; init; }
    public string After { get; init; } = "";
    public bool Admin => Power || Regs.Any(r => r.Admin);
}

/// <summary>What a value was before Sweepling changed it, so Undo puts it back exactly.</summary>
public sealed class TweakUndo
{
    public Dictionary<string, Dictionary<string, string?>> Old { get; set; } = [];
    public string? OldScheme { get; set; }
    public string? AppliedScheme { get; set; }
    /// <summary>When Sweepling made a restore point before its first tweak, so it isn't repeated every time.</summary>
    public DateTime? RestorePoint { get; set; }
}

public enum RestoreResult { Made, Recent, Off, Failed }

public static class Restore
{
    /// <summary>Makes a System Restore point. With turnOn, first switches System Restore on for the Windows drive.</summary>
    public static (RestoreResult Result, string Detail) Make(bool turnOn)
    {
        var script = """
            $key = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore'
            if (TURNON) { Enable-ComputerRestore -Drive "$env:SystemDrive\" -ErrorAction Stop }
            elseif ((Get-ItemProperty $key -ErrorAction SilentlyContinue).RPSessionInterval -ne 1) { 'OFF'; return }
            try {
                Checkpoint-Computer -Description 'Before Sweepling tweaks' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop -WarningVariable w 3>$null
                if ($w) { 'RECENT' } else { 'MADE' }
            } catch { 'FAIL ' + $_.Exception.Message }
            """.Replace("TURNON", turnOn ? "$true" : "$false");
        var (code, outp) = Cmd.PowerShell(script, 300000);
        var o = outp.Trim();
        return o.StartsWith("MADE") ? (RestoreResult.Made, "")
             : o.StartsWith("RECENT") ? (RestoreResult.Recent, "")
             : o.StartsWith("OFF") ? (RestoreResult.Off, "")
             : (RestoreResult.Failed, o.StartsWith("FAIL ") ? o[5..] : code != 0 ? o : "unknown error");
    }
}

public static class Tweaks
{
    const RegistryHive CU = RegistryHive.CurrentUser, LM = RegistryHive.LocalMachine;
    const string HighPerf = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    const string Dx = @"Software\Microsoft\DirectX\UserGpuPreferences", MM = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

    public static List<Tweak> Gaming() =>
    [
        new() { Id="gamemode", Group="Games", Ticked=true, Name="Game Mode on",
            Note="Windows gives the running game priority and holds off update restarts.",
            Regs=[new(CU, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, null)] },
        new() { Id="gamedvr", Group="Games", Ticked=true, Name="Turn off Game Bar background recording",
            Note="Stops Windows constantly recording the last few minutes of play.",
            Regs=[new(CU, @"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                  new(CU, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, null),
                  new(CU, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled", 0, null)] },
        new() { Id="windowed", Group="Games", Ticked=true, Name="Optimizations for windowed games",
            Note="Lower latency in borderless and windowed games.",
            Regs=[new(CU, Dx, "DirectXUserGlobalSettings", "SwapEffectUpgradeEnable=1", null, Part: true)] },
        new() { Id="vrr", Group="Games", Name="Variable refresh rate for more games",
            Note="Only helps with a G-SYNC or FreeSync display.",
            Regs=[new(CU, Dx, "DirectXUserGlobalSettings", "VRROptimizeEnable=1", null, Part: true)] },
        new() { Id="hags", Group="Games", Ticked=true, Name="Hardware-accelerated GPU scheduling", After="restart",
            Note="Lets the graphics card manage its own memory. Needs a recent GPU and driver.",
            Regs=[new(LM, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, null)] },
        new() { Id="mouse", Group="Games", Ticked=true, Name="Turn off mouse acceleration", After="sign out",
            Note="Turns off \"Enhance pointer precision\" so aim is consistent.",
            Regs=[new(CU, @"Control Panel\Mouse", "MouseSpeed", "0", "1"),
                  new(CU, @"Control Panel\Mouse", "MouseThreshold1", "0", "6"),
                  new(CU, @"Control Panel\Mouse", "MouseThreshold2", "0", "10")] },
        new() { Id="power", Group="Performance", Power=true, Name="High performance power plan",
            Note="Keeps the CPU at full speed. Uses more electricity." },
        new() { Id="network", Group="Performance", Name="Don't throttle network while media plays", After="restart",
            Note="Small effect; helps when music or video plays during a game.",
            Regs=[new(LM, MM, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF), 10), new(LM, MM, "SystemResponsiveness", 10, 20)] },
        new() { Id="faststartup", Group="Performance", Name="Turn off Fast Startup",
            Note="Shutdowns become full shutdowns, which avoids some driver and audio glitches. Boot is a little slower.",
            Regs=[new(LM, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, 1)] },
        new() { Id="widgets", Group="Less in the background", Ticked=true, Name="Turn off Widgets (news and weather)",
            Note="Removes the news and weather panel and stops it loading in the background.",
            Regs=[new(LM, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0, null)] },
        new() { Id="copilot", Group="Less in the background", Ticked=true, Name="Turn off Copilot",
            Note="Hides the Copilot button and stops Windows' built-in AI assistant from opening.",
            Regs=[new(CU, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, null),
                  new(CU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowCopilotButton", 0, null)] },
        new() { Id="tips", Group="Less in the background", Ticked=true, Name="Turn off tips, ads and auto-installed apps",
            Note="Stops Windows suggesting and silently installing promoted apps.",
            Regs=[new(CU, Cdm, "SubscribedContent-338389Enabled", 0, null), new(CU, Cdm, "SystemPaneSuggestionsEnabled", 0, null),
                  new(CU, Cdm, "SoftLandingEnabled", 0, null), new(CU, Cdm, "SilentInstalledAppsEnabled", 0, null)] },
        new() { Id="bgapps", Group="Less in the background", Name="Stop Store apps running in the background",
            Note="Apps like Phone Link may stop sending notifications.",
            Regs=[new(LM, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground", 2, null)] },

        new() { Id="adid", Group="Privacy", Ticked=true, Name="Turn off advertising ID",
            Note="Apps can't use a Windows-wide ID to show you personalized ads.",
            Regs=[new(CU, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1)] },
        new() { Id="tailored", Group="Privacy", Ticked=true, Name="Turn off tailored experiences",
            Note="Microsoft stops using your diagnostic data for personalized tips and offers.",
            Regs=[new(CU, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1)] },
        new() { Id="activity", Group="Privacy", Ticked=true, Name="Turn off activity history",
            Note="Windows stops keeping and uploading a history of the apps, files and sites you use.",
            Regs=[new(LM, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0, null),
                  new(LM, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0, null)] },
        new() { Id="inking", Group="Privacy", Ticked=true, Name="Turn off typing and inking data collection", After="sign out",
            Note="Stops Windows learning from what you type and write to build a personal dictionary. Suggestions get a little less personal.",
            Regs=[new(CU, @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, 0),
                  new(CU, @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, 0),
                  new(CU, @"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0, 1),
                  new(CU, @"Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 0, 1)] },
        new() { Id="language", Group="Privacy", Ticked=true, Name="Don't share your language list with websites",
            Note="Websites show their usual language instead of one picked from your Windows languages.",
            Regs=[new(CU, @"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1, null)] },
    ];

    public static Tweak BingSearch() => new()
    {
        Id = "bingsearch", Name = "Bing web results in Start menu search", After = "sign out",
        Regs = [new(CU, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null)]
    };

    // ---- state ----

    public static bool IsOn(Tweak t, TweakUndo u) =>
        t.Power ? ActiveScheme() is { } a && (a == HighPerf || a == u.AppliedScheme) : t.Regs.All(r => Read(r) == Enc(r.Value, r.Part));

    public static void Apply(Tweak t, TweakUndo u)
    {
        if (t.Power)
        {
            var now = ActiveScheme();
            if (now != null && now != u.AppliedScheme && now != HighPerf) u.OldScheme = now;
            var hp = HighPerfScheme(u) ?? throw new InvalidOperationException("Windows has no High performance power plan on this PC.");
            u.AppliedScheme = hp;
            PowerCfg($"/setactive {hp}");
            return;
        }
        if (!u.Old.ContainsKey(t.Id)) u.Old[t.Id] = t.Regs.ToDictionary(r => r.Id, Read);
        foreach (var r in t.Regs) Write(r, Enc(r.Value, r.Part));
    }

    public static void Undo(Tweak t, TweakUndo u)
    {
        if (t.Power)
        {
            var back = u.OldScheme != null && Schemes().Contains(u.OldScheme) ? u.OldScheme : Balanced;
            PowerCfg($"/setactive {back}");
            return;
        }
        u.Old.TryGetValue(t.Id, out var old);
        foreach (var r in t.Regs)
            Write(r, old != null && old.TryGetValue(r.Id, out var v) ? v : Enc(r.Default, r.Part));
        u.Old.Remove(t.Id);
    }

    // ---- registry ----

    public static string PartName(string part) => part.Split('=')[0].Trim();
    static List<string> Parts(string? s) => [.. (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    /// <summary>Encodes a value for comparing and storing: "d:123", "s:text", a raw part, or null for absent.</summary>
    static string? Enc(object? v, bool part) => part ? v as string : v switch
    {
        null => null,
        int i => "d:" + i,
        string s => "s:" + s,
        _ => throw new ArgumentException("Unsupported value " + v)
    };

    static RegistryKey Base(RegistryHive h) => RegistryKey.OpenBaseKey(h, RegistryView.Registry64);

    static string? Read(RegSet r)
    {
        using var b = Base(r.Hive);
        using var k = b.OpenSubKey(r.Key);
        var v = k?.GetValue(r.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (r.Part) { var n = PartName((string)r.Value); return Parts(v as string).FirstOrDefault(p => PartName(p) == n); }
        return v switch { null => null, int i => "d:" + i, string s => "s:" + s, _ => "x:" + v };
    }

    static void Write(RegSet r, string? enc)
    {
        using var b = Base(r.Hive);
        if (r.Part)
        {
            using var pk = b.CreateSubKey(r.Key);
            var n = PartName((string)r.Value);
            var list = Parts(pk.GetValue(r.Name) as string).Where(p => PartName(p) != n).ToList();
            if (enc != null) list.Add(enc);
            if (list.Count == 0) pk.DeleteValue(r.Name, false); else pk.SetValue(r.Name, string.Join(";", list) + ";", RegistryValueKind.String);
            return;
        }
        if (enc == null) { using var dk = b.OpenSubKey(r.Key, true); dk?.DeleteValue(r.Name, false); return; }
        if (enc.StartsWith("x:")) return; // an odd type we didn't write; leave it alone
        using var k = b.CreateSubKey(r.Key);
        if (enc.StartsWith("d:")) k.SetValue(r.Name, int.Parse(enc[2..]), RegistryValueKind.DWord);
        else k.SetValue(r.Name, enc[2..], RegistryValueKind.String);
    }

    // ---- power plans ----

    static readonly Regex Guid = new("[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", RegexOptions.IgnoreCase);

    static string PowerCfg(string args)
    {
        var (code, o) = Cmd.Run("powercfg.exe", args, 30000);
        if (code != 0) throw new InvalidOperationException($"powercfg {args} failed: {o.Trim()}");
        return o;
    }

    public static string? ActiveScheme()
    {
        try { return Guid.Match(PowerCfg("/getactivescheme")).Value.ToLowerInvariant() is { Length: > 0 } g ? g : null; }
        catch (InvalidOperationException) { return null; }
    }

    static List<string> Schemes() => [.. Guid.Matches(PowerCfg("/list")).Select(m => m.Value.ToLowerInvariant())];

    static string? HighPerfScheme(TweakUndo u)
    {
        var all = Schemes();
        if (all.Contains(HighPerf)) return HighPerf;
        if (u.AppliedScheme != null && all.Contains(u.AppliedScheme)) return u.AppliedScheme;
        // Hidden on many PCs: make a copy of the built-in template.
        var m = Guid.Match(PowerCfg($"/duplicatescheme {HighPerf}"));
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }
}

public static class Cmd
{
    public static (int Code, string Out) Run(string exe, string args, int timeoutMs = 600000)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        using var p = Process.Start(psi)!;
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch (InvalidOperationException) { } return (-1, "Timed out. " + o.Result); }
        p.WaitForExit();
        return (p.ExitCode, o.Result + e.Result);
    }

    public static (int Code, string Out) PowerShell(string script, int timeoutMs = 600000)
    {
        var full = "$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; " + script;
        var enc = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        var exe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        return Run(exe, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + enc, timeoutMs);
    }

    public static string Quote(string s) => "'" + s.Replace("'", "''") + "'";
}
