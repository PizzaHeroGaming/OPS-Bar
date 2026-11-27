# OPS Bar — roadmap

Goal: turn the personal OPS console into a polished, installable Windows 11 taskbar/launcher
with a clean uninstall that restores the user's original taskbar.

## Phase 1 — standalone build  ✅ 2026-11-25
- SDK-style project, .NET Framework 4.8 (preinstalled on Windows 10/11), WinExe `OPSBar.exe`.
- Proper `Main()` entry point; data in `%LOCALAPPDATA%\OPSBar` (separate from the personal build).
- Builds on the PC via `tools/build-on-pc.sh`.

## Phase 2 — de-personalise + settings  ✅ (pin editor UI deferred)
- ✅ 2a (2026-11-25): settings.json (Settings.cs) with safe defaults; themes mono/amber/cyan + accent; hotkey from settings;
  Win-key takeover opt-in; home page / quick links from settings (no HOME tab when unset); status feed optional —
  without it the panels show this PC's own CPU/MEM/disk/uptime (LocalStats.cs); server-only panels (services, Minecraft,
  routine, backup) only draw when the feed provides them; companion helper file optional; Wave Link auto-start opt-in;
  greeting uses the Windows user name; bar width scales to the screen; starter pins.json on first run;
  all hard-coded personal addresses/names removed.
- ✅ 2b (2026-11-26): settings window (bar right-click → Settings…): theme/accent picker, hotkey capture, Win-key toggle,
  home page, quick-links table, edit pins, status feed, greeting name, Wave Link options; Save & restart (single-instance
  mutex + relaunch). Responsive hub on small screens (side decks, mixer height, compact pin tiles). Tested in the Win11 VM.
- Phase 2 remaining: launcher pin editor UI (pins.json still opened in Notepad).
- `settings.json` (+ settings window): theme/accent, hotkey, Win-key takeover on/off, panels on each side,
  Start pins/folders, embedded web page URL (was Homarr), mixer mode.
- Personal data sources become optional widgets, off by default: homeserver status feed, Minecraft,
  routine, backups. Built-in widgets: CPU/RAM/GPU/disk, clock/calendar, now playing, notes, files.
- Remove hard-coded IPs/paths/names from the code.

## Phase 3 — audio for everyone  ✅ core done 2026-11-26
- Windows Core Audio mixer: per-app volume/mute, default output/input switch, peak meters.
- Elgato Wave Link mixer stays as an optional mode when Wave Link is detected.
- ✅ WindowsAudio.cs (Core Audio COM: endpoint volume/mute/peaks, sessions grouped per app, outputs + IPolicyConfig default switch)
  + WindowsMixer.cs (master + per-app faders with icons, stereo meters, mute, output list). MixerBase picks Windows vs
  Wave Link (setting + Wave Link installed). 'No audio output device' message. VM-tested with a virtual HDA sound card.
- ✅ MIC strip (default mic level/mute/meter) + INPUT list (click = default mic); default device sorted first. VM has 3 outputs + 2 inputs.
- ✅ Greeting/hub layering fixed (opening the hub dismisses the greeting; a greeting closes an open hub).
- ✅ Pin editor in the launcher: right-click a tile = open / move left-right / rename / move to folder (new folder, out of folder) / unpin; right-click a search result = pin. Saved to pins.json (places kept). VM-tested move + rename.

## Phase 4 — installer / uninstaller  ✅ 2026-11-26
- Installer.cs: OPSBar.exe run from anywhere but its install folder shows SETUP (Install / Just run it / Cancel).
  Per-user, no admin: files -> %LOCALAPPDATA%\Programs\OPSBar, Start-menu shortcut, HKCU Run (optional), Apps & Features entry
  (UninstallString "--uninstall", QuietUninstallString "--uninstall --quiet").
- Taskbar modes: Overlay (changes nothing) / Full (hides Search, Task View, Chat, Copilot; Widgets where Windows allows —
  TaskbarDa is ACL-locked on current builds, logged and skipped). The original values are snapshotted ONCE to
  %LOCALAPPDATA%\OPSBar\taskbar-backup.json before any change; Overlay or uninstall restores them (missing values deleted).
  Changed live via WM_SETTINGCHANGE "TraySettings" (no Explorer restart needed). Mode also switchable in Settings.
- Uninstall: stops the running copy (quit.flag), restores taskbar, removes Run/shortcut/ARP entry, deletes program files
  after exit; optionally keeps settings/pins/notes. A "portable" file next to the exe skips setup (dev builds, VM deploys).
