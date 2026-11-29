// Settings window: edits settings.json; "Save & restart" applies everything by restarting OPS Bar.
// v0.5 (2026-11-27): split into tabs (left column) so each page is short; every page starts with one line saying what it's for.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Ops {
  public class SettingsForm : Form {
    readonly Settings s;
    ComboBox theme, hubScale, clockFmt; Panel swatch; Label accentLbl; string accent;
    TextBox hotkey, homeUrl, feedUrl, feedLabel, greetName;
    CheckBox clickMin, winKey, greeting, wlMixer, wlStart, updCheck, mixOn, allMon, ownApps;
    readonly Dictionary<string, CheckBox> panelChecks = new Dictionary<string, CheckBox>();
    readonly Dictionary<string, ComboBox> alignBoxes = new Dictionary<string, ComboBox>(); ComboBox tbMode; TextBox updRepo;
    DataGridView links;
    readonly Dictionary<string, CheckBox> widgetChecks = new Dictionary<string, CheckBox>();

    const int PageW = 540;   // content width of a page
    readonly Panel content; readonly FlowLayoutPanel nav;
    readonly List<KeyValuePair<Label, Control>> pages = new List<KeyValuePair<Label, Control>>();

    static SettingsForm open;
    public static bool IsShowing { get { return open != null && !open.IsDisposed && open.Visible; } }   // widgets step aside meanwhile
    static int lastPage;
    public static void ShowSingle() { ShowSingle(-1); }
    public static void ShowSingle(int page) {   // only one settings window at a time; page = which tab (-1 = the last one used)
      if (open != null && !open.IsDisposed) { if (page >= 0) open.ShowPage(page); open.Activate(); return; }
      if (page >= 0) lastPage = page;
      open = new SettingsForm(App.S); open.Show();
    }

    public SettingsForm(Settings settings) {
      s = settings; accent = s.Accent ?? "";
      Text = "OPS Bar — Settings"; StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedDialog;
      MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = true; TopMost = true;
      try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
      BackColor = Th.Bg; ForeColor = Th.Text; Font = Th.F(9.5f); ClientSize = new Size(820, 640); AutoScaleMode = AutoScaleMode.Dpi;

      // ---- layout: header / [nav | page] / button bar
      var header = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Th.Bg };
      header.Controls.Add(new Label { Text = "OPS BAR // SETTINGS", Font = Th.F(13f, true), ForeColor = Th.Amber, AutoSize = true, Location = new Point(18, 13) });
      header.Paint += (o, e) => { using (var p = new Pen(Th.Line)) e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1); };
      nav = new FlowLayoutPanel { Dock = DockStyle.Left, Width = 190, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Th.Panel, Padding = new Padding(0, 10, 0, 0) };
      content = new Panel { Dock = DockStyle.Fill, BackColor = Th.Bg, Padding = new Padding(22, 14, 10, 8) };
      var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 10, 12, 10), BackColor = Th.Panel };
      var save = Btn("Save && restart", SaveAndRestart); save.ForeColor = Th.Amber; save.FlatAppearance.BorderColor = Th.AmberDim;
      bar.Controls.Add(save); bar.Controls.Add(Btn("Cancel", Close));
      bar.Controls.Add(new Label { Text = "Changes apply when OPS Bar restarts (a couple of seconds).", ForeColor = Th.Muted, AutoSize = true, Margin = new Padding(0, 8, 14, 0) });
      Controls.Add(content); Controls.Add(nav); Controls.Add(bar); Controls.Add(header);

      // ---- 01 GENERAL
      var p1 = Page("GENERAL", "How OPS Bar looks, and the welcome screen.");
      theme = Combo(160); theme.Items.AddRange(new object[] { "mono", "amber", "cyan", "custom" });
      theme.SelectedItem = (s.Theme ?? "mono").ToLowerInvariant(); if (theme.SelectedIndex < 0) theme.SelectedIndex = 0;
      p1.Controls.Add(Row("Theme", theme));
      p1.Controls.Add(Hint("mono = black & white, amber / cyan = coloured, custom = your accent colour below."));
      swatch = new Panel { Width = 26, Height = 22, BorderStyle = BorderStyle.FixedSingle };
      accentLbl = new Label { AutoSize = true, ForeColor = Th.Muted, Margin = new Padding(8, 5, 0, 0) };
      var accRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
      accRow.Controls.AddRange(new Control[] { swatch, accentLbl, Btn("Pick colour…", PickAccent), Btn("Default", () => { accent = ""; ShowAccent(); }) });
      p1.Controls.Add(Row("Accent colour", accRow)); ShowAccent();
      hubScale = Combo(210);
      foreach (var p in new[] { 50, 75, 100, 125, 150 }) hubScale.Items.Add(p + " %" + (p == 100 ? "  (fit screen)" : ""));
      hubScale.SelectedIndex = Math.Max(0, Math.Min(4, (int)Math.Round((s.HubScale - 50) / 25.0)));
      p1.Controls.Add(Row("Hub size", hubScale));
      p1.Controls.Add(Hint("100 % fills your screen. Smaller = a compact hub; bigger = larger text and panels."));
      clockFmt = Combo(250); clockFmt.Items.AddRange(new object[] { "Match Windows", "12-hour (3:45 PM)", "24-hour (15:45)" });
      clockFmt.SelectedIndex = s.ClockFormat == "12" ? 1 : s.ClockFormat == "24" ? 2 : 0;
      p1.Controls.Add(Row("Clock", clockFmt));
      p1.Controls.Add(Hint("Also: right-click the clock on the bar. To change the actual time or time zone, use Windows' Date & time settings (in that same right-click menu)."));
      p1.Controls.Add(Sub("WELCOME SCREEN"));
      greeting = Check("Show a welcome screen once after each PC start", s.Greeting); p1.Controls.Add(greeting);
      greetName = Box(s.GreetingName, 200); p1.Controls.Add(Row("Name to greet", greetName));
      p1.Controls.Add(Hint("Leave empty to use your Windows name (" + Environment.UserName + "). Replay it any time: OPS button right-click → Play welcome."));

      // ---- 02 KEYS & TASKBAR
      var p2 = Page("KEYS & TASKBAR", "How you open OPS, and whether it replaces the Windows taskbar.");
      hotkey = Box(s.Hotkey, 200); hotkey.ReadOnly = true; hotkey.Cursor = Cursors.Hand;
      hotkey.KeyDown += CaptureHotkey; hotkey.Enter += (o, e) => hotkey.Text = "press keys…"; hotkey.Leave += (o, e) => { if (hotkey.Text == "press keys…") hotkey.Text = s.Hotkey; };
      p2.Controls.Add(Row("Open / close hotkey", hotkey));
      p2.Controls.Add(Hint("Click the box, then press the keys you want (needs Ctrl, Alt, Shift or Win plus a key)."));
      winKey = Check("Windows key opens OPS instead of the Start menu", s.WinKeyOpens); p2.Controls.Add(winKey);
      p2.Controls.Add(Hint("The real Start menu is still on Ctrl+Esc. Games in exclusive full screen keep their Windows key."));
      clickMin = Check("Clicking the app that's already in front minimises it", s.ClickMinimizes); p2.Controls.Add(clickMin);
      p2.Controls.Add(Hint("Like the Windows taskbar. Untick to make a click only ever bring an app forward (Minimise is also in each app's right-click menu)."));
      p2.Controls.Add(Sub("MONITORS"));
      allMon = Check("Show the OPS bar on every monitor", s.BarAllMonitors); p2.Controls.Add(allMon);
      ownApps = Check("Each bar shows only the apps on its own monitor", s.BarOwnApps); p2.Controls.Add(ownApps);
      p2.Controls.Add(Hint("Extra monitors get their own bar with the OPS button, their apps and a clock" + (Screen.AllScreens.Length > 1 ? "" : " (you have one monitor right now — this kicks in when you plug in another)") + ". Untick the second box to see every app on every bar."));
      int mi = 2;
      foreach (var sc in Screen.AllScreens) {
        if (sc.Primary) continue; var dev = sc.DeviceName; var side = MultiBar.Side(sc);
        var cb = Combo(250); cb.Items.AddRange(new object[] { "Toward the main monitor", "Left", "Centre", "Right" });
        string cur; if (!s.BarAlign.TryGetValue(dev, out cur)) cur = "auto";
        cb.SelectedIndex = cur == "left" ? 1 : cur == "center" ? 2 : cur == "right" ? 3 : 0;
        alignBoxes[dev] = cb;
        p2.Controls.Add(Row("Monitor " + mi++ + " (" + (side == "main" ? "main" : side) + ")", cb));
      }
      if (alignBoxes.Count > 0) p2.Controls.Add(Hint("Where the OPS button and apps sit on that monitor's bar. \"Toward the main monitor\" puts them on the edge closest to it, so they're easy to reach (right side on a left monitor)."));
      allMon.CheckedChanged += (o, e) => { ownApps.Enabled = allMon.Checked; foreach (var c in alignBoxes.Values) c.Enabled = allMon.Checked; };
      ownApps.Enabled = allMon.Checked; foreach (var c in alignBoxes.Values) c.Enabled = allMon.Checked;
      p2.Controls.Add(Sub("TASKBAR"));
      tbMode = Combo(PageW - 160);
      tbMode.Items.AddRange(new object[] { "Overlay — OPS sits on top, Windows is unchanged", "Full — OPS replaces the Windows taskbar" });
      tbMode.SelectedIndex = (s.TaskbarMode ?? "").ToLowerInvariant() == "full" ? 1 : 0;
      p2.Controls.Add(Row("Taskbar mode", tbMode));
      p2.Controls.Add(Hint("Full hides the Windows taskbar and shows OPS's own clock and tray (▲ TRAY shows Windows' tray icons for a moment). Your original taskbar settings were saved first: switching back to Overlay or uninstalling restores them."));

      // ---- 03 HUB
      var p3 = Page("HUB", "What the hub shows when you open it.");
      p3.Controls.Add(Hint("Untick anything you don't want. A side with nothing left on it disappears and the middle of the hub gets wider."));
      p3.Controls.Add(Sub("LEFT SIDE"));
      PanelCheck(p3, "sys", "System status (CPU, memory, disk)", s.ShowLeftDeck, null);
      PanelCheck(p3, "log", "Activity log", s.ShowLeftDeck, null);
      p3.Controls.Add(Sub("RIGHT SIDE"));
      PanelCheck(p3, "discord", "Discord voice", s.ShowRightDeck, null);
      PanelCheck(p3, "notes", "Notes", s.ShowRightDeck, null);
      PanelCheck(p3, "mc", "Minecraft servers", s.ShowRightDeck, "only with a status feed");
      PanelCheck(p3, "routine", "Routine / to-do", s.ShowRightDeck, "only with a status feed");
      PanelCheck(p3, "local", "Local node (headset, mic)", s.ShowRightDeck, "only with a companion helper");
      p3.Controls.Add(Sub("MIDDLE"));
      mixOn = Check("Audio mixer under the viewport", s.ShowMixer); p3.Controls.Add(mixOn);
      p3.Controls.Add(Sub("HOME TAB"));
      homeUrl = Box(s.HomeUrl, PageW - 160); p3.Controls.Add(Row("Home page", homeUrl));
      p3.Controls.Add(Hint("A web page shown in the hub's HOME tab (e.g. https://www.google.com). Leave empty and the hub opens on your apps instead."));

      // ---- 04 LINKS & PINS
      var p4 = Page("LINKS & PINS", "Shortcuts inside the hub: link tabs at the top, and app tiles in APPS.");
      p4.Controls.Add(Sub("QUICK LINK TABS"));
      links = new DataGridView {
        Width = PageW, Height = 150, BackgroundColor = Th.Panel, GridColor = Th.Line, BorderStyle = BorderStyle.FixedSingle,
        AllowUserToAddRows = true, AllowUserToDeleteRows = true, RowHeadersVisible = false, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
        EnableHeadersVisualStyles = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
      };
      links.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Th.Bg, ForeColor = Th.AmberDim, Font = Th.F(9f, true) };
      links.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Th.Panel, ForeColor = Th.Text, SelectionBackColor = Th.Line, SelectionForeColor = Th.Amber };
      links.Columns.Add("name", "NAME"); links.Columns.Add("url", "WEB ADDRESS OR FOLDER"); links.Columns[0].FillWeight = 35;
      foreach (var l in s.Links) links.Rows.Add(l.Name, l.Url);
      p4.Controls.Add(links);
      p4.Controls.Add(Hint("Type in the empty bottom row to add one; select a row and press Delete to remove it. Folders open in the FILES tab. In the hub, right-click a link tab to open it in your browser instead."));
      p4.Controls.Add(Sub("APP TILES (APPS TAB)"));
      p4.Controls.Add(Hint("Edit them right in the hub: right-click a tile to move, rename, group or unpin it; right-click a search result to pin it."));
      p4.Controls.Add(Btn("Edit pins.json by hand…", () => OpenFile("pins.json")));

      // ---- 05 WIDGETS
      var p5 = Page("WIDGETS", "Hub panels popped out as small always-on-top windows that stay live without opening the hub.");
      foreach (var k in Widgets.Kinds) {
        bool avail = Widgets.Available(k) || Widgets.IsOpen(k);
        var c = Check(Widget.Title(k) + (avail ? "" : "  (no data on this PC)"), Widgets.IsOpen(k)); c.Enabled = avail;
        widgetChecks[k] = c; p5.Controls.Add(c);
      }
      p5.Controls.Add(Hint("Also: right-click a panel in the hub → Pop out. Drag a widget by the strip at its top (the mixer: by its title). Right-click a widget for opacity, width, click-through, lock, and hiding over full-screen games."));
      var wRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
      wRow.Controls.Add(Btn("Turn click-through off on all", () => { Widgets.ClickThroughOffAll(); }));
      wRow.Controls.Add(Btn("Unlock all", () => { Widgets.UnlockAll(); }));
      p5.Controls.Add(wRow);
      p5.Controls.Add(Hint("These two buttons work right away — use them if a click-through widget can't be right-clicked any more."));

      // ---- 06 AUDIO
      var p6 = Page("AUDIO", "The mixer in the hub (and the mixer widget).");
      p6.Controls.Add(Hint("By default the mixer shows Windows audio: a fader per app, output and input switching, mic mute."));
      wlMixer = Check("Use Elgato Wave Link's mixer when Wave Link is installed", s.WaveLinkMixer); p6.Controls.Add(wlMixer);
      wlStart = Check("Start Wave Link at sign-in if it isn't running", s.WaveLinkAutoStart); p6.Controls.Add(wlStart);
      p6.Controls.Add(Hint("Only matters if you use an Elgato Wave mic / Wave Link. Without Wave Link these do nothing."));

      // ---- 07 CONNECTIONS
      var p7 = Page("CONNECTIONS", "Optional: Discord voice controls, and stats from another machine.");
      p7.Controls.Add(Sub("DISCORD"));
      p7.Controls.Add(Hint("The right panel's DISCORD box: favourite voice channels, who's in them and talking, join / leave, mute / deafen."));
      p7.Controls.Add(Btn("Set up / reconnect Discord…", () => new DiscordSetupForm().Show()));
      p7.Controls.Add(Sub("STATUS FEED"));
      feedUrl = Box(s.FeedUrl, PageW - 160); p7.Controls.Add(Row("Feed address", feedUrl));
      feedLabel = Box(s.FeedLabel, 160); p7.Controls.Add(Row("Feed name", feedLabel));
      p7.Controls.Add(Hint("Advanced: a JSON status address (e.g. a home server) to show instead of this PC's own CPU / memory / disk. Leave empty if you're not sure — this PC's stats are shown."));

      // ---- 08 ABOUT
      var p8 = Page("ABOUT & UPDATES", "Version, updates, your files, and uninstalling.");
      p8.Controls.Add(new Label { Text = "OPS Bar " + Application.ProductVersion.Split('+')[0], Font = Th.F(11f, true), ForeColor = Th.Text, AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
      p8.Controls.Add(Hint("Made by Pizza Hero Gaming."));
      var webRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
      webRow.Controls.Add(Btn("pizzaherogaming.com", () => App.OpenUrl("https://pizzaherogaming.com"))); webRow.Controls.Add(Btn("OPS Bar on GitHub", () => App.OpenUrl("https://github.com/PizzaHeroGaming/OPS-Bar")));
      p8.Controls.Add(webRow);
      p8.Controls.Add(Sub("THANK YOU"));
      p8.Controls.Add(new Label { Text = "Thank you to TactSupport for testing OPS Bar and all the feedback that shaped it.", ForeColor = Th.Text, AutoSize = true, MaximumSize = new Size(PageW, 0), Margin = new Padding(0, 0, 0, 6) });
      p8.Controls.Add(Sub("UPDATES"));
      updCheck = Check("Tell me when a new version is out (checks twice a day)", s.UpdateCheck); p8.Controls.Add(updCheck);
      p8.Controls.Add(Hint("When there's a new version, right-click the OPS button → Install update, or use the button below. OPS Bar downloads it from GitHub, checks its fingerprint and restarts itself — nothing installs unless you click."));
      var updRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 0) };
      var updState = new Label { AutoSize = true, ForeColor = Th.Muted, Margin = new Padding(6, 7, 0, 0), Text = Updater.NewVersion != null ? "Version " + Updater.NewVersion + " is available." : "" };
      Button installBtn = null;
      installBtn = Btn("Install update", () => { if (Updater.CanInstall) { Close(); Updater.Install(); } else if (Updater.PageUrl != null) App.OpenUrl(Updater.PageUrl); });
      installBtn.ForeColor = Th.Amber; installBtn.Visible = Updater.NewVersion != null;
      Button checkBtn = null;
      checkBtn = Btn("Check now", () => { checkBtn.Enabled = false; updState.Text = "Checking…"; Updater.CheckNow(r => { if (IsDisposed) return; checkBtn.Enabled = true; updState.Text = r; installBtn.Visible = Updater.NewVersion != null; }); });
      updRow.Controls.Add(checkBtn); updRow.Controls.Add(installBtn); updRow.Controls.Add(updState);
      p8.Controls.Add(updRow);
      updRepo = Box(s.UpdateRepo, 260); p8.Controls.Add(Row("Update source", updRepo));
      p8.Controls.Add(Hint("GitHub owner/repo to check — leave as it is unless you build your own copy."));
      p8.Controls.Add(Sub("YOUR FILES"));
      p8.Controls.Add(Hint("Settings, pins, notes and widgets live in " + App.Dir));
      var fRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 0) };
      fRow.Controls.Add(Btn("Open data folder", () => OpenFile(null))); fRow.Controls.Add(Btn("Open crash reports", Crash.OpenFolder));
      p8.Controls.Add(fRow);
      p8.Controls.Add(Sub("UNINSTALL"));
      if (Installer.IsInstalled) {
        p8.Controls.Add(Hint("Removes OPS Bar and puts your Windows taskbar back exactly as it was."));
        p8.Controls.Add(Btn("Uninstall OPS Bar…", () => { try { Process.Start(Installer.InstalledExe, "--uninstall"); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "OPS Bar"); } }));
      } else p8.Controls.Add(Hint("Running as a portable copy (not installed). To install, run the downloaded OPSBar.exe again."));

      NoMnemonics(this);
      ShowPage(Math.Min(lastPage, pages.Count - 1));
      Shown += (o, e) => ActiveControl = null;   // no pre-selected (highlighted) field
      FormClosed += (o, e) => open = null;
    }

    void PanelCheck(Control page, string kind, string label, bool sideOn, string note) {
      var c = Check(label + (note != null ? "  (" + note + ")" : ""), sideOn && App.PanelOn(kind)); panelChecks[kind] = c; page.Controls.Add(c);
    }
    static void NoMnemonics(Control c) { var l = c as Label; if (l != null) l.UseMnemonic = false; var b = c as ButtonBase; if (b != null && !(c is Button)) b.UseMnemonic = false; foreach (Control k in c.Controls) NoMnemonics(k); }
    // ---- pages + nav
    FlowLayoutPanel Page(string name, string about) {
      int idx = pages.Count;
      var pg = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Visible = false };
      pg.Controls.Add(new Label { Text = name, Font = Th.F(12f, true), ForeColor = Th.Amber, AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
      pg.Controls.Add(new Label { Text = about, ForeColor = Th.Text, AutoSize = true, MaximumSize = new Size(PageW, 0), Margin = new Padding(0, 0, 0, 12) });
      content.Controls.Add(pg);
      var tab = new Label { Text = (idx + 1).ToString("00") + "  " + name, AutoSize = false, Width = nav.Width, Height = 34, TextAlign = ContentAlignment.MiddleLeft,
                            Padding = new Padding(16, 0, 0, 0), Margin = new Padding(0), Cursor = Cursors.Hand, ForeColor = Th.Text, BackColor = Th.Panel, Font = Th.F(9.5f) };
      tab.Click += (o, e) => ShowPage(idx);
      tab.MouseEnter += (o, e) => { if (lastPage != idx) tab.BackColor = Color.FromArgb(26, 26, 26); };
      tab.MouseLeave += (o, e) => { if (lastPage != idx) tab.BackColor = Th.Panel; };
      tab.Paint += (o, e) => { if (lastPage == idx) using (var b = new SolidBrush(Th.Amber)) e.Graphics.FillRectangle(b, 0, 0, 4, tab.Height); };
      nav.Controls.Add(tab);
      pages.Add(new KeyValuePair<Label, Control>(tab, pg));
      return pg;
    }
    void ShowPage(int i) {
      lastPage = i;
      for (int k = 0; k < pages.Count; k++) {
        bool on = k == i; var t = pages[k].Key;
        t.BackColor = on ? Th.Bg : Th.Panel; t.ForeColor = on ? Th.Amber : Th.Text; t.Font = Th.F(9.5f, on); t.Invalidate();
        pages[k].Value.Visible = on;
      }
    }

    // ---- small builders, all in the terminal style
    static Label Sub(string t) { return new Label { Text = "// " + t, Font = Th.F(9.5f, true), ForeColor = Th.AmberDim, AutoSize = true, Margin = new Padding(0, 16, 0, 4) }; }
    static Label Hint(string t) { return new Label { Text = t, ForeColor = Th.Muted, AutoSize = true, MaximumSize = new Size(PageW, 0), Margin = new Padding(0, 0, 0, 6) }; }
    static TextBox Box(string v, int w) { return new TextBox { Text = v ?? "", Width = w, BackColor = Th.Panel, ForeColor = Th.Text, BorderStyle = BorderStyle.FixedSingle }; }
    static ComboBox Combo(int w) { return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = w, BackColor = Th.Panel, ForeColor = Th.Text, FlatStyle = FlatStyle.Flat }; }
    static CheckBox Check(string t, bool v) { return new CheckBox { Text = t, Checked = v, AutoSize = true, ForeColor = Th.Text, Margin = new Padding(0, 4, 0, 2) }; }
    static Button Btn(string t, Action a) {
      var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Th.Panel, ForeColor = Th.Text, Margin = new Padding(0, 2, 8, 2), Padding = new Padding(6, 2, 6, 2) };
      b.FlatAppearance.BorderColor = Th.Line; b.Click += (o, e) => a(); return b;
    }
    static Control Row(string label, Control c) {
      var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 2) };
      p.Controls.Add(new Label { Text = label, Width = 165, ForeColor = Th.Text, Margin = new Padding(0, 5, 0, 0) }); p.Controls.Add(c); return p;
    }

    void ShowAccent() {
      Color c = Th.Amber; bool ok = false;
      if (!string.IsNullOrWhiteSpace(accent)) { try { c = ColorTranslator.FromHtml(accent); ok = true; } catch { } }
      swatch.BackColor = c; accentLbl.Text = ok ? accent.ToUpperInvariant() : "theme default";
    }
    void PickAccent() {
      using (var d = new ColorDialog { FullOpen = true, Color = swatch.BackColor }) {
        if (d.ShowDialog(this) == DialogResult.OK) { accent = "#" + d.Color.R.ToString("X2") + d.Color.G.ToString("X2") + d.Color.B.ToString("X2"); ShowAccent(); }
      }
    }
    void CaptureHotkey(object o, KeyEventArgs e) {
      e.SuppressKeyPress = true;
      var k = e.KeyCode; if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin) return;
      var parts = new List<string>();
      if (e.Control) parts.Add("Ctrl"); if (e.Alt) parts.Add("Alt"); if (e.Shift) parts.Add("Shift");
      if ((Control.ModifierKeys & Keys.LWin) != 0 || (Control.ModifierKeys & Keys.RWin) != 0) parts.Add("Win");
      if (parts.Count == 0) { hotkey.Text = "needs Ctrl / Alt / Shift / Win"; return; }
      parts.Add(k.ToString()); hotkey.Text = string.Join("+", parts);
    }
    void OpenFile(string name) {
      try {
        if (name == null) Process.Start("explorer.exe", "\"" + App.Dir + "\"");
        else Process.Start("notepad.exe", "\"" + Path.Combine(App.Dir, name) + "\"");
      }
      catch (Exception ex) { MessageBox.Show(this, ex.Message, "OPS Bar"); }
    }

    void SaveAndRestart() {
      uint m, v;
      if (!MiniBar.ParseHotkey(hotkey.Text, out m, out v)) { ShowPage(1); MessageBox.Show(this, "The hotkey needs a modifier (Ctrl, Alt, Shift or Win) plus a key.", "OPS Bar"); return; }
      if (!string.IsNullOrWhiteSpace(homeUrl.Text) && !Uri.IsWellFormedUriString(homeUrl.Text.Trim(), UriKind.Absolute)) { ShowPage(2); MessageBox.Show(this, "The home page needs to be a full web address, like https://www.google.com", "OPS Bar"); return; }
      if (!string.IsNullOrWhiteSpace(feedUrl.Text) && !Uri.IsWellFormedUriString(feedUrl.Text.Trim(), UriKind.Absolute)) { ShowPage(6); MessageBox.Show(this, "The feed address needs to be a full web address (http://… or https://…).", "OPS Bar"); return; }
      s.HubScale = 50 + hubScale.SelectedIndex * 25; s.ShowMixer = mixOn.Checked;
      s.HiddenPanels = new List<string>(); foreach (var kv in panelChecks) if (!kv.Value.Checked) s.HiddenPanels.Add(kv.Key);
      Func<string, bool> on = k => panelChecks[k].Checked;
      s.ShowLeftDeck = on("sys") || on("log");
      s.ShowRightDeck = on("discord") || on("notes") || (on("mc") && App.Has("mc")) || (on("routine") && App.Has("routine")) || (on("local") && App.St.Local != null);
      s.ClockFormat = new[] { "auto", "12", "24" }[Math.Max(0, clockFmt.SelectedIndex)];
      s.ClickMinimizes = clickMin.Checked;
      s.BarAllMonitors = allMon.Checked; s.BarOwnApps = ownApps.Checked;
      foreach (var kv in alignBoxes) s.BarAlign[kv.Key] = new[] { "auto", "left", "center", "right" }[Math.Max(0, kv.Value.SelectedIndex)];
      s.Theme = (string)theme.SelectedItem; s.Accent = accent; s.Hotkey = hotkey.Text; s.WinKeyOpens = winKey.Checked;
      s.HomeUrl = homeUrl.Text.Trim(); s.FeedUrl = feedUrl.Text.Trim(); s.FeedLabel = string.IsNullOrWhiteSpace(feedLabel.Text) ? "SERVER" : feedLabel.Text.Trim();
      s.Greeting = greeting.Checked; s.GreetingName = greetName.Text.Trim(); s.WaveLinkMixer = wlMixer.Checked; s.WaveLinkAutoStart = wlStart.Checked;
      var newMode = tbMode.SelectedIndex == 1 ? "full" : "overlay";
      if (newMode != (s.TaskbarMode ?? "overlay").ToLowerInvariant()) { s.TaskbarMode = newMode; try { Installer.ApplyTaskbarMode(newMode); } catch (Exception ex) { App.Diag("taskbar mode: " + ex.Message); } }
      s.UpdateCheck = updCheck.Checked; s.UpdateRepo = updRepo.Text.Trim();
      s.Links = new List<QuickLink>();
      foreach (DataGridViewRow r in links.Rows) {
        if (r.IsNewRow) continue;
        var n = Convert.ToString(r.Cells[0].Value) ?? ""; var u = Convert.ToString(r.Cells[1].Value) ?? "";
        if (u.Trim().Length > 0) s.Links.Add(new QuickLink { Name = n.Trim().Length > 0 ? n.Trim() : u.Trim(), Url = u.Trim() });
      }
      foreach (var kv in widgetChecks) if (kv.Value.Enabled && kv.Value.Checked != Widgets.IsOpen(kv.Key)) Widgets.Toggle(kv.Key);   // saved in widgets.json, back after the restart
      s.Save();
      App.Diag("settings saved, restarting");
      Program.RestartRequested = true; Application.Exit();   // Program.Main relaunches after the mutex is released
    }
  }
}
