# Changelog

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