- VM-tested: install (Full) -> search box hidden, all entries present, runs from install dir; quiet uninstall -> search
  restored, everything removed, docked windows released.

## Phase 5 — polish / release  ✅ 0.2.0 (2026-11-26) — signing still to decide
- ✅ Icon: tools/icon/make-icon.ps1 (runs on Windows, System.Drawing) -> src/OpsBar/opsbar.ico (256..16 px, PNG-in-ICO);
  exe, setup, welcome and settings windows use it. Version 0.2.0.
- ✅ First-run welcome (Release.cs FirstRunForm): name, theme with live swatches, Win-key choice, greeting on/off. Shown once
  (Settings.FirstRunDone) before the bar appears.
- ✅ Crash reports: %LOCALAPPDATA%\OPSBar\crashes\crash-<time>.txt (version, Windows, screens, uptime, stack; last 10 kept;
  non-fatal UI errors max 1 report/minute). Next start says so in the activity log; Settings → "Open crash reports".
  (It caught a real startup bug in testing: SetUnhandledExceptionMode must run before any window — now first in Main.)
- ✅ Update check (Updater): GitHub latest release of Settings.UpdateRepo ("owner/repo"), 30 s after start then every 12 h;
  newer version -> activity-log line + "Update x available — download…" in the OPS button menu (opens the release page;
  never installs by itself). Off until a repo is set. VM-tested against a public repo.
- ✅ tools/package.sh -> dist/OPSBar-<version>.zip (unzip, run OPSBar.exe -> setup). VM-tested as a brand-new user:
  unzip → setup → install → first-run welcome → themed bar, v0.2.0 running from the install folder.
- ✅ Fixes from the user's own install test (2026-11-26):
  - Full mode now really replaces the taskbar (Taskbar.cs): Windows' taskbar auto-hide + hidden, OPS bar full width as a
    registered app bar (maximised windows stop above it) with its own clock and a ▲ TRAY button (Win+B peek of Windows'
    taskbar, tucked away again ~1 s after focus leaves). Undone on exit/crash/Overlay/uninstall (taskbar-state.txt).
  - HOME tab was blank: WebView2Loader.dll path pointed at the data folder, and the build shipped only the x86 loader while
    OPS runs 64-bit. Loader path = exe folder; PlatformTarget x64 (ships the x64 loader).
- ✅ Own system tray in Full mode (Tray.cs, ManagedShell 0.0.374 — Apache-2.0, THIRD-PARTY-NOTICES.txt ships in the zip):
  tray icons drawn in the OPS bar with left/right/double-click + hover forwarded to the owning app (menus and flyouts work:
  OneDrive menu, volume -> Quick Settings), overflow "^" menu when they don't fit, a Quick Settings button (Win+A) and the
  clock opens notifications/calendar (Win+N; right-click clock = peek Windows' taskbar as a fallback). On exit the icons
  go back to Explorer. TaskbarCtl targets Explorer's Shell_TrayWnd only (ManagedShell creates one in our process).
  Known: Windows Security's right-click menu didn't show in the VM test (left-click/others fine).
- ✅ Hub size (Settings → Hub size, HubScale 50/75/100/125/150 %): pane AND contents scale together. Zm.Z drives a
  graphics transform in every hub part (Layer.Zoom for header/decks/mixer, ZControl base for Tabs/Launcher/Files/Dock,
  Notes paint) with mouse positions divided back; WebView ZoomFactor; text boxes get scaled fonts. 100 % = fitted to the
  screen; above 100 % contents only grow while the ~1280x780-logical layout fits (small screens cap at 100 %).
  VM-tested 50/75/100/150. Also fixed: Full mode's app-bar reservation was swallowed once OPS's tray window existed —
  now reserved before the tray starts and only re-sent when the screen changes (work area verified 1280x756).
- ✅ Side panels optional (Settings → Hub: ShowLeftDeck / ShowRightDeck): a hidden deck stays parked, its gap disappears and
  the viewport + mixer take the width; notes (in the right deck) hide with it. VM-tested left-off and both-off.
- To decide: code signing. Unsigned = SmartScreen "Windows protected your PC → More info → Run anyway" on first run.
  Options: (a) ship unsigned for friends (free); (b) Azure Trusted Signing (~$10/month, needs identity verification;
  cheapest real option); (c) OV/EV certificate from a CA (~$200–400+/year). Reputation also builds with downloads.
- Release steps: bump <Version> in OpsBar.csproj → tools/package.sh → create a GitHub release tagged v<version> with the zip
  → set Settings "GitHub repo" (or the default in Settings.cs) so installed copies see it.
