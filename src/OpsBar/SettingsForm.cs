// Settings window: edits settings.json; "Save & restart" applies everything by restarting OPS Bar.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Ops {
  public class SettingsForm : Form {
    readonly Settings s;
    ComboBox theme, hubScale; Panel swatch; Label accentLbl; string accent;
    TextBox hotkey, homeUrl, feedUrl, feedLabel, greetName;
    CheckBox winKey, greeting, wlMixer, wlStart, updCheck, deckL, deckR, mixOn; ComboBox tbMode; TextBox updRepo;
    DataGridView links;

    static SettingsForm open;
    public static void ShowSingle() {   // only one settings window at a time
      if (open != null && !open.IsDisposed) { open.Activate(); return; }
      open = new SettingsForm(App.S); open.Show();
    }

    public SettingsForm(Settings settings) {
      s = settings; accent = s.Accent ?? "";
      Text = "OPS Bar — Settings"; StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedDialog;
      MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = true; TopMost = true;
      try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
      BackColor = Th.Bg; ForeColor = Th.Text; Font = Th.F(9.5f); ClientSize = new Size(640, 690); AutoScaleMode = AutoScaleMode.Dpi;

      var root = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(18, 14, 18, 8) };
      Controls.Add(root);
      var title = new Label { Text = "OPS BAR // SETTINGS", Font = Th.F(13f, true), ForeColor = Th.Amber, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
      root.Controls.Add(title);

      // ---- look
      root.Controls.Add(Section("01 // LOOK"));
      theme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, BackColor = Th.Panel, ForeColor = Th.Text, FlatStyle = FlatStyle.Flat };
      theme.Items.AddRange(new object[] { "mono", "amber", "cyan", "custom" });
      theme.SelectedItem = (s.Theme ?? "mono").ToLowerInvariant(); if (theme.SelectedIndex < 0) theme.SelectedIndex = 0;
      root.Controls.Add(Row("Theme", theme));
      swatch = new Panel { Width = 26, Height = 22, BorderStyle = BorderStyle.FixedSingle };
      accentLbl = new Label { AutoSize = true, ForeColor = Th.Muted, Margin = new Padding(8, 5, 0, 0) };
      var pick = Btn("Pick colour…", PickAccent); var clear = Btn("Default", () => { accent = ""; ShowAccent(); });
      var accRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
      accRow.Controls.AddRange(new Control[] { swatch, accentLbl, pick, clear });
      root.Controls.Add(Row("Accent colour", accRow)); ShowAccent();
      hubScale = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, BackColor = Th.Panel, ForeColor = Th.Text, FlatStyle = FlatStyle.Flat };
      foreach (var p in new[] { 50, 75, 100, 125, 150 }) hubScale.Items.Add(p + " %" + (p == 100 ? "  (fit screen)" : ""));
      hubScale.SelectedIndex = Math.Max(0, Math.Min(4, (int)Math.Round((s.HubScale - 50) / 25.0)));
      root.Controls.Add(Row("Hub size", hubScale));
      root.Controls.Add(Hint("Size of the panel that opens with the OPS button / Windows key — the panel and everything in it scale together. 100 % fits your screen; above 100 % the panel stays on-screen and its contents grow."));

      // ---- keys
      root.Controls.Add(Section("02 // KEYS"));
      hotkey = Box(s.Hotkey, 200); hotkey.ReadOnly = true; hotkey.Cursor = Cursors.Hand;
      hotkey.KeyDown += CaptureHotkey; hotkey.Enter += (o, e) => hotkey.Text = "press keys…"; hotkey.Leave += (o, e) => { if (hotkey.Text == "press keys…") hotkey.Text = s.Hotkey; };
      root.Controls.Add(Row("Open/close hotkey", hotkey));
      winKey = Check("Windows key opens OPS (instead of the Start menu)", s.WinKeyOpens); root.Controls.Add(winKey);

      // ---- hub
      root.Controls.Add(Section("03 // HUB"));
      deckL = Check("Show the left side panel (system status, activity log)", s.ShowLeftDeck); root.Controls.Add(deckL);
      deckR = Check("Show the right side panel (Discord voice, notes)", s.ShowRightDeck); root.Controls.Add(deckR);
      mixOn = Check("Show the audio mixer under the viewport", s.ShowMixer); root.Controls.Add(mixOn);
      root.Controls.Add(Hint("Hidden panels give their space to the viewport and mixer."));
      homeUrl = Box(s.HomeUrl, 380); root.Controls.Add(Row("Home page URL", homeUrl));
      root.Controls.Add(Hint("Shown in the HOME tab. Leave empty to open on the app launcher."));
      links = new DataGridView {
        Width = 590, Height = 120, BackgroundColor = Th.Panel, GridColor = Th.Line, BorderStyle = BorderStyle.FixedSingle,
        AllowUserToAddRows = true, AllowUserToDeleteRows = true, RowHeadersVisible = false, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
        EnableHeadersVisualStyles = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
      };
      links.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Th.Bg, ForeColor = Th.AmberDim, Font = Th.F(9f, true) };
      links.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Th.Panel, ForeColor = Th.Text, SelectionBackColor = Th.Line, SelectionForeColor = Th.Amber };
      links.Columns.Add("name", "QUICK LINK NAME"); links.Columns.Add("url", "URL"); links.Columns[0].FillWeight = 35;
      foreach (var l in s.Links) links.Rows.Add(l.Name, l.Url);
      root.Controls.Add(links);
      root.Controls.Add(Hint("Tabs next to APPS / FILES. Right-click a tab in the hub to open it in your browser."));
      root.Controls.Add(Hint("Launcher pins: right-click a tile in the APPS tab to move, rename, group or unpin it; right-click a search result to pin it."));
      root.Controls.Add(Btn("Edit pins.json by hand…", () => OpenFile("pins.json")));
      root.Controls.Add(Hint("Discord voice panel (right deck): favourite voice channels, who's in them, join / leave, mute / deafen. Needs your own free Discord app."));
      root.Controls.Add(Btn("Discord voice panel setup…", () => new DiscordSetupForm().Show()));

      // ---- status feed
      root.Controls.Add(Section("04 // STATUS FEED (OPTIONAL)"));
      feedUrl = Box(s.FeedUrl, 380); root.Controls.Add(Row("Feed URL", feedUrl));
      feedLabel = Box(s.FeedLabel, 160); root.Controls.Add(Row("Feed label", feedLabel));
      root.Controls.Add(Hint("A JSON status endpoint (e.g. a home server). Leave empty to show this PC's own stats."));

      // ---- greeting + audio
      root.Controls.Add(Section("05 // GREETING & AUDIO"));
      greeting = Check("Welcome screen once after each PC start", s.Greeting); root.Controls.Add(greeting);
      greetName = Box(s.GreetingName, 200); root.Controls.Add(Row("Name to greet", greetName));
      root.Controls.Add(Hint("Empty = your Windows user name (" + Environment.UserName + ")."));
      wlMixer = Check("Use Elgato Wave Link's mixer when Wave Link is installed", s.WaveLinkMixer); root.Controls.Add(wlMixer);
      wlStart = Check("Start Wave Link at sign-in if it isn't running", s.WaveLinkAutoStart); root.Controls.Add(wlStart);

      // ---- taskbar + install
      root.Controls.Add(Section("06 // TASKBAR & INSTALL"));
      tbMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 380, BackColor = Th.Panel, ForeColor = Th.Text, FlatStyle = FlatStyle.Flat };
      tbMode.Items.AddRange(new object[] { "Overlay — change nothing in Windows", "Full — OPS replaces the Windows taskbar (▲ TRAY shows Windows' tray)" });
      tbMode.SelectedIndex = (s.TaskbarMode ?? "").ToLowerInvariant() == "full" ? 1 : 0;
      root.Controls.Add(Row("Taskbar mode", tbMode));
      root.Controls.Add(Hint("The original taskbar settings were saved before OPS Bar changed anything; Overlay or uninstalling restores them."));
      if (Installer.IsInstalled) root.Controls.Add(Btn("Uninstall OPS Bar…", () => { try { Process.Start(Installer.InstalledExe, "--uninstall"); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "OPS Bar"); } }));
      else root.Controls.Add(Hint("Not installed (running as a portable copy). Run the downloaded OPSBar.exe again to install."));

      // ---- updates
      root.Controls.Add(Section("07 // UPDATES & ABOUT"));
      updCheck = Check("Check for new versions (twice a day)", s.UpdateCheck); root.Controls.Add(updCheck);
      updRepo = Box(s.UpdateRepo, 260); root.Controls.Add(Row("GitHub repo", updRepo));
      root.Controls.Add(Hint("owner/repo whose releases are checked. Only public release info is read; nothing installs by itself."));
      root.Controls.Add(Hint("OPS Bar " + Application.ProductVersion + "  ·  data folder: " + App.Dir));
      root.Controls.Add(Btn("Open crash reports", Crash.OpenFolder));

      // ---- buttons
      var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 10, 12, 10), BackColor = Th.Panel };
      var save = Btn("Save && restart", SaveAndRestart); save.ForeColor = Th.Amber;
      bar.Controls.Add(save); bar.Controls.Add(Btn("Cancel", Close)); bar.Controls.Add(Btn("Open data folder", () => OpenFile(null)));
      Controls.Add(bar);
      FormClosed += (o, e) => open = null;
    }

    // ---- small builders, all in the terminal style
    static Label Section(string t) { return new Label { Text = t, Font = Th.F(10f, true), ForeColor = Th.AmberDim, AutoSize = true, Margin = new Padding(0, 14, 0, 4) }; }
    static Label Hint(string t) { return new Label { Text = t, ForeColor = Th.Muted, AutoSize = true, MaximumSize = new Size(590, 0), Margin = new Padding(0, 0, 0, 4) }; }
    static TextBox Box(string v, int w) { return new TextBox { Text = v ?? "", Width = w, BackColor = Th.Panel, ForeColor = Th.Text, BorderStyle = BorderStyle.FixedSingle }; }
    static CheckBox Check(string t, bool v) { return new CheckBox { Text = t, Checked = v, AutoSize = true, ForeColor = Th.Text, Margin = new Padding(0, 4, 0, 2) }; }
    static Button Btn(string t, Action a) {
      var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Th.Panel, ForeColor = Th.Text, Margin = new Padding(6, 2, 0, 2), Padding = new Padding(6, 2, 6, 2) };
      b.FlatAppearance.BorderColor = Th.Line; b.Click += (o, e) => a(); return b;
    }
    static Control Row(string label, Control c) {
      var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
      p.Controls.Add(new Label { Text = label, Width = 150, ForeColor = Th.Text, Margin = new Padding(0, 5, 0, 0) }); p.Controls.Add(c); return p;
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
      if (!MiniBar.ParseHotkey(hotkey.Text, out m, out v)) { MessageBox.Show(this, "The hotkey needs a modifier (Ctrl, Alt, Shift or Win) plus a key.", "OPS Bar"); return; }
      foreach (var u in new[] { homeUrl.Text, feedUrl.Text })
        if (!string.IsNullOrWhiteSpace(u) && !Uri.IsWellFormedUriString(u.Trim(), UriKind.Absolute)) { MessageBox.Show(this, "Not a valid URL: " + u, "OPS Bar"); return; }
      s.HubScale = 50 + hubScale.SelectedIndex * 25; s.ShowLeftDeck = deckL.Checked; s.ShowRightDeck = deckR.Checked; s.ShowMixer = mixOn.Checked;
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
      s.Save();
      App.Diag("settings saved, restarting");
      Program.RestartRequested = true; Application.Exit();   // Program.Main relaunches after the mutex is released
    }
  }
}
