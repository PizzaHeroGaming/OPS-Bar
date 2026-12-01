# Changelog

## v0.5.5 — real right-click menus
- **Apps in the launcher** (search results and pins): right-click now has **Run as administrator** and everything else Windows offers for that app — open file location, uninstall, app settings, create shortcut, properties and so on. Hold Shift for Windows' extended commands. **Ctrl+Shift+Enter** in the search box also runs the selected app as administrator.
- **Apps on the taskbar**: right-click has open new window, run new as administrator, open file location, More Windows options, restore / move / size / minimise / maximise, pin into OPS, pin to the launcher, end task, close window and close all windows.
- **OPS button**: right-click has Windows' own Start list (Installed apps, Device Manager, Disk Management, Terminal (Admin), Run, Shut down or sign out …) along with the OPS entries.
- Submenu arrows are now visible on the dark menus.

## v0.5.4 — extra-monitor bars really reserve their space
- **Full mode: maximised windows on extra monitors now stop at the bar** instead of going underneath it (or the bar disappearing behind the active window). OPS Bar's requests to reserve that strip were answered by its own system tray instead of reaching Windows, so Windows never knew about it. They now go straight to Windows; the main bar uses the same route when the screen layout changes.
- Settings → About & Updates: links to pizzaherogaming.com and the GitHub page, and a thank-you to **TactSupport** for testing.

## v0.5.3 — extra-monitor gap fix, HOME tab web view fix
- Fixed the gap above the bar on extra monitors: maximised windows stopped well above the bar because both Windows' own (hidden) taskbar and OPS reserved a strip there. The bar now sits inside the strip Windows already keeps free and only reserves its own when there isn't one, re-checking as Windows changes it.
- Fixed Microsoft's "couldn't create the data directory" / WebView2 error window: if the web view's folder isn't usable (e.g. it was created by an OPS Bar that ran as administrator, or is still held by an old copy after an update), OPS Bar now checks it first and quietly uses a fallback folder. It also retries a web view that fails to start, and if the WebView2 Runtime is missing, the HOME tab says so with a button to get it (instead of an error).

## v0.5.2 — updates no longer fail with "Access to the path is denied"
- Installing/updating while an old OPS Bar is still running (or slow to close) could fail with *Access to the path … is denied*. Setup and the in-app updater now move a busy file aside and put the new one in place (leftovers are cleaned up on the next start), clear read-only flags, wait longer for the old copy to close, and retry for a few seconds. If it still can't, the message names the file and says what to do.

## v0.5.1 — update from inside OPS Bar, click to minimise, extra-monitor fixes, clock fixes
- **Install updates from inside OPS Bar**: when a new version is out, right-click the OPS button → *Install update* (or Settings → About & Updates → *Check now* / *Install update*). OPS Bar downloads the release from GitHub, checks it against the SHA-256 fingerprint in the release notes, swaps in the new files and restarts itself — no trip to the website. Nothing installs unless you click. (This works for updates *after* 0.5.1; getting to 0.5.1 is one last manual download.)
- **Click to minimise is back** (on by default): clicking the app that's already in front minimises it, like the Windows taskbar. Settings → Keys & Taskbar to turn it off.
- **Extra-monitor bars now always reserve their space** in Full mode, so maximised windows stop above the bar instead of going underneath it (the bar used to decide too early, before Windows' taskbars were hidden).
- **Clock follows Windows' 12/24-hour setting** (it was always 24-hour). Change it in Settings → General → Clock, or right-click the clock.
- **Right-clicking the clock** now opens a small menu: 12-hour / 24-hour / Match Windows, *Date & time settings* (to set the time or time zone) and *Show Windows' tray for a moment*. Before, a right-click brought Windows' own taskbar up straight away, which looked like OPS Bar had closed.
- Each extra monitor's bar can put the OPS button and apps on the **left, centre or right** (Settings → Keys & Taskbar → Monitors, one choice per monitor). The default, **Toward the main monitor**, puts them on the edge closest to your main screen — right side on a monitor to the left of it, left side on one to the right, centred above/below — so they're within easy reach. The clock moves to the other end.

## v0.5.0 — clearer Settings, a bar on every monitor, hide single panels
- **OPS bar on every monitor** (Settings → Keys & Taskbar → Monitors): each extra monitor gets its own bar with the OPS button, its apps and a clock. By default each bar shows only the apps on its own monitor (untick to see every app everywhere). Where Windows has no taskbar on that monitor, the bar reserves its strip so maximised windows stop above it.
- **Hide single hub panels** (Settings → Hub): tick/untick System status, Activity log, Discord voice, Notes, Minecraft, Routine, Local node and the mixer one by one. A side with nothing left disappears and the middle gets wider.
- **Settings split into tabs**: General, Keys & Taskbar, Hub, Links & Pins, Widgets, Audio, Connections, About & Updates — each tab starts with one line saying what it's for, and every option has a plain-language hint.
- New **Widgets** tab: turn each pop-out widget on/off, plus *Turn click-through off on all* / *Unlock all* (these two work immediately).
- Mistakes are shown on the right tab (e.g. an invalid hotkey or web address); "&" in labels displays correctly; widgets step aside while Settings is open.

## v0.4.0 — pop-out widgets
- **Widgets:** detach any hub panel (system status, activity log, Minecraft, routine, Discord voice, local node, audio mixer) into its own small always-on-top window that stays live without opening the hub. Right-click a panel in the hub → *Pop out*, or OPS button right-click → *Widgets*.
- Per widget (right-click it): opacity, width, click-through, lock position, hide over full-screen apps, close. Drag the grip strip (the mixer: its title row) to move. Positions are remembered across restarts; a widget whose monitor is gone comes back to the main screen.
- Widgets step aside while the hub is open, never cover each other when they first appear, and shift by a pixel every few minutes (OLED care). Buttons inside them work (mixer faders/mute, Discord join/mute).
- Click-through widgets can't be right-clicked, so OPS button right-click → *Widgets* → *Turn click-through off on all*.

## v0.3.0 — first public release
- Discord voice panel in the hub's right deck: favourite voice channels, members + who's talking, join / leave, mute / deafen. One-click *Connect with Discord* (or your own Discord app).
- Much faster, smoother taskbar: switching apps happens on mouse press; background redraws no longer freeze the bar (clicks used to wait up to 1.4 s); icons load in the background.
- Switching apps no longer pulls other windows forward or makes the old window flash; clicking the app already in front leaves it there (Minimise is in the right-click menu).
- Settings: hide the audio mixer (the viewport takes its height).
- Quick links to local folders open in the FILES tab (right-click = Explorer); links to files open with their program.
- Update check points at this repository's releases.

## v0.2.0
- Installer / uninstaller (per user), Overlay or Full taskbar mode with OPS's own system tray, first-run welcome, crash reports, update check, icon.
- Windows audio mixer with output/input switching and mic; launcher pin editor; hub size 50–150 %; optional side panels.
