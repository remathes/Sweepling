# Sweepling

![Sweepling icon](tools/icon-preview.png)

A Windows cleaner, gaming tuner and bloatware remover, with a tray watcher that warns when a folder suddenly grows.

Free to use, share and learn from (MIT license). Made with [Claude](https://claude.ai), Anthropic's AI assistant, using Claude Code.

## Download

Get `Sweepling.zip` from the [latest release](../../releases/latest), unzip it and run `Sweepling.exe`.
It is one file with .NET built in: it runs on any 64-bit Windows 10/11 PC, nothing to install.
Windows asks for administrator once when it opens, because tweaks and app removal change system settings.

The exe is not code-signed, so Windows SmartScreen may say "Windows protected your PC": click **More info**, then **Run anyway**.
If you'd rather not trust a download, build it yourself from this source (see the end of this page).

## Screenshots

![Clean up](docs/clean-up.png)

![Optimize for gaming](docs/gaming.png)

![Remove bloatware](docs/bloatware.png)

## Pages (menu in the banner)

**Clean up**
- **Scan** deletes nothing. Right-click a row to see its files.
- Covers Windows temp, error reports, crash dumps, old Windows Update downloads, Delivery Optimization files (cleared with Windows' own command), the Recycle Bin, shader caches, Steam, and the caches of Chrome, Edge, Firefox, Brave, Opera and Opera GX. Cookies, logins and history are never touched.
- **Clean ticked** asks first. If a browser or Steam is open it names them ("Chrome and Brave are open and will be closed...") and asks:
  Yes closes them and cleans, No cleans everything else, Cancel stops. Files in use, or changed since the scan, are skipped.
- **Add folder** makes your own rule: file types, age, how many to keep, Recycle Bin or not.

**Optimize for gaming**
- Each tweak shows whether it is On now. Tick, then **Apply ticked**. **Undo ticked** puts back exactly what was there before
  (saved in `tweaks-undo.json`), or the Windows default if Sweepling didn't make the change.
- The first time you apply tweaks, Sweepling makes a Windows restore point first. If System Restore is off it asks before turning it on.
- Never touches Defender, Memory Integrity or Windows Update.

**Remove bloatware**
- Checks what is installed: Skype, Teams, the Teams Outlook add-in, OneDrive, LinkedIn, Bing apps, Bing web results in Start search,
  and other preinstalled and promoted apps. Only installed ones can be ticked.
- Xbox, Microsoft Store, Game Bar, Photos, Calculator and Media Player are deliberately not listed.
- "Also for other and new user accounts" removes the app for everyone and stops Windows reinstalling it for new accounts.

## Tray
- The **X** closes it completely. Minimize it to keep the growth watcher running.
- **Start with Windows** is on the tray menu and is off until you turn it on. It uses a scheduled task, since the Run key can't start an administrator app.
- Alerts: a rule growing by 1 GB in an hour, or a drive by 15 GB. Each repeats at most every 6 hours.
  Change `AlertGB`, `DriveAlertGB` and `WatchMinutes` in `%LOCALAPPDATA%\Sweepling\settings.json` while the app is closed.
- `log.txt` there records every clean-up, tweak, removal and alert.

Safety rules: no registry cleaning, never follows folder links, refuses whole drives, Windows and user folders.

## Building from source

Needs the .NET 10 SDK on Windows.

Icon: `tools\make-icon.ps1` draws the wizard and writes `src\Sweepling\Sweepling.ico` (edit colours there and re-run).
Build the single exe: `dotnet publish src\Sweepling -c Release -o dist\single`
Test: `dotnet run --project src\Sweepling.Tests -- <scratch folder> [screenshot.png]`
Scan-only report: `Sweepling.exe --report <file>`
