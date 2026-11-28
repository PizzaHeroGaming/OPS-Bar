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

  // ------------------------------------------------------------------ update check + in-app install: GitHub "latest release" of Settings.UpdateRepo
  // Only reads public release info (no data about this PC is sent beyond a plain "OPSBar/<version>" user agent).
  // Installing only ever happens when the user clicks "Install update": the release zip is downloaded over HTTPS from GitHub,
  // checked against the SHA-256 printed in the release notes, unpacked to %TEMP%, and the NEW OPSBar.exe is started with
  // --apply-update: it waits for this copy to exit, copies itself over the old files, and starts OPS Bar again.
  public static class Updater {
    public static string NewVersion, PageUrl, AssetUrl, Sha256;
    public static event Action Found;
    public static bool Busy { get; private set; }
    static System.Threading.Timer timer;

    public static void Start() {
      CleanTemp();
      if (!App.S.UpdateCheck || string.IsNullOrWhiteSpace(App.S.UpdateRepo)) return;
      timer = new System.Threading.Timer(_ => Check(false), null, TimeSpan.FromSeconds(30), TimeSpan.FromHours(12));
    }
    public static void CheckNow(Action<string> done) {   // Settings > About: "Check now"
      ThreadPool.QueueUserWorkItem(_ => { var r = Check(true); try { App.Bar.BeginInvoke((Action)(() => done(r))); } catch { } });
    }

    static string Check(bool manual) {
      try {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + App.S.UpdateRepo.Trim().Trim('/') + "/releases/latest");
        req.UserAgent = "OPSBar/" + Application.ProductVersion; req.Accept = "application/vnd.github+json"; req.Timeout = 15000;
        string body; using (var r = req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) body = sr.ReadToEnd();
        var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(body);
        var tag = Convert.ToString(d["tag_name"]).TrimStart('v', 'V'); var page = Convert.ToString(d["html_url"]);
        Version latest, mine;
        if (!Version.TryParse(Pad(tag), out latest) || !Version.TryParse(Pad(Application.ProductVersion), out mine)) return "Couldn't read the version numbers.";
        if (latest <= mine) return "You're up to date (" + Pad(Application.ProductVersion) + ").";
        // the zip: OPSBar-<ver>.zip, else OPSBar.zip; its fingerprint from the release notes ("SHA-256: <64 hex>")
        string asset = null;
        foreach (var o in State.L(d, "assets")) { var n = State.S(o, "name") ?? ""; var u = State.S(o, "browser_download_url");
          if (n.Equals("OPSBar-" + tag + ".zip", StringComparison.OrdinalIgnoreCase)) asset = u; else if (asset == null && n.Equals("OPSBar.zip", StringComparison.OrdinalIgnoreCase)) asset = u; }
        var m = System.Text.RegularExpressions.Regex.Match(Convert.ToString(d.ContainsKey("body") ? d["body"] : ""), "SHA-?256:\\s*([0-9a-fA-F]{64})");
        bool isNew = tag != NewVersion;
        NewVersion = tag; PageUrl = page; AssetUrl = asset; Sha256 = m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
        if (isNew) {
          App.Diag("update available: " + tag + (asset == null ? " (no zip attached)" : ""));
          try { App.Bar.BeginInvoke((Action)(() => { Feed.Add(DateTime.Now, "SYS", "update " + tag + " available - right-click OPS > Install update", true); if (Found != null) Found(); })); } catch { }
        }
        return "Version " + tag + " is available.";
      } catch (Exception e) { App.Diag("update check: " + e.Message); return "Couldn't reach GitHub: " + e.Message; }
    }

    public static bool CanInstall { get { return AssetUrl != null && Sha256 != null && !Busy; } }
    static string TempRoot { get { return Path.Combine(Path.GetTempPath(), "OPSBar-update"); } }
    static void CleanTemp() {   // leftovers of the last update (we never run from there by now)
      try { if (Directory.Exists(TempRoot) && !Application.StartupPath.StartsWith(TempRoot, StringComparison.OrdinalIgnoreCase)) Directory.Delete(TempRoot, true); } catch { }
    }

    // ---- install (UI thread; the work happens on a pool thread behind a small progress window)
    public static void Install() {
      if (!CanInstall) { if (PageUrl != null) App.OpenUrl(PageUrl); return; }
      Busy = true; var win = new UpdateForm(NewVersion); win.Show();
      string url = AssetUrl, sha = Sha256, ver = NewVersion;
      ThreadPool.QueueUserWorkItem(_ => {
        string err = null, newExe = null, applier = null, newDir = null;
        try {
          ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
          var dir = Path.Combine(TempRoot, ver); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir);
          var zip = Path.Combine(dir, "OPSBar.zip");
          win.Status("Downloading " + ver + "…");
          using (var wc = new WebClient()) { wc.Headers[HttpRequestHeader.UserAgent] = "OPSBar/" + Application.ProductVersion;
            wc.DownloadProgressChanged += (s, e) => win.Status("Downloading " + ver + "…  " + e.ProgressPercentage + "%");
            var t = wc.DownloadFileTaskAsync(url, zip); t.Wait(); }
          win.Status("Checking the download…");
          string got; using (var f = File.OpenRead(zip)) using (var h = System.Security.Cryptography.SHA256.Create()) got = BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
          if (got != sha) throw new Exception("the download doesn't match the release's SHA-256 fingerprint (got " + got.Substring(0, 12) + "…). Nothing was changed.");
          win.Status("Unpacking…");
          var x = Path.Combine(dir, "files"); System.IO.Compression.ZipFile.ExtractToDirectory(zip, x);
          foreach (var e2 in Directory.GetFiles(x, "OPSBar.exe", SearchOption.AllDirectories)) { newExe = e2; break; }
          if (newExe == null) throw new Exception("the download has no OPSBar.exe in it. Nothing was changed.");
          // the copying is done by a copy of THIS version (so it works whatever the new version's code is)
          var ap = Path.Combine(dir, "apply"); Directory.CreateDirectory(ap);
          File.Copy(Application.ExecutablePath, Path.Combine(ap, "OPSBar.exe"), true);
          var cfg = Application.ExecutablePath + ".config"; if (File.Exists(cfg)) File.Copy(cfg, Path.Combine(ap, "OPSBar.exe.config"), true);
          File.WriteAllText(Path.Combine(ap, "portable"), "");   // never offer setup from here
          applier = Path.Combine(ap, "OPSBar.exe"); newDir = Path.GetDirectoryName(newExe);
        } catch (Exception e) { err = e is AggregateException && e.InnerException != null ? e.InnerException.Message : e.Message; }
        try { App.Bar.BeginInvoke((Action)(() => {
          if (err != null) { Busy = false; win.Fail("Update failed: " + err); App.Diag("update failed: " + err); return; }
          win.Status("Restarting OPS Bar…");
          App.Diag("update " + ver + ": applying from " + newDir);
          Process.Start(new ProcessStartInfo(applier, "--apply-update \"" + newDir + "\" \"" + Application.StartupPath + "\" " + Process.GetCurrentProcess().Id) { UseShellExecute = false });
          Application.Exit();   // the new copy waits for us, replaces the files, starts OPS Bar again
        })); } catch { }
      });
    }

    // ---- the applier: OPSBar.exe --apply-update "<new files>" "<install folder>" <old pid>  (a copy of the old version in %TEMP%,
    //      runs before any window or mutex): waits for OPS Bar to exit, copies the new files over, starts it again
    public static void Apply(string src, string target, int pid) {
      var log = Path.Combine(Installer.DataDir, "update.log");
      Action<string> L = msg => { try { File.AppendAllText(log, DateTime.Now.ToString("s") + " " + msg + "\r\n"); } catch { } };
      try {
        try { var old = Process.GetProcessById(pid); old.WaitForExit(20000); } catch { }   // gone already = fine
        L("applying update from " + src + " to " + target);
        for (int attempt = 1; ; attempt++) {   // web view helpers of the old copy can hold a dll for a moment: retry
          try {
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories)) {
              var rel = f.Substring(src.Length).TrimStart('\\'); if (rel.Equals("portable", StringComparison.OrdinalIgnoreCase)) continue; var dst = Path.Combine(target, rel);
              Directory.CreateDirectory(Path.GetDirectoryName(dst)); Installer.SafeCopy(f, dst);
            }
            break;
          } catch (Exception e) { if (attempt >= 15) throw; L("copy attempt " + attempt + ": " + e.Message); Thread.Sleep(1000); }
        }
        L("update copied; starting " + Path.Combine(target, "OPSBar.exe"));
        Process.Start(new ProcessStartInfo(Path.Combine(target, "OPSBar.exe"), "--restarted") { UseShellExecute = false, WorkingDirectory = target });
      } catch (Exception e) {
        L("UPDATE FAILED: " + e);
        try { Process.Start(new ProcessStartInfo(Path.Combine(target, "OPSBar.exe"), "--restarted") { UseShellExecute = false, WorkingDirectory = target }); } catch { }   // never leave the user without OPS
        MessageBox.Show("OPS Bar couldn't finish updating:\n" + e.Message + "\n\nYour current version was started again. Details: " + log, "OPS Bar");
      }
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

  public class UpdateForm : Form {
    readonly Label msg; readonly Button close;
    public UpdateForm(string ver) {
      Text = "OPS Bar — Update"; StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; TopMost = true;
      try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
      BackColor = Th.Bg; ForeColor = Th.Text; Font = Th.F(9.5f); ClientSize = new Size(460, 130); AutoScaleMode = AutoScaleMode.Dpi;
      Controls.Add(new Label { Text = "OPS BAR // UPDATE TO " + ver, Font = Th.F(11f, true), ForeColor = Th.Amber, AutoSize = true, Location = new Point(18, 14) });
      msg = new Label { Text = "Starting…", ForeColor = Th.Text, AutoSize = false, Location = new Point(18, 46), Size = new Size(424, 40) };
      close = new Button { Text = "Close", FlatStyle = FlatStyle.Flat, BackColor = Th.Panel, ForeColor = Th.Text, Location = new Point(362, 92), Size = new Size(80, 28), Visible = false };
      close.FlatAppearance.BorderColor = Th.Line; close.Click += (o, e) => Close();
      Controls.Add(msg); Controls.Add(close);
    }
    public void Status(string t) { try { BeginInvoke((Action)(() => msg.Text = t)); } catch { } }
    public void Fail(string t) { msg.Text = t; msg.ForeColor = Th.Bad; msg.Height = 44; close.Visible = true; }
  }
}
