# OPS Bar

A sci-fi command deck for Windows 11: a terminal-style taskbar, a slide-up hub with an app launcher, file browser,
web view, audio mixer and Discord voice panel. Made by Pizza Hero Gaming.

> **Status: early release (v0.5.3).** Tested on Windows 11. Expect rough edges — please report issues.

## Features
- **OPS taskbar** — open apps, system tray, clock; either *Overlay* (sits over the Windows taskbar) or *Full* (replaces it, with its own tray). Optional bar on every monitor.
- **Hub** (Windows key or Ctrl+Alt+O) — app launcher with search and editable pins/folders, file browser, home web page, quick links, window dock.
- **Audio mixer** — per-device volume, output/input switching, mic mute (Windows audio; Elgato Wave Link optional).
- **Discord voice panel** — favourite voice channels, who's in them and who's talking, join/leave, mute/deafen.
- **Widgets** — pop any hub panel out as a small always-on-top window (right-click the panel → *Pop out*): opacity, click-through, lock, hide over full-screen apps.
- **Notes**, activity log, system status, boot greeting, themes (mono / amber / cyan), hub size 50–150 %.
- Clean uninstall: your original Windows taskbar settings are restored.

## Install
1. Download `OPSBar-<version>.zip` from [Releases](https://github.com/PizzaHeroGaming/OPS-Bar/releases).
2. Unzip anywhere and run `OPSBar.exe` → choose Overlay or Full → **Install** (per user, no admin needed).
3. Windows SmartScreen may warn because the app isn't code-signed yet: **More info → Run anyway**.

Uninstall from **Windows Settings → Apps → OPS Bar**, or OPS button right-click → Settings → Uninstall.
Requires Windows 11 (Windows 10 untested) — .NET Framework 4.8 and the WebView2 runtime are built in.

## Discord voice panel
Hub → right panel → **05 // DISCORD** → **Connect with Discord** → Authorize in Discord.
Discord only allows the voice controls for accounts on the app's tester list until Discord approves the app; if
Discord refuses, ask for your Discord username to be added — or use *Advanced: use my own Discord app* in the setup window
(free, about 2 minutes). OPS talks only to the Discord app on your PC; your login is stored encrypted for your Windows account.

## Settings & data
Right-click the OPS button → **Settings**. Data lives in `%LOCALAPPDATA%\OPSBar` (settings.json, pins.json, notes, crash reports).

## Building
C# / WinForms on .NET Framework 4.8 (`src/OpsBar`, SDK-style project). On Windows with the .NET SDK:
`dotnet build src/OpsBar -c Release`. The `tools/` scripts build remotely on a Windows PC over SSH
(configure `tools/dev.env.example`) and package `dist/OPSBar-<version>.zip`.

## License
MIT — see [LICENSE](LICENSE). Third-party components: see `src/OpsBar/THIRD-PARTY-NOTICES.txt`.
