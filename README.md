# ClaudeTracker for Windows

A system tray app that shows your [Claude](https://claude.ai) usage limits in real time.
It is the Windows port of [ClaudeTracker for macOS](https://github.com/diegovilloutafredes/ClaudeTracker).

![Windows](https://img.shields.io/badge/Windows-11-blue)
![.NET](https://img.shields.io/badge/.NET-10-purple)
![License](https://img.shields.io/badge/license-MIT-green)

## What it does

The same things the macOS app does, shown the Windows way:

- 5-Hour and 7-Day usage with reset countdowns, plus per-model weekly limits and how much
  of the weekly limit each may use
- A percentage drawn into the tray icon, coloured from green to red: the 5-Hour window's,
  the 7-Day window's, or whichever is highest
- Pace: how fast a window is filling and whether it will last until its reset; on the
  weekly windows, from the week's average so far
- Alerts, as a toast and a sound: a window has reset, or is on course to fill before it does
- Charts of up to 30 days: utilization, pace and forecast for each window
- Several accounts, each with its own sign-in and history
- The day your plan renews or ends
- English and Spanish

No API key: you sign in to claude.ai once in a window the app opens, and it reads your
usage with that session.

## Install

One line in PowerShell installs it for your user, with no administrator prompt:

```powershell
irm https://raw.githubusercontent.com/diegovilloutafredes/ClaudeTracker-Windows/main/scripts/install.ps1 | iex
```

Or download `ClaudeTracker-Setup.exe` from the
[latest release](https://github.com/diegovilloutafredes/ClaudeTracker-Windows/releases/latest)
and run it. The setup is not code-signed, so Windows shows "Windows protected your PC" for a
copy saved by a browser: choose **More info**, then **Run anyway**. The one line above is
not stopped.

It needs 64-bit Windows 11 and nothing else: .NET is inside the setup. The setup also accepts
64-bit Windows 10 from version 1809 on, where the app has not been tried.

Windows 11 puts a new tray icon in the overflow menu (the `^` beside the clock); drag it
out to keep the percentage in view. Opening the app again shows the popover either way.

The app starts when you sign in to Windows and keeps itself up to date; both can be
switched off in its Settings. Uninstalling it from Windows' Settings keeps your accounts
and history, and tells you where they are.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/diegovilloutafredes/ClaudeTracker-Windows.git
cd ClaudeTracker-Windows
dotnet test
dotnet run --project src/ClaudeTracker.App    # the popover opens beside the tray
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1   # the setup, in artifacts\ (needs Inno Setup 6)
```

## How it relates to the macOS app

The two apps are separate native codebases that implement one product. A small private
workspace keeps them in step: shared specs, a feature parity matrix, shared test vectors,
and checks that the constants in both codebases agree.

## Disclaimer

This app uses **unofficial, undocumented** internal claude.ai endpoints. It is not
affiliated with, endorsed by, or supported by Anthropic. The API may change at any time
without notice. Use at your own risk.

## License

MIT — see [LICENSE](LICENSE).
