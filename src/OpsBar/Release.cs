// Release plumbing: crash reports, the update check, and the first-run welcome.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Ops {
  // ------------------------------------------------------------------ crash reports: %LOCALAPPDATA%\OPSBar\crashes\crash-<time>.txt (last 10 kept)
  public static class Crash {
    static DateTime lastSoft = DateTime.MinValue;
    static string Folder { get { return Path.Combine(App.Dir ?? Installer.DataDir, "crashes"); } }

    public static string Write(object ex, bool fatal) {
      try {
        if (!fatal && (DateTime.Now - lastSoft).TotalSeconds < 60) return null;   // a repeating UI error writes one report a minute, not hundreds
        if (!fatal) lastSoft = DateTime.Now;
        Directory.CreateDirectory(Folder);
        var f = Path.Combine(Folder, "crash-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + (fatal ? "" : "-recovered") + ".txt");
        var sb = new StringBuilder();
        sb.AppendLine("OPS Bar " + Application.ProductVersion + (fatal ? " — STOPPED" : " — error, kept running"));
        sb.AppendLine("Time:    " + DateTime.Now.ToString("s"));
        sb.AppendLine("Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? " x64" : "") + ", .NET " + Environment.Version);
        sb.AppendLine("Screens: " + string.Join("; ", Array.ConvertAll(Screen.AllScreens, s => s.Bounds.Width + "x" + s.Bounds.Height + (s.Primary ? " primary" : ""))));
        sb.AppendLine("Uptime:  " + (DateTime.Now - Process.GetCurrentProcess().StartTime).ToString(@"d\.hh\:mm\:ss"));
        sb.AppendLine(); sb.AppendLine(Convert.ToString(ex));
        File.WriteAllText(f, sb.ToString());
        var all = Directory.GetFiles(Folder, "crash-*.txt"); Array.Sort(all);
        for (int i = 0; i < all.Length - 10; i++) try { File.Delete(all[i]); } catch { }
        return f;
      } catch { return null; }
    }

    // Called at start: tell the user (once) if the last run ended in a crash.
    public static void ReportPrevious() {
      try {
        if (!Directory.Exists(Folder)) return;
        var seenF = Path.Combine(Folder, "seen.txt"); DateTime seen = DateTime.MinValue;
        if (File.Exists(seenF)) DateTime.TryParse(File.ReadAllText(seenF).Trim(), out seen);
        string newest = null; DateTime nt = seen;
        foreach (var f in Directory.GetFiles(Folder, "crash-*.txt")) { var t = File.GetLastWriteTime(f); if (t > nt && !f.EndsWith("-recovered.txt")) { nt = t; newest = f; } }
        File.WriteAllText(seenF, DateTime.Now.ToString("s"));
        if (newest != null) Feed.Add(DateTime.Now, "ERR", "ops bar restarted after a crash - report in data folder\\crashes", true);
      } catch { }
    }
    public static void OpenFolder() { try { Directory.CreateDirectory(Folder); Process.Start("explorer.exe", "\"" + Folder + "\""); } catch { } }
  }

  // ------------------------------------------------------------------ update check: GitHub "latest release" of Settings.UpdateRepo ("owner/repo")
  // Only reads public release info (no data about this PC is sent beyond a plain "OPSBar/<version>" user agent). Never installs by itself.
  public static class Updater {
    public static string NewVersion, PageUrl;
    public static event Action Found;
    static System.Threading.Timer timer;

    public static void Start() {
      if (!App.S.UpdateCheck || string.IsNullOrWhiteSpace(App.S.UpdateRepo)) return;
      timer = new System.Threading.Timer(_ => Check(), null, TimeSpan.FromSeconds(30), TimeSpan.FromHours(12));
    }

    static void Check() {
      try {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + App.S.UpdateRepo.Trim().Trim('/') + "/releases/latest");
        req.UserAgent = "OPSBar/" + Application.ProductVersion; req.Accept = "application/vnd.github+json"; req.Timeout = 15000;
        string body; using (var r = req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) body = sr.ReadToEnd();
        var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(body);
        var tag = Convert.ToString(d["tag_name"]).TrimStart('v', 'V'); var page = Convert.ToString(d["html_url"]);
        Version latest, mine;
        if (!Version.TryParse(Pad(tag), out latest) || !Version.TryParse(Pad(Application.ProductVersion), out mine)) return;
        if (latest <= mine || tag == NewVersion) return;
        NewVersion = tag; PageUrl = page;
        App.Diag("update available: " + tag);
        try { App.Bar.BeginInvoke((Action)(() => { Feed.Add(DateTime.Now, "SYS", "update " + tag + " available - right-click OPS to get it", true); if (Found != null) Found(); })); } catch { }
      } catch (Exception e) { App.Diag("update check: " + e.Message); }
    }
    static string Pad(string v) { v = v.Split('-', '+')[0]; return v.IndexOf('.') < 0 ? v + ".0" : v; }   // "0.2.0+abc" / "v1" -> comparable
  }

  // ------------------------------------------------------------------ first-run welcome: name, look, keys — shown once, before the bar appears
  public class FirstRunForm : Form {
    readonly Settings s; TextBox name; RadioButton[] themes; CheckBox winKey, greet;
    static readonly string[] ThemeIds = { "mono", "amber", "cyan" };
    static readonly Color[][] ThemeCols = {
      new[] { Color.FromArgb(240, 240, 240), Color.FromArgb(150, 150, 150) },
      new[] { Color.FromArgb(255, 176, 0), Color.FromArgb(176, 118, 18) },
      new[] { Color.FromArgb(0, 224, 255), Color.FromArgb(0, 140, 168) } };

    public FirstRunForm(Settings st) {
      s = st;
      Text = "OPS Bar — Welcome"; StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; TopMost = true;
      BackColor = Th.Bg; ForeColor = Th.Text; Font = Th.F(9.5f); ClientSize = new Size(560, 470); AutoScaleMode = AutoScaleMode.Dpi;
      try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
      int y = 18;
      Lbl("OPS BAR // FIRST RUN", Th.F(14f, true), Th.Amber, 20, y); y += 34;
      Lbl("A few quick choices. Everything here can be changed later: right-click the OPS button → Settings.", Font, Th.Muted, 20, y, 520); y += 44;

      Lbl("WHAT SHOULD WE CALL YOU?", Th.F(10f, true), Th.AmberDim, 20, y); y += 24;
      name = new TextBox { Text = string.IsNullOrWhiteSpace(s.GreetingName) ? Environment.UserName : s.GreetingName, Left = 24, Top = y, Width = 240, BackColor = Th.Panel, ForeColor = Th.Text, BorderStyle = BorderStyle.FixedSingle };
      Controls.Add(name); y += 40;

      Lbl("LOOK", Th.F(10f, true), Th.AmberDim, 20, y); y += 24;
      themes = new RadioButton[3];
      for (int i = 0; i < 3; i++) {
        int k = i;
        var sw = new Panel { Left = 24 + i * 170, Top = y, Width = 150, Height = 54, BackColor = Color.FromArgb(10, 10, 10), Cursor = Cursors.Hand };
        sw.Paint += (o, e) => { var g = e.Graphics; var c = ThemeCols[k];
          using (var p = new Pen(themes[k].Checked ? c[0] : Th.Line, themes[k].Checked ? 2 : 1)) g.DrawRectangle(p, 1, 1, sw.Width - 3, sw.Height - 3);
          using (var b = new SolidBrush(c[0])) { g.FillRectangle(b, 12, 14, 9, 9); g.DrawString("OPS", Th.F(11f, true), b, 26, 8); }
          using (var b = new SolidBrush(c[1])) g.DrawString("CPU 12%  ■■■□□", Th.F(8f), b, 12, 32); };
        sw.Click += (o, e) => themes[k].Checked = true;
        Controls.Add(sw);
        themes[i] = new RadioButton { Text = ThemeIds[i].ToUpper(), Left = 24 + i * 170, Top = y + 58, AutoSize = true, ForeColor = Th.Text, Checked = (s.Theme ?? "mono") == ThemeIds[i] };
        themes[i].CheckedChanged += (o, e) => { foreach (Control c in Controls) if (c is Panel) c.Invalidate(); };
        Controls.Add(themes[i]);
      }
      if (!Array.Exists(themes, r => r.Checked)) themes[0].Checked = true;
      y += 92;

      Lbl("KEYS", Th.F(10f, true), Th.AmberDim, 20, y); y += 24;
      Lbl("Open or close OPS any time with " + s.Hotkey + ".", Font, Th.Text, 24, y); y += 24;
      winKey = new CheckBox { Text = "Let the Windows key open OPS instead of the Start menu", Checked = s.WinKeyOpens, Left = 24, Top = y, AutoSize = true, ForeColor = Th.Text }; Controls.Add(winKey); y += 26;
      greet = new CheckBox { Text = "Show a welcome screen after each PC start", Checked = s.Greeting, Left = 24, Top = y, AutoSize = true, ForeColor = Th.Text }; Controls.Add(greet);

      var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 54, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 11, 12, 10), BackColor = Th.Panel };
      var go = new Button { Text = "Let's go", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Th.Panel, ForeColor = Th.Amber, Padding = new Padding(10, 2, 10, 2) };
      go.FlatAppearance.BorderColor = Th.Line; go.Click += (o, e) => { Save(); Close(); }; AcceptButton = go;
      bar.Controls.Add(go); Controls.Add(bar);
      FormClosing += (o, e) => { if (!s.FirstRunDone) Save(); };   // closing with X keeps the defaults shown
    }
    void Lbl(string t, Font f, Color c, int x, int y, int maxW = 0) { Controls.Add(new Label { Text = t, Font = f, ForeColor = c, AutoSize = true, Left = x, Top = y, MaximumSize = new Size(maxW, 0) }); }
    void Save() {
      var n = name.Text.Trim(); s.GreetingName = n == Environment.UserName ? "" : n;
      for (int i = 0; i < 3; i++) if (themes[i].Checked) s.Theme = ThemeIds[i];
      s.WinKeyOpens = winKey.Checked; s.Greeting = greet.Checked; s.FirstRunDone = true; s.Save();
    }
  }
}
