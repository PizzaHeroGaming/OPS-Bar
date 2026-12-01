// OPS BAR — sci-fi taskbar strip + command hub for Windows (Pizza Hero Gaming).
//  - MiniBar: the strip along the bottom of the main screen (start button, running apps, status segments), next to the tray.
//  - Hub: panel that slides up from the bar: status deck (left), activity/extra panels (right), a viewport in the middle
//    (home web page, app launcher, files, docked windows) and an audio mixer underneath.
// Data: this PC's own stats by default (LocalStats), or an optional JSON status feed (Settings.FeedUrl), plus an optional
// companion-helper state file (Settings.LocalStateFile). All user-specific values live in settings.json (Settings.cs).
using System; using System.Collections.Generic; using System.Drawing; using System.Drawing.Drawing2D;
using System.IO; using System.Net; using System.Runtime.InteropServices; using System.Threading;
using System.Windows.Forms; using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.WinForms; using Microsoft.Web.WebView2.Core;

namespace Ops {
public static class Th {
  // 2026-11-22: black/white theme (names kept from the amber version; Bad stays red for real problems)
  public static Color Bg = Color.FromArgb(6, 6, 6), Panel = Color.FromArgb(13, 13, 13), Line = Color.FromArgb(58, 58, 58);
  public static Color Amber = Color.FromArgb(240, 240, 240), AmberDim = Color.FromArgb(150, 150, 150), Text = Color.FromArgb(214, 214, 214);
  public static Color Muted = Color.FromArgb(120, 120, 120), Bad = Color.FromArgb(255, 84, 56), Good = Color.FromArgb(240, 240, 240);
  static string mono;
  // Theme presets (Settings.Theme) + optional accent colour. Field names kept from the original amber build.
  public static void Apply(Settings st) {
    switch ((st.Theme ?? "mono").ToLowerInvariant()) {
      case "amber": Amber = Color.FromArgb(255, 176, 0); AmberDim = Color.FromArgb(176, 118, 18); Text = Color.FromArgb(236, 212, 164); Muted = Color.FromArgb(140, 108, 58); Line = Color.FromArgb(72, 54, 22); Good = Amber; break;
      case "cyan": Amber = Color.FromArgb(0, 224, 255); AmberDim = Color.FromArgb(0, 140, 168); Text = Color.FromArgb(200, 236, 242); Muted = Color.FromArgb(92, 132, 142); Line = Color.FromArgb(28, 62, 72); Good = Amber; break;
      default: break;   // mono = the field defaults above
    }
    if (!string.IsNullOrWhiteSpace(st.Accent)) {
      try { var a = ColorTranslator.FromHtml(st.Accent.Trim()); Amber = Good = a; AmberDim = Color.FromArgb(a.R * 2 / 3, a.G * 2 / 3, a.B * 2 / 3); } catch { }
    }
  }
  public static string Mono { get { if (mono == null) { mono = "Consolas"; foreach (var f in FontFamily.Families) if (f.Name == "Cascadia Mono") { mono = f.Name; break; } } return mono; } }
  public static Font F(float size, bool bold = false) { return new Font(Mono, size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point); }
  // chamfered (cut-corner) rectangle, the HUD shape used everywhere
  public static GraphicsPath Chamfer(Rectangle r, int c) {
    var p = new GraphicsPath();
    p.AddPolygon(new[] { new Point(r.Left + c, r.Top), new Point(r.Right, r.Top), new Point(r.Right, r.Bottom - c), new Point(r.Right - c, r.Bottom), new Point(r.Left, r.Bottom), new Point(r.Left, r.Top + c) });
    return p;
  }
}

public class State {
  public Dictionary<string, object> Ops;   // server JSON
  public Dictionary<string, object> Local; // helper JSON
  public DateTime OpsAt = DateTime.MinValue; public string OpsErr;
  static JavaScriptSerializer js = new JavaScriptSerializer();
  public static Dictionary<string, object> Parse(string s) { return js.Deserialize<Dictionary<string, object>>(s); }
  public static Dictionary<string, object> D(object o, string k) { var d = o as Dictionary<string, object>; object v; return d != null && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null; }
  public static object V(object o, string k) { var d = o as Dictionary<string, object>; object v; return d != null && d.TryGetValue(k, out v) ? v : null; }
  public static int I(object o, string k, int def = -1) { var v = V(o, k); try { return v == null ? def : Convert.ToInt32(v); } catch { return def; } }
  public static string S(object o, string k) { var v = V(o, k); return v == null ? null : v.ToString(); }
  public static List<object> L(object o, string k) { var r = new List<object>(); var a = V(o, k) as System.Collections.IEnumerable; if (a == null || a is string) return r; foreach (var x in a) r.Add(x); return r; }
}

public static class App {
  public static string Dir, LocalPath;
  public static Settings S;
  public static bool PanelOn(string kind) { return S.HiddenPanels == null || !S.HiddenPanels.Contains(kind); }   // Settings > Hub: single panels can be hidden
  // the bar clocks: Windows' own 12/24-hour choice unless overridden (Settings > General, or right-click a clock)
  public static bool Clock24 { get { var f = S.ClockFormat ?? "auto"; if (f == "24") return true; if (f == "12") return false; return System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains("H"); } }
  public static string ClockText(DateTime t) { return Clock24 ? t.ToString("HH:mm") : t.ToString("h:mm tt"); }
  public static bool Has(string key) { var d = St.Ops; return d != null && d.ContainsKey(key); }
  public static State St = new State();
  public static MiniBar Bar; public static Hub HubForm;
  public static event Action Updated;
  public static void Run(string dir, string localStatePath) {
    Dir = dir; S = Settings.Load(dir); Settings.EnsureDefaultPins(dir); LocalPath = S.LocalStatePath ?? localStatePath; Th.Apply(S);
    { // hub size 50-150 %. Above 100 % the panel is already screen-sized, so contents only grow while the layout (designed for
      // ~1280x780 logical px) still fits; on a small screen 125/150 % look like 100 %.
      float want = Math.Max(0.5f, Math.Min(1.5f, S.HubScale / 100f)); var wa = Screen.PrimaryScreen.WorkingArea;
      float fit = Math.Min(Math.Min(2500, wa.Width - 60) / 1280f, Math.Min(1340, wa.Height - 16) / 780f);
      Zm.Z = want <= 1f ? want : Math.Max(1f, Math.Min(want, fit)); }
    if (!S.FirstRunDone) { Application.EnableVisualStyles(); using (var f = new FirstRunForm(S)) f.ShowDialog(); Th.Apply(S); }
    if (S.WaveLinkAutoStart) WaveLinkStarter.StartIfNeeded();   // first thing: Wave Link is the slowest part of a voice welcome
    try { CoreWebView2Environment.SetLoaderDllFolderPath(Path.GetDirectoryName(Application.ExecutablePath)); } catch {}   // WebView2Loader.dll ships next to the exe (NOT in the data folder)
    Application.EnableVisualStyles();
    // diagnostics: record why we ever stop (2026-11-22: the process once vanished silently after boot)
    AppDomain.CurrentDomain.UnhandledException += (s, e) => { Diag("UNHANDLED: " + e.ExceptionObject); Crash.Write(e.ExceptionObject, true); try { TaskbarCtl.Leave(); } catch { } };
    Application.ThreadException += (s, e) => { Diag("UI exception (continuing): " + e.Exception); Crash.Write(e.Exception, false); };
    Bar = new MiniBar(); HubForm = new Hub(); HubForm.Preload(); Widgets.Start(); MultiBar.Start();
    Crash.ReportPrevious(); Updater.Start();
    var t = new System.Windows.Forms.Timer { Interval = 15000 }; t.Tick += (s, e) => Refresh(); t.Start(); Refresh();
    var lt = new System.Windows.Forms.Timer { Interval = 2000 }; lt.Tick += (s, e) => ReadLocal(); lt.Start(); ReadLocal();
    if (MixerBase.UseWaveLink) FocusWatch.Start();   // Wave Link focus events only matter for its mixer
    Docker.Load();
    Application.ApplicationExit += (s, e) => { Docker.UnpinAll(); OpsTray.Stop(); TaskbarCtl.Leave(); };   // never strand a window, never leave Windows without a taskbar   // never strand a window off-screen
    if (S.WinKeyOpens) { WinKey.Suppressed = WinKey.ExclusiveFullScreen; WinKey.Start(); }   /* only true exclusive-fullscreen games keep their Win key; fullscreen video/browser windows still get OPS */
    if (S.Greeting && Greeter.ShouldGreet()) {   // show the welcome only once Wave Link is up, so screen and voice start together (max 40 s)
      var gt = new Thread(() => {
        var until = DateTime.Now.AddSeconds(45); bool waited = false;
        // also wait for the homeserver data (network/Tailscale come up a few seconds after sign-in) so the check isn't a false "down"
        while (DateTime.Now < until) {
          bool up = !S.WaveLinkAutoStart; try { if (!up) up = System.Diagnostics.Process.GetProcessesByName("Elgato.WaveLink").Length > 0 && WaveLinkRpc.Call("getApplicationInfo", null).Contains("\"result\""); } catch { }
          bool link = App.St.Ops != null; if (!link) { try { Bar.BeginInvoke((Action)Refresh); } catch { } }
          if (up && link) break; waited = true; Thread.Sleep(1000);
        }
        if (waited) Thread.Sleep(2500);
        try { Bar.BeginInvoke((Action)(() => new Greeter().Show())); } catch { }
      }) { IsBackground = true }; gt.Start();
    }
    Bar.FormClosing += (s, e) => Diag("bar closing: " + e.CloseReason + "\r\n" + Environment.StackTrace);
    DiscordRpc.Start(Dir);
    Application.Run(Bar);
    Diag("Application.Run returned");
  }
  static bool busy;
  public static void Refresh() {
    if (busy) return; busy = true;
    ThreadPool.QueueUserWorkItem(_ => {
      string json = null, err = null;
      Dictionary<string, object> local = null;
      if (S.HasFeed) { try { using (var wc = new WebClient()) { wc.Encoding = System.Text.Encoding.UTF8; json = wc.DownloadString(S.FeedUrl); } } catch (Exception e) { err = e.Message; } }
      else { try { local = LocalStats.Snapshot(); } catch (Exception e) { err = e.Message; } }
      try { Bar.BeginInvoke((Action)(() => {
        busy = false;
        if (local != null) { St.Ops = local; St.OpsAt = DateTime.Now; St.OpsErr = null; }
        else if (json != null) { try { St.Ops = State.Parse(json); St.OpsAt = DateTime.Now; St.OpsErr = null; } catch (Exception e) { St.OpsErr = e.Message; } } else St.OpsErr = err;
        if (Updated != null) Updated();
      })); } catch { busy = false; }
    });
  }
  static DateTime localStamp;
  static void ReadLocal() {
    if (string.IsNullOrEmpty(LocalPath)) return;
    try { var fi = new FileInfo(LocalPath); if (!fi.Exists || fi.LastWriteTimeUtc == localStamp) return; localStamp = fi.LastWriteTimeUtc; St.Local = State.Parse(File.ReadAllText(LocalPath)); if (Updated != null) Updated(); } catch {}
  }
  // Restart Manager (installers/updaters) asks apps to close with WM_QUERYENDSESSION/WM_ENDSESSION + ENDSESSION_CLOSEAPP.
  // OPS used to obey and vanish (2026-11-22, RM session 14:14). Ignore those; real shutdown/logoff (no CLOSEAPP flag) goes through.
  public static bool IgnoreCloseApp(ref Message m) {
    if ((m.Msg == 0x11 || m.Msg == 0x16) && (m.LParam.ToInt64() & 0x1) != 0) { if (m.Msg == 0x11) { m.Result = new IntPtr(1); Diag("ignored an app-close request from an installer/updater"); } return true; }
    return false;
  }
  public static void Diag(string m) { try { File.AppendAllText(Path.Combine(Dir, "ops-console.log"), DateTime.Now.ToString("s") + " " + m + "\r\n"); } catch { } }
  public static void OpenUrl(string url) { try { System.Diagnostics.Process.Start(url); } catch {} }
  public static void OpenUrl(string exe, string args) { try { System.Diagnostics.Process.Start(exe, args); } catch {} }
}

// ------------------------------------------------------------------ boot greeting (2026-11-22)
// Once per PC start (uptime < 10 min, not already shown this boot): full-screen amber intro that types
// "WELCOME HOME, <NAME>", runs a quick system check from the ops data, speaks a time-of-day greeting
// + status line (voice\greet-*.wav, status-*.wav), then fades away. Click or any key skips it.
public class Greeter : Form {
  [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
  public static bool ShouldGreet() {
    try {
      if (GetTickCount64() > 10UL * 60 * 1000) return false;
      var f = Path.Combine(App.Dir, "last-greet.txt"); var boot = DateTime.Now.AddMilliseconds(-(double)GetTickCount64());
      DateTime last; if (File.Exists(f) && DateTime.TryParse(File.ReadAllText(f).Trim(), out last) && last > boot) return false;
      File.WriteAllText(f, DateTime.Now.ToString("s")); return true;
    } catch { return false; }
  }
  protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x8; return cp; } }
  DateTime t0 = DateTime.Now; string title = "WELCOME HOME, " + App.S.GreetingNameOrUser.ToUpperInvariant(), sub; int typed;
  List<string[]> checks; DateTime? checksAt, doneAt; bool spoke, closing; DateTime closeAt;
  Font fHdr = Th.F(11f, true), fTitle = Th.F(40f, true), fSub = Th.F(13f), fChk = Th.F(14f);
  System.Windows.Forms.Timer tm;
  public Greeter() {
    FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
    Bounds = Screen.PrimaryScreen.Bounds; BackColor = Color.Black; DoubleBuffered = true; Opacity = 0; KeyPreview = true;
    int h = DateTime.Now.Hour;
    string part = h >= 5 && h < 12 ? "GOOD MORNING" : h >= 12 && h < 17 ? "GOOD AFTERNOON" : h >= 17 && h < 23 ? "GOOD EVENING" : "LATE SHIFT";
    sub = part + "  ·  " + (DateTime.Now.ToString("ddd dd MMM yyyy") + "  ·  " + App.ClockText(DateTime.Now)).ToUpper();
    MouseClick += (s, e) => Finish(); KeyDown += (s, e) => Finish();
    // both are topmost: never let the hub sit over (or under) the greeting
    Shown += (s, e) => { Current = this; try { if (App.HubForm != null && App.HubForm.Active) App.HubForm.Toggle(); } catch { } };
    FormClosed += (s, e) => { if (Current == this) Current = null; };
    tm = new System.Windows.Forms.Timer { Interval = 30 }; tm.Tick += (s, e) => Step(); tm.Start();
  }
  public static Greeter Current;
  public void Finish() { if (!closing) { closing = true; closeAt = DateTime.Now; } }
  static string Dots(string k, string v) { return k + " " + new string('.', Math.Max(3, 30 - k.Length)) + " " + v; }
  List<string[]> BuildChecks() {   // {text, "ok"|"bad"}
    var l = new List<string[]>(); var o = App.St.Ops; var loc = App.St.Local;
    string src = App.S.HasFeed ? App.S.FeedLabel.ToUpperInvariant() : "THIS PC";
    if (o == null) { l.Add(new[] { Dots(src, "NO LINK"), "bad" }); }
    else {
      var hst = State.D(o, "host"); l.Add(new[] { Dots(src, "ONLINE · CPU " + Math.Max(0, State.I(hst, "cpu")) + "%"), "ok" });
      if (!App.S.HasFeed) { int mem = State.I(hst, "mem"), dsk = State.I(hst, "disk");
        l.Add(new[] { Dots("MEMORY", mem + "% IN USE"), mem > 90 ? "bad" : "ok" }); l.Add(new[] { Dots("SYSTEM DRIVE", dsk + "% FULL"), dsk > 90 ? "bad" : "ok" }); }
      if (App.Has("kuma")) { var k = State.D(o, "kuma"); int up = State.I(k, "up"), tot = State.I(k, "total");
        l.Add(new[] { Dots("SERVICES", up + "/" + tot + " UP"), up == tot ? "ok" : "bad" }); }
      if (App.Has("mc")) { var mc = State.D(o, "mc"); bool relay = State.V(mc, "relay") is bool && (bool)State.V(mc, "relay");
        l.Add(new[] { Dots("RELAY", relay ? "LINKED" : "UNREACHABLE"), relay ? "ok" : "bad" });
        int n = 0, pl = 0; foreach (var sv in State.L(mc, "servers")) { n++; pl += State.I(sv, "online", 0); }
        l.Add(new[] { Dots("MINECRAFT", n + " SERVERS" + (pl > 0 ? " · " + pl + " PLAYING" : " STANDING BY")), "ok" }); }
      if (App.Has("backup")) { var bk = State.D(o, "backup"); var age = State.V(bk, "age_h"); bool bok = age != null && Convert.ToDouble(age) <= 30;
        l.Add(new[] { Dots("OFF-SITE BACKUP", age == null ? "NONE" : Convert.ToDouble(age).ToString("0") + "H AGO"), bok ? "ok" : "bad" }); }
      if (App.Has("routine")) { var r = State.D(o, "routine"); int left = State.L(r, "left").Count;
        l.Add(new[] { Dots("ROUTINE", left == 0 ? "ALL DONE" : left + " TASKS TODAY"), "ok" }); }
    }
    if (loc != null) { int bat = State.I(loc, "battery"); l.Add(new[] { Dots("HEADSET", bat >= 0 ? bat + "%" : "OFF"), bat >= 0 && bat < 20 ? "bad" : "ok" }); }
    return l;
  }
  void Speak(bool allOk, bool offline) {
    int h = DateTime.Now.Hour; string g = h >= 5 && h < 12 ? "morning" : h >= 12 && h < 17 ? "afternoon" : h >= 17 && h < 23 ? "evening" : "night";
    string a = Path.Combine(App.Dir, "voice", "greet-" + g + ".wav"), b = Path.Combine(App.Dir, "voice", offline ? "status-offline.wav" : allOk ? "status-ok.wav" : "status-warn.wav");
    if (!File.Exists(a) && !File.Exists(b)) return;   // no voice pack installed
    ThreadPool.QueueUserWorkItem(_ => {
      // at boot the voice goes through Wave Link's System channel, which only works once Wave Link is up: wait for it (max 90 s)
      var until = DateTime.Now.AddSeconds(90); bool waited = false;
      while (DateTime.Now < until) {
        bool up = false; try { up = System.Diagnostics.Process.GetProcessesByName("Elgato.WaveLink").Length > 0 && WaveLinkRpc.Call("getApplicationInfo", null).Contains("\"result\""); } catch { }
        if (up) break; waited = true; Thread.Sleep(2000);
      }
      if (waited) Thread.Sleep(3000);   // let its audio engine settle after it answers
      try { if (File.Exists(a)) new System.Media.SoundPlayer(a).PlaySync(); Thread.Sleep(250); if (File.Exists(b)) new System.Media.SoundPlayer(b).PlaySync(); } catch {}
    });
  }
  void Step() {
    double ms = (DateTime.Now - t0).TotalMilliseconds;
    if (closing) { Opacity = Math.Max(0, 0.95 - (DateTime.Now - closeAt).TotalMilliseconds / 600.0); if (Opacity <= 0) { tm.Stop(); Close(); } Invalidate(); return; }
    Opacity = Math.Min(0.95, ms / 450.0);
    if (ms > 500) typed = Math.Min(title.Length, (int)((ms - 500) / 55));
    if (typed == title.Length && checksAt == null) {
      // give the homeserver link a few seconds at boot (network may still be coming up)
      if (App.St.Ops == null && ms < 9000) { if ((int)ms % 1500 < 30) App.Refresh(); }
      else { checks = BuildChecks(); checksAt = DateTime.Now;
        bool off = App.St.Ops == null, ok = !off; foreach (var c in checks) if (c[1] == "bad") ok = false;
        if (!spoke) { spoke = true; Speak(ok, off); } }
    }
    if (checksAt != null && doneAt == null && (DateTime.Now - checksAt.Value).TotalMilliseconds > checks.Count * 320 + 200) doneAt = DateTime.Now;
    if (doneAt != null && (DateTime.Now - doneAt.Value).TotalMilliseconds > 3800) Finish();
    Invalidate();
  }
  protected override void OnPaint(PaintEventArgs e) {
    var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
    int cx = Width / 2, w = 980, x = cx - w / 2, y = Height / 2 - 230;
    double ms = (DateTime.Now - t0).TotalMilliseconds;
    using (var b = new SolidBrush(Th.AmberDim)) g.DrawString("◢ OPS BAR // COMMAND DECK", fHdr, b, x, y);
    using (var p = new Pen(Th.Line)) g.DrawLine(p, x, y + 26, x + w, y + 26);
    // scanning line under the header
    int sx = x + (int)((ms / 4) % w); using (var p = new Pen(Th.Amber, 2)) g.DrawLine(p, sx, y + 26, Math.Min(x + w, sx + 90), y + 26);
    string shown = title.Substring(0, typed) + ((int)(ms / 400) % 2 == 0 || typed < title.Length ? "_" : " ");
    using (var b = new SolidBrush(Th.Amber)) g.DrawString(shown, fTitle, b, x - 6, y + 44);
    if (typed == title.Length) using (var b = new SolidBrush(Th.Muted)) g.DrawString(sub, fSub, b, x, y + 118);
    int cy = y + 170;
    if (checks == null && typed == title.Length) using (var b = new SolidBrush(Th.Muted)) g.DrawString("ESTABLISHING LINK" + new string('.', (int)(ms / 300) % 4), fChk, b, x, cy);
    if (checks != null) {
      int n = Math.Min(checks.Count, (int)((DateTime.Now - checksAt.Value).TotalMilliseconds / 320) + 1);
      for (int i = 0; i < n; i++) {
        bool ok = checks[i][1] == "ok";
        using (var b = new SolidBrush(ok ? Th.Amber : Th.Bad)) g.DrawString(ok ? "[ OK ]" : "[ !! ]", fChk, b, x, cy + i * 30);
        using (var b = new SolidBrush(ok ? Th.Text : Th.Bad)) g.DrawString(checks[i][0], fChk, b, x + 90, cy + i * 30);
      }
      if (doneAt != null) using (var b = new SolidBrush(Th.AmberDim)) g.DrawString("ALL SYSTEMS CHECKED  ·  CLICK OR PRESS ANY KEY", fHdr, b, x, cy + checks.Count * 30 + 24);
    }
    // corner brackets
    using (var p = new Pen(Th.Line, 2)) { int L = 40, X0 = x - 40, Y0 = y - 40, X1 = x + w + 40, Y1 = y + 470;
      g.DrawLines(p, new[] { new Point(X0, Y0 + L), new Point(X0, Y0), new Point(X0 + L, Y0) }); g.DrawLines(p, new[] { new Point(X1 - L, Y0), new Point(X1, Y0), new Point(X1, Y0 + L) });
      g.DrawLines(p, new[] { new Point(X0, Y1 - L), new Point(X0, Y1), new Point(X0 + L, Y1) }); g.DrawLines(p, new[] { new Point(X1 - L, Y1), new Point(X1, Y1), new Point(X1, Y1 - L) }); }
  }
}

// ------------------------------------------------------------------ OPS taskbar (2026-11-22)
// Replaces the Windows taskbar's left part: the real taskbar is stripped to just the system tray (Windhawk),
// and this bar runs from the left end of the centred strip up to the tray's left edge, so they read as one.
// [■ OPS] start button | open-app buttons (click = switch/minimise, right-click = menu) | status readouts
public class BarMenuColors : ProfessionalColorTable {   // dark menus (the check-mark margin is white by default)
  public override Color MenuItemSelected { get { return Color.FromArgb(40, 40, 40); } }
  public override Color MenuItemBorder { get { return Th.AmberDim; } }
  public override Color MenuBorder { get { return Th.Line; } }
  public override Color ToolStripDropDownBackground { get { return Th.Panel; } }
  public override Color ImageMarginGradientBegin { get { return Th.Panel; } }
  public override Color ImageMarginGradientMiddle { get { return Th.Panel; } }
  public override Color ImageMarginGradientEnd { get { return Th.Panel; } }
  public override Color CheckBackground { get { return Color.FromArgb(50, 50, 50); } }
  public override Color CheckSelectedBackground { get { return Color.FromArgb(60, 60, 60); } }
  public override Color CheckPressedBackground { get { return Color.FromArgb(60, 60, 60); } }
  public override Color SeparatorDark { get { return Th.Line; } }
}
public class MiniBar : Form {
  [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
  [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
  protected override bool ShowWithoutActivation { get { return true; } }
  protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x8; return cp; } }
  // the strip (this bar + tray) is 2*StripHalf wide, centred on the main screen; leaves room at the edges on normal-width screens
  public static int StripHalf { get { int w = Screen.PrimaryScreen.Bounds.Width; return Math.Min(1300, Math.Max(400, w / 2 - 24)); } }
  List<KeyValuePair<string, Color>> segs = new List<KeyValuePair<string, Color>>();
  Font font = Th.F(9f), fontB = Th.F(9.5f, true), fontT = Th.F(8.5f);
  DateTime hiddenUntil = DateTime.MinValue; ContextMenuStrip menu; uint shellMsg; ToolTip tip = new ToolTip();
  Rectangle startR; List<KeyValuePair<Rectangle, IntPtr>> taskHits = new List<KeyValuePair<Rectangle, IntPtr>>();
  public static Rectangle Tray = Rectangle.Empty;   // screen rect of the Windows tray (from UI Automation)
  IntPtr hover = IntPtr.Zero; string tipText;
  public MiniBar() {
    FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
    BackColor = Th.Bg; DoubleBuffered = true; Height = 40; Opacity = 0.97;
    menu = TaskMenus.New();
    menu.Items.Add("Open OPS hub", null, (s, e) => App.HubForm.Toggle());
    menu.Items.Add(Widgets.MenuItem());
    if (!string.IsNullOrWhiteSpace(App.S.HomeUrl)) menu.Items.Add("Open home page in browser", null, (s, e) => App.OpenUrl(App.S.HomeUrl));
    menu.Items.Add("Settings…", null, (s, e) => SettingsForm.ShowSingle());
    menu.Items.Add("Refresh now", null, (s, e) => App.Refresh());
    menu.Items.Add("Play welcome", null, (s, e) => new Greeter().Show());
    var upd = menu.Items.Add("Update available", null, (s, e) => Updater.Install()); upd.Visible = false; upd.ForeColor = Th.Amber;
    var updNotes = menu.Items.Add("What's new in the update…", null, (s, e) => App.OpenUrl(Updater.PageUrl)); updNotes.Visible = false;
    Updater.Found += () => { upd.Text = Updater.CanInstall ? "Install update " + Updater.NewVersion + " (restarts OPS Bar)" : "Update " + Updater.NewVersion + " available — download…"; upd.Visible = true; updNotes.Visible = Updater.CanInstall; };
    menu.Items.Add("Exit OPS Bar", null, (s, e) => Application.Exit());
    menu.Items.Add(new ToolStripSeparator()); TaskMenus.AddStart(menu.Items);   // Windows' own Start right-click list
    MouseDown += (s, e) => { downTask = IntPtr.Zero; if (e.Button != MouseButtons.Left) return; foreach (var tk in taskHits) if (tk.Key.Contains(e.Location)) { downTask = tk.Value; Tasks.ClickTask(tk.Value); Invalidate(); return; } };   // switch on press, not release: feels instant
    MouseUp += OnUp; MouseMove += OnMove; MouseLeave += (s, e) => { hover = IntPtr.Zero; Invalidate(); };
    App.Updated += Rebuild;
    var t = new System.Windows.Forms.Timer { Interval = 500 }; t.Tick += (s, e) => { Tick(); var fl = Path.Combine(App.Dir, "open.flag"); if (File.Exists(fl)) { string m = ""; try { m = File.ReadAllText(fl).Trim(); File.Delete(fl); } catch {} if (m == "discord-setup") new DiscordSetupForm().Show(); else if (m.StartsWith("widget:")) Widgets.Toggle(m.Substring(7)); else if (m == "update-now") Updater.CheckNow(r => { App.Diag("update-now: " + r); if (Updater.CanInstall) Updater.Install(); }); else if (m.StartsWith("sidebar-test")) MultiBar.Test(m.Length > 13 ? m.Substring(13) : "left"); else if (m.StartsWith("settings")) SettingsForm.ShowSingle(m.Length > 9 ? int.Parse(m.Substring(9)) : -1); else if (m.StartsWith("pin:")) { foreach (var t2 in Tasks.List) if (Docker.ProcOf(t2.Hwnd) == m.Substring(4)) { Docker.Pin(t2.Hwnd, false); break; } } else if (m.StartsWith("opendock:")) { foreach (var it in Docker.Items) if (it.Proc == m.Substring(9)) { App.HubForm.SetMode("dock"); if (!App.HubForm.Active) App.HubForm.Toggle(); var hw = it.Hwnd; var tm = new System.Windows.Forms.Timer { Interval = 600 }; tm.Tick += (s3, e3) => { tm.Stop(); App.HubForm.OpenDockedPublic(hw); }; tm.Start(); break; } } else if (m.StartsWith("unpin:")) { foreach (var it in new List<DockItem>(Docker.Items)) if (it.Proc == m.Substring(6)) Docker.Unpin(it.Hwnd); } else if (m == "apps" || m == "files" || m == "home" || m == "dock") { App.HubForm.SetMode(m); if (!App.HubForm.Active) App.HubForm.Toggle(); } else App.HubForm.Toggle(); } var qf = Path.Combine(App.Dir, "quit.flag"); if (File.Exists(qf)) { try { File.Delete(qf); } catch {} App.Diag("quit requested (update)"); Application.Exit(); return; } var gf = Path.Combine(App.Dir, "greet.flag"); if (File.Exists(gf)) { try { File.Delete(gf); } catch {} new Greeter().Show(); } }; t.Start();
    var tt = new System.Windows.Forms.Timer { Interval = 700 }; tt.Tick += (s, e) => { if (Visible && Tasks.Refresh(Handle)) Invalidate(); }; tt.Start();
    var dt = new System.Windows.Forms.Timer { Interval = 200 }; dt.Tick += (s, e) => { if (Docker.Shown != IntPtr.Zero) Docker.Tick(); }; dt.Start();
    var trayT = new System.Threading.Timer(_ => { var r = TrayProbe.Find(); if (r != Tray) { Tray = r; try { BeginInvoke((Action)Place); } catch {} } }, null, 500, 3000);
    GC.KeepAlive(trayT); trayTimer = trayT;
    Rebuild();
    HandleCreated += (s, e) => {
      if (!Full) { TaskbarCtl.RestoreWindows(); return; }   // Overlay also repairs a crashed Full session
      // reserve the bottom strip BEFORE the tray starts: once OPS's own tray window exists, Windows sends app-bar requests to it
      TaskbarCtl.Enter(this); Place(); OpsTray.Start(); OpsTray.Changed += () => { try { BeginInvoke((Action)Invalidate); } catch { } };
    };
    MouseDown += (s, e) => { foreach (var th in trayHits) if (th.Key.Contains(e.Location)) { OpsTray.Down(th.Value, e.Button, RectangleToScreen(th.Key)); return; } };   // Overlay also repairs a crashed Full session
  }
  public static bool Full { get { return (App.S.TaskbarMode ?? "").ToLowerInvariant() == "full"; } }
  public void ShowMenuAt(Point screen) { menu.Show(screen); }
  // right-click on any bar clock: 12/24-hour, Windows date & time settings, and the (now clearly named) tray peek
  public static ContextMenuStrip ClockMenu(Action changed) {
    var m = new ContextMenuStrip { BackColor = Th.Panel, ForeColor = Th.Text, Font = Th.F(9.5f), Renderer = new ToolStripProfessionalRenderer(new BarMenuColors()) };
    var f = App.S.ClockFormat ?? "auto";
    foreach (var o in new[] { new[] { "12", "12-hour clock (3:45 PM)" }, new[] { "24", "24-hour clock (15:45)" }, new[] { "auto", "Match Windows" } }) {
      var v = o[0]; var it = new ToolStripMenuItem(o[1]) { Checked = f == v, ForeColor = Th.Text };
      it.Click += (s, e) => { App.S.ClockFormat = v; App.S.Save(); if (changed != null) changed(); MultiBar.RepaintAll(); }; m.Items.Add(it);
    }
    m.Items.Add(new ToolStripSeparator());
    m.Items.Add(new ToolStripMenuItem("Date && time settings (set the time, time zone)…", null, (s, e) => App.OpenUrl("ms-settings:dateandtime")) { ForeColor = Th.Text });
    if (Full) m.Items.Add(new ToolStripMenuItem("Show Windows' tray for a moment", null, (s, e) => TaskbarCtl.Peek()) { ForeColor = Th.Text });
    return m;
  }   // the other monitors' bars use the same menu
  Rectangle trayBtnR, clockR, qsR, moreR; string lastClock = "";
  List<KeyValuePair<Rectangle, ManagedShell.WindowsTray.NotifyIcon>> trayHits = new List<KeyValuePair<Rectangle, ManagedShell.WindowsTray.NotifyIcon>>();
  ManagedShell.WindowsTray.NotifyIcon trayHover; List<ManagedShell.WindowsTray.NotifyIcon> trayMore = new List<ManagedShell.WindowsTray.NotifyIcon>();
  System.Threading.Timer trayTimer; Layer trayFrame;
  void FrameTray() {   // click-through lines around the Windows tray so bar + tray read as one strip
    if (trayFrame == null) { trayFrame = new Layer { ClickThrough = true }; trayFrame.Draw = g => {
      int W = trayFrame.Width, H = trayFrame.Height;
      using (var p = new Pen(Th.Line)) { g.DrawLine(p, 0, 0, W - 1, 0); g.DrawLine(p, 0, H - 1, W - 1, H - 1); g.DrawLine(p, W - 1, 0, W - 1, H - 1); }
      using (var p = new Pen(Th.AmberDim, 1.5f)) { int c = 6; g.DrawLines(p, new[] { new Point(W - 1 - c, 0), new Point(W - 1, 0), new Point(W - 1, c) }); g.DrawLines(p, new[] { new Point(W - 1 - c, H - 1), new Point(W - 1, H - 1), new Point(W - 1, H - 1 - c) }); }
      using (var p = new Pen(Color.FromArgb(10, 255, 255, 255))) for (int y = 2; y < H - 1; y += 3) g.DrawLine(p, 0, y, W - 2, y); }; }
    if (!Visible || Tray.Width <= 0 || Full) { if (trayFrame.Visible) trayFrame.Hide(); return; }
    var r = new Rectangle(Right, Top, Math.Max(20, Tray.Right + 12 - Right), Height);
    if (!trayFrame.Visible) trayFrame.Show();
    if (trayFrame.Bounds != r) { trayFrame.Bounds = r; trayFrame.Render(); }
    SetWindowPos(trayFrame.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x2 | 0x1 | 0x10);
  }
  public static string HotkeyText = "none";
  protected override void OnHandleCreated(EventArgs e) {
    base.OnHandleCreated(e);
    uint mods, vk; string want = App.S.Hotkey;
    if (ParseHotkey(want, out mods, out vk) && RegisterHotKey(Handle, 1, mods | 0x4000, vk)) HotkeyText = want;
    else if (RegisterHotKey(Handle, 1, 0x1 | 0x2 | 0x4000, 0x4F)) HotkeyText = "Ctrl+Alt+O";
    else if (RegisterHotKey(Handle, 1, 0x8 | 0x1 | 0x4000, 0x4F)) HotkeyText = "Win+Alt+O";
    try { File.AppendAllText(Path.Combine(App.Dir, "ops-console.log"), DateTime.Now.ToString("s") + " hotkey: " + HotkeyText + "\r\n"); } catch {}
    shellMsg = RegisterWindowMessage("SHELLHOOK"); RegisterShellHookWindow(Handle);   // window created/activated/flashing events
  }
  // "Ctrl+Alt+O", "Win+Shift+Space", ... -> RegisterHotKey modifiers + virtual key
  public static bool ParseHotkey(string s, out uint mods, out uint vk) {
    mods = 0; vk = 0; if (string.IsNullOrWhiteSpace(s)) return false;
    foreach (var part in s.Split('+')) {
      var p = part.Trim().ToLowerInvariant();
      if (p == "ctrl" || p == "control") mods |= 0x2; else if (p == "alt") mods |= 0x1; else if (p == "shift") mods |= 0x4; else if (p == "win") mods |= 0x8;
      else { Keys k; if (!Enum.TryParse(part.Trim(), true, out k)) return false; vk = (uint)k; }
    }
    return vk != 0 && mods != 0;
  }
  protected override void WndProc(ref Message m) {
    if (App.IgnoreCloseApp(ref m)) return;
    if (m.Msg == 0x0312) App.HubForm.Toggle();
    else if (shellMsg != 0 && m.Msg == (int)shellMsg) { int code = m.WParam.ToInt32(); if (code == 0x8006) Tasks.Flash(m.LParam); Tasks.Refresh(Handle); Invalidate(); }
    base.WndProc(ref m);
  }
  void Seg(string t, Color c) { segs.Add(new KeyValuePair<string, Color>(t, c)); }
  void Rebuild() {
    segs.Clear(); var o = App.St.Ops; var loc = App.St.Local;
    if (o == null || (DateTime.Now - App.St.OpsAt).TotalSeconds > 90) Seg(App.S.HasFeed ? App.S.FeedLabel.ToUpperInvariant() + " ?" : "STATS ?", Th.Bad);
    else {
      var h = State.D(o, "host"); Seg((App.S.HasFeed ? "SRV " : "CPU ") + Math.Max(0, State.I(h, "cpu")) + "% " + (App.S.HasFeed ? "" : "MEM ") + State.I(h, "mem") + "%", State.I(h, "cpu") > 85 ? Th.Bad : Th.Text);
      if (App.Has("kuma")) { var k = State.D(o, "kuma"); int up = State.I(k, "up"), tot = State.I(k, "total"); Seg("SVC " + (tot < 0 ? "?" : up + "/" + tot), up == tot && tot > 0 ? Th.Text : Th.Bad); }
      if (App.Has("mc")) { var mc = State.D(o, "mc"); int players = 0, awake = 0; foreach (var s in State.L(mc, "servers")) { players += State.I(s, "online", 0); if (State.S(s, "state") == "online") awake++; }
        if (!(State.V(mc, "relay") is bool) || !(bool)State.V(mc, "relay")) Seg("RELAY ✕", Th.Bad);
        Seg("MC " + (players > 0 ? players + " ON" : awake > 0 ? awake + " UP" : "zzz"), players > 0 ? Th.Amber : Th.Text); }
      if (App.Has("backup")) { var b = State.D(o, "backup"); var age = State.V(b, "age_h"); if (age == null || Convert.ToDouble(age) > 30) Seg("BKP !", Th.Bad); }
      var r = State.D(o, "routine"); var left = State.L(r, "left"); int od = 0; foreach (var x in left) if (State.V(x, "overdue") is bool && (bool)State.V(x, "overdue")) od++;
      if (left.Count > 0) Seg("TODO " + left.Count + (od > 0 ? " !" : ""), od > 0 ? Th.Bad : Th.Text);
    }
    if (loc != null) { int bat = State.I(loc, "battery"); Seg(bat >= 0 ? "HS " + bat + "%" : "HS OFF", bat >= 0 && bat < 20 ? Th.Bad : Th.Text);
      Seg("MIC " + (State.S(loc, "mic") == "headset" ? "BOOM" : "DESK"), Th.Text); Seg("SND " + (State.S(loc, "audio") == "speakers" ? "SPK" : "HS"), Th.Text); }
    Place(); Invalidate();
  }
  void Place() {
    if (Full && TaskbarCtl.Active) { var rr = TaskbarCtl.ReserveBottom(44); Bounds = rr; Invalidate(); return; }   // whole bottom edge, space reserved like a taskbar
    var b = Screen.PrimaryScreen.Bounds; var wa = Screen.PrimaryScreen.WorkingArea; int band = b.Bottom - wa.Bottom; if (band < 30) band = 48;
    int cx = b.Left + b.Width / 2, x0 = cx - StripHalf;
    int right = Tray.Width > 0 && Tray.Left > x0 + 400 ? Tray.Left : cx + StripHalf - 220;   // butt up against the tray
    int h = Math.Max(30, band - 8);
    Bounds = new Rectangle(x0, b.Bottom - band + (band - h) / 2, right - x0, h);
    Invalidate();
  }
  public bool FullScreenNow() { return FullScreenApp(); }
  bool FullScreenApp() {
    var h = GetForegroundWindow(); if (h == IntPtr.Zero || h == Handle || (App.HubForm.Active && h == App.HubForm.Handle)) return false;
    var sb = new System.Text.StringBuilder(64); GetClassName(h, sb, 64); var c = sb.ToString();
    if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;
    RECT r; if (!GetWindowRect(h, out r)) return false;
    var b = Screen.PrimaryScreen.Bounds; return r.L <= b.Left && r.T <= b.Top && r.R >= b.Right && r.B >= b.Bottom;
  }
  void Tick() {
    TaskbarCtl.Tick();
    bool show = DateTime.Now >= hiddenUntil && !FullScreenApp() && !TaskbarCtl.Peeking;   // during a tray peek Windows' own taskbar has the bottom edge
    if (Full) { var ck = App.ClockText(DateTime.Now); if (ck != lastClock) { lastClock = ck; Invalidate(); } }
    if (show && !Visible) { Show(); Place(); } else if (!show && Visible && !App.HubForm.Active) Hide();
    if (show && Visible) SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x2 | 0x1 | 0x10);   // stay above the (invisible, full-width) taskbar window
    FrameTray();
  }
  void ShowTrayMore() {   // icons that don't fit: a menu (left-click forwards a normal click to the app)
    var m = new ContextMenuStrip { BackColor = Th.Panel, ForeColor = Th.Text, Font = Th.F(9.5f) };
    foreach (var n in trayMore) { var nn = n; var it = m.Items.Add(string.IsNullOrEmpty(n.Title) ? "(tray icon)" : n.Title.Split('\n')[0], OpsTray.Image(n), (s, e) => { var r = new Rectangle(Cursor.Position, new Size(16, 16)); OpsTray.Down(nn, MouseButtons.Left, r); OpsTray.Up(nn, MouseButtons.Left, r); }); }
    m.Show(this, new Point(moreR.Left, 0), ToolStripDropDownDirection.AboveLeft);
  }
  void OnMove(object s, MouseEventArgs e) {
    if (Full) {
      ManagedShell.WindowsTray.NotifyIcon over = null; Rectangle ov = Rectangle.Empty;
      foreach (var t in trayHits) if (t.Key.Contains(e.Location)) { over = t.Value; ov = t.Key; }
      if (over != trayHover) { if (trayHover != null) OpsTray.Leave(trayHover); trayHover = over; if (over != null) { OpsTray.Enter(over, RectangleToScreen(ov)); tip.SetToolTip(this, over.Title); } else tip.SetToolTip(this, ""); }
      else if (over != null) OpsTray.Move(over);
    }
    IntPtr h = IntPtr.Zero; foreach (var t in taskHits) if (t.Key.Contains(e.Location)) h = t.Value;
    if (h != hover) { hover = h; Invalidate(); string tt = h != IntPtr.Zero ? Tasks.Title(h) : startR.Contains(e.Location) ? "OPS console (" + HotkeyText + ")" : null; if (tt != tipText) { tipText = tt; tip.SetToolTip(this, tt); } }
  }
  IntPtr downTask;
  void OnUp(object s, MouseEventArgs e) {
    if (Full) {
      foreach (var t in trayHits) if (t.Key.Contains(e.Location)) { OpsTray.Up(t.Value, e.Button, RectangleToScreen(t.Key)); return; }
      if (clockR.Contains(e.Location)) { if (e.Button == MouseButtons.Right) ClockMenu(() => Invalidate()).Show(Cursor.Position); else TaskbarCtl.WinKey(0x4E); return; }   // Win+N: calendar + notifications; right-click = clock menu (used to peek Windows' taskbar, which looked like OPS had closed)
      if (qsR.Contains(e.Location)) { TaskbarCtl.WinKey(0x41); return; }                                                                  // Win+A: Quick Settings
      if (moreR.Contains(e.Location)) { ShowTrayMore(); return; }
      if (trayBtnR.Contains(e.Location)) { TaskbarCtl.Peek(); return; }   // fallback when OPS's own tray couldn't start
    }
    if (startR.Contains(e.Location)) { if (e.Button == MouseButtons.Right) menu.Show(this, e.Location); else if ((DateTime.Now - App.HubForm.LastHidden).TotalMilliseconds > 350) App.HubForm.OpenStart(); return; }
    foreach (var t in taskHits) if (t.Key.Contains(e.Location)) {
      if (e.Button == MouseButtons.Right) { TaskMenus.ForWindow(t.Value, this, e.Location); }
      else if (e.Button == MouseButtons.Middle) Tasks.Close(t.Value);
      else if (downTask != t.Value) Tasks.Activate(t.Value, false);   // normally already done on press; clicking the app in front doesn't minimise it (user, 2026-11-26) — Minimise is in the right-click menu
      downTask = IntPtr.Zero;
      Invalidate(); return;
    }
    if (e.Button == MouseButtons.Right) menu.Show(this, e.Location);
  }
  protected override void OnPaint(PaintEventArgs e) {
    var g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    int W = Width, H = Height;
    using (var p = new Pen(Th.Line)) { g.DrawLine(p, 0, 0, W, 0); g.DrawLine(p, 0, H - 1, W, H - 1); g.DrawLine(p, 0, 0, 0, H - 1); if (Full) g.DrawLine(p, W - 1, 0, W - 1, H - 1); }   // overlay: open on the right, it continues into the tray
    using (var p = new Pen(Th.AmberDim, 1.5f)) { int c = 6; g.DrawLines(p, new[] { new Point(0, c), new Point(0, 0), new Point(c, 0) }); g.DrawLines(p, new[] { new Point(0, H - 1 - c), new Point(0, H - 1), new Point(c, H - 1) }); }
    using (var p = new Pen(Color.FromArgb(14, 255, 255, 255))) for (int y = 2; y < H - 1; y += 3) g.DrawLine(p, 1, y, W - 1, y);
    // start button
    startR = new Rectangle(6, 5, 86, H - 10); bool sh = startR.Contains(PointToClient(Cursor.Position)) || App.HubForm.Active;
    using (var b = new SolidBrush(sh ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(18, 255, 255, 255))) g.FillRectangle(b, startR);
    using (var p = new Pen(Th.Line)) g.DrawRectangle(p, startR);
    using (var b = new SolidBrush(Th.Amber)) g.FillRectangle(b, startR.Left + 10, H / 2 - 4, 8, 8);
    Term.Text(g, "OPS", fontB, Th.Amber, startR.Left + 26, H / 2 - 9);
    // status readouts on the right
    int rightEdge = W;
    if (Full) {   // Windows' taskbar is hidden: own clock + a TRAY button that peeks it
      var now = DateTime.Now; string tm = App.ClockText(now), dt = now.ToString("ddd dd MMM").ToUpper();
      int cw = (int)Math.Max(g.MeasureString(tm, fontB).Width, g.MeasureString(dt, fontT).Width) + 16;
      clockR = new Rectangle(W - cw - 8, 4, cw, H - 8);
      Term.Text(g, tm, fontB, Th.Amber, clockR.Left + 8, H / 2 - 16); Term.Text(g, dt, fontT, Th.Muted, clockR.Left + 8, H / 2 + 1);
      var mouseC = PointToClient(Cursor.Position);
      // quick settings button (Wi-Fi / volume / battery live there on Windows 11)
      qsR = new Rectangle(clockR.Left - 40, 6, 32, H - 12);
      if (qsR.Contains(mouseC)) using (var b = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillRectangle(b, qsR);
      using (var p = new Pen(Th.Text, 1.6f)) {   // little "signal + speaker" glyph
        int gx = qsR.Left + 7, gy = H / 2 + 5;
        for (int i = 0; i < 3; i++) g.DrawLine(p, gx + i * 4, gy, gx + i * 4, gy - 4 - i * 3);
        g.DrawRectangle(p, gx + 13, gy - 7, 3, 5); g.DrawLines(p, new[] { new Point(gx + 16, gy - 7), new Point(gx + 19, gy - 10), new Point(gx + 19, gy + 1), new Point(gx + 16, gy - 2) });
      }
      int trayRight = qsR.Left - 6; trayHits.Clear(); trayMore.Clear(); moreR = Rectangle.Empty; trayBtnR = Rectangle.Empty;
      if (OpsTray.Running) {
        var icons = OpsTray.Icons(); int pitch = 28, maxN = Math.Max(1, Math.Min(14, (W / 3) / pitch));
        int n = Math.Min(icons.Count, icons.Count > maxN ? maxN - 1 : maxN);
        if (icons.Count > n) {   // overflow chevron
          moreR = new Rectangle(trayRight - 24, 8, 22, H - 16); trayRight = moreR.Left - 2;
          if (moreR.Contains(mouseC)) using (var b = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillRectangle(b, moreR);
          Term.Text(g, "^", fontB, Th.Text, moreR.Left + 6, H / 2 - 9);
          for (int i = n; i < icons.Count; i++) trayMore.Add(icons[i]);
        }
        for (int i = n - 1; i >= 0; i--) {
          var r = new Rectangle(trayRight - pitch, 6, pitch - 2, H - 12); trayRight = r.Left;
          if (r.Contains(mouseC)) using (var b = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillRectangle(b, r);
          var img = OpsTray.Image(icons[i]); if (img != null) g.DrawImage(img, new Rectangle(r.Left + (r.Width - 16) / 2, H / 2 - 8, 16, 16));
          trayHits.Add(new KeyValuePair<Rectangle, ManagedShell.WindowsTray.NotifyIcon>(r, icons[i]));
        }
      } else {   // fallback: peek Windows' own tray
        trayBtnR = new Rectangle(trayRight - 70, 6, 70, H - 12);
        using (var p = new Pen(Th.Line)) g.DrawRectangle(p, trayBtnR); Term.Text(g, "▲ TRAY", fontT, Th.Text, trayBtnR.Left + 11, H / 2 - 8); trayRight = trayBtnR.Left;
      }
      using (var p = new Pen(Th.Line)) g.DrawLine(p, trayRight - 8, 8, trayRight - 8, H - 8);
      rightEdge = trayRight - 12;
    }
    int sw = 0; foreach (var sg in segs) sw += (int)g.MeasureString(sg.Key, font).Width + 22;
    int sx = rightEdge - sw - 8, x = sx;
    for (int i = 0; i < segs.Count; i++) {
      using (var br = new SolidBrush(segs[i].Value)) g.DrawString(segs[i].Key, font, br, x, H / 2 - 8);
      x += (int)g.MeasureString(segs[i].Key, font).Width + 2; if (i < segs.Count - 1) { using (var br = new SolidBrush(Th.Line)) g.DrawString("//", font, br, x, H / 2 - 8); x += 20; }
    }
    using (var p = new Pen(Th.Line)) g.DrawLine(p, sx - 14, 8, sx - 14, H - 8);
    // open apps
    taskHits.Clear(); var list = Tasks.List.FindAll(t => MultiBar.OnMain(t.Hwnd)); int tx = startR.Right + 12, avail = sx - 24 - tx; if (list.Count == 0) return;
    int bw = Math.Min(200, Math.Max(40, avail / list.Count - 4)); bool labels = bw >= 90; var fg = GetForegroundWindow();
    foreach (var t in list) {
      if (tx + bw > sx - 24) break;
      var r = new Rectangle(tx, 4, bw, H - 8); bool act = t.Hwnd == fg, hov = t.Hwnd == hover, fl = t.Flashing && !act;
      if (act || hov || fl) using (var b = new SolidBrush(fl ? Color.FromArgb(((int)(DateTime.Now.TimeOfDay.TotalMilliseconds / 500) % 2 == 0) ? 90 : 40, 255, 255, 255) : Color.FromArgb(act ? 34 : 22, 255, 255, 255))) g.FillRectangle(b, r);
      if (act) using (var b = new SolidBrush(Th.Amber)) g.FillRectangle(b, r.Left + 4, r.Bottom - 2, r.Width - 8, 2);
      else using (var b = new SolidBrush(Th.Line)) g.FillRectangle(b, r.Left + 10, r.Bottom - 2, r.Width - 20, 1);
      if (t.Icon != null) g.DrawImage(t.Icon, new Rectangle(r.Left + 8, H / 2 - 10, 20, 20));
      else { using (var b = new SolidBrush(Th.Line)) g.FillRectangle(b, r.Left + 8, H / 2 - 10, 20, 20); Term.Text(g, (t.Title.Length > 0 ? t.Title.Substring(0, 1) : "?").ToUpper(), fontT, Th.Text, r.Left + 13, H / 2 - 8); }
      if (labels) Term.Text(g, Term.Cut(t.Title, Math.Max(4, (bw - 40) / 7)), fontT, act ? Th.Amber : Th.Text, r.Left + 34, H / 2 - 8);
      taskHits.Add(new KeyValuePair<Rectangle, IntPtr>(r, t.Hwnd)); tx += bw + 4;
    }
  }
}



// ------------------------------------------------------------------ Wave Link early start (2026-11-22)
// Wave Link's own startup entry waits in Windows' startup-app queue (~15 s after sign-in). OPS starts first, so it activates
// Wave Link itself right away (Wave Link's startup task is disabled) and hides the window that a normal launch shows.
[ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IApplicationActivationManager { [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId, [MarshalAs(UnmanagedType.LPWStr)] string args, int options, out uint pid); }
[ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")] class ApplicationActivationManagerCo { }
public static class WaveLinkStarter {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  public static void StartIfNeeded() {
    if (System.Diagnostics.Process.GetProcessesByName("Elgato.WaveLink").Length > 0) return;   // already running (normal case after a restart of OPS)
    var t = new Thread(() => {
      uint pid = 0;
      try { var am = (IApplicationActivationManager)new ApplicationActivationManagerCo(); int hr = am.ActivateApplication("Elgato.WaveLink_g54w8ztgkx496!App", "", 2 | 4, out pid); App.Diag("wave link early start: hr=0x" + hr.ToString("x") + " pid=" + pid); }
      catch (Exception e) { App.Diag("wave link early start failed: " + e.Message); return; }
      // hide its main window for the first 45 s (a normal launch opens it; the startup-task launch would have stayed in the tray)
      var until = DateTime.Now.AddSeconds(45); int hidden = 0;
      while (DateTime.Now < until) {
        var pids = new List<int>(); foreach (var p in System.Diagnostics.Process.GetProcessesByName("Elgato.WaveLink")) pids.Add(p.Id);
        EnumWindows((h, l) => { int wp; GetWindowThreadProcessId(h, out wp); if (pids.Contains(wp) && IsWindowVisible(h)) { var sb = new System.Text.StringBuilder(128); GetWindowText(h, sb, 128);
          if (sb.Length > 0) { ShowWindow(h, 0); hidden++; App.Diag("wave link window hidden: " + sb); } } return true; }, IntPtr.Zero);
        if (hidden > 0 && DateTime.Now > until.AddSeconds(-35)) break;
        Thread.Sleep(150);
      }
    }); t.IsBackground = true; t.SetApartmentState(ApartmentState.STA); t.Start();
  }
}


// ------------------------------------------------------------------ header scan line (2026-11-22)
// Its own tiny click-through layered window on its own thread at ~120 fps, so nothing on the UI thread (deck redraws,
// web view, data refresh) can make it stutter.
public static class ScanLine {
  [DllImport("winmm.dll")] static extern int timeBeginPeriod(int ms);
  public static volatile bool Active; public static Rectangle Track; public static volatile byte Alpha;   // Track = header bottom line, screen coords
  static Thread t;
  public static void Start() {
    if (t != null) return;
    t = new Thread(() => {
      timeBeginPeriod(1);
      var f = new Layer { ClickThrough = true, Width = 140, Height = 3 };
      f.Draw = g => { using (var b = new LinearGradientBrush(new Rectangle(0, 0, 140, 3), Color.FromArgb(0, Th.Amber), Th.Amber, 0f)) { var cb = new ColorBlend(3); cb.Colors = new[] { Color.FromArgb(0, Th.Amber), Th.Amber, Color.FromArgb(0, Th.Amber) }; cb.Positions = new[] { 0f, 0.6f, 1f }; b.InterpolationColors = cb; g.FillRectangle(b, 0, 0, 140, 3); } };
      f.Show(); f.Location = new Point(-32000, -32000); f.Render();
      var sw = System.Diagnostics.Stopwatch.StartNew(); bool shown = false;
      while (true) {
        Application.DoEvents();
        var tr = Track;
        if (Active && tr.Width > 200) {
          double speed = 420;   // px per second
          int span = tr.Width - 140, x = tr.Left + (int)((sw.Elapsed.TotalSeconds * speed) % span);
          f.Alpha = Alpha; f.Location = new Point(x, tr.Top - 1); f.Present(); shown = true;
          Thread.Sleep(8);
        } else { if (shown) { f.Alpha = 0; f.Location = new Point(-32000, -32000); f.Present(); shown = false; } Thread.Sleep(50); }
      }
    }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
    t.SetApartmentState(ApartmentState.STA); t.Start();
  }
}

// ------------------------------------------------------------------ Windows key -> OPS launcher (2026-11-22)
// A lone tap of Win opens the launcher; Win+anything still works (Windows sees the combo); Ctrl+Esc still opens the real Start menu.
// To stop Windows' Start menu on a lone tap we inject a harmless unassigned key (0xE8) before the Win key-up, like PowerToys does.
public static class WinKey {
  delegate IntPtr LLProc(int code, IntPtr w, IntPtr l);
  [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, LLProc fn, IntPtr mod, uint tid);
  [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int c, IntPtr w, IntPtr l);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
  [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
  [StructLayout(LayoutKind.Sequential)] struct KBD { public uint vk, scan, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
  [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public KEYBDINPUT ki; public long pad1; }
  static LLProc keep; static IntPtr hook; static bool winDown, other; static readonly IntPtr Tag = new IntPtr(0x0F5C);
  public static Func<bool> Suppressed;
  [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
  public static bool ExclusiveFullScreen() { int st; return SHQueryUserNotificationState(out st) == 0 && st == 3; }   /* QUNS_RUNNING_D3D_FULL_SCREEN */
  public static volatile int DiagKeys;   // >0: log where the next real keystrokes go (set when a docked window opens; key values are not logged)
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  [StructLayout(LayoutKind.Sequential)] struct GTI { public int cbSize, flags; public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret; public int l, t, r, b; }
  [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint tid, ref GTI g);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  static string Probe() {
    var fg = GetForegroundWindow(); var sb = new System.Text.StringBuilder(80); GetWindowText(fg, sb, 80); int pid; uint tid = GetWindowThreadProcessId(fg, out pid);
    var g = new GTI(); g.cbSize = Marshal.SizeOf(typeof(GTI)); GetGUIThreadInfo(tid, ref g);
    string fe = "?"; try { var c = System.Windows.Automation.AutomationElement.FocusedElement.Current; fe = c.ClassName + " / " + c.Name; } catch { }
    return "fg='" + sb + "' (shown=" + (fg == Docker.Shown) + ") focusHwnd=" + g.hwndFocus + " active=" + g.hwndActive + " element=" + fe;
  }
  static void Log(string m) { try { File.AppendAllText(Path.Combine(App.Dir, "ops-console.log"), DateTime.Now.ToString("s") + " " + m + "\r\n"); } catch { } }   // true = leave the key alone (full-screen app)
  [DllImport("user32.dll")] static extern int GetMessage(out MSGX m, IntPtr h, uint a, uint b);
  [StructLayout(LayoutKind.Sequential)] struct MSGX { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
  public static void Start() {
    var t = new Thread(() => { keep = Proc; hook = SetWindowsHookEx(13, keep, GetModuleHandle(null), 0); Log("winkey hook " + hook + " err " + Marshal.GetLastWin32Error()); MSGX m; while (GetMessage(out m, IntPtr.Zero, 0, 0) > 0) { } });
    t.IsBackground = true; t.Priority = ThreadPriority.Highest; t.Start();   // own thread: always answers Windows within its hook timeout
  }
  static void Tap(ushort vk) {
    var a = new INPUT[2]; a[0].type = 1; a[0].ki.wVk = vk; a[0].ki.dwExtraInfo = Tag; a[1].type = 1; a[1].ki.wVk = vk; a[1].ki.dwFlags = 2; a[1].ki.dwExtraInfo = Tag;
    SendInput(2, a, Marshal.SizeOf(typeof(INPUT)));
  }
  static IntPtr Proc(int code, IntPtr w, IntPtr l) {
    if (code >= 0) {
      var k = (KBD)Marshal.PtrToStructure(l, typeof(KBD)); int msg = w.ToInt32(); bool down = msg == 0x100 || msg == 0x104, up = msg == 0x101 || msg == 0x105;
      if (k.extra == Tag) return CallNextHookEx(hook, code, w, l);
      if (down && DiagKeys > 0 && (k.flags & 0x10) == 0) { DiagKeys--; ThreadPool.QueueUserWorkItem(_ => App.Diag("dock keytest: " + Probe())); }
      bool isWin = k.vk == 0x5B || k.vk == 0x5C;
      if (isWin && down) { if (!winDown) { winDown = true; other = false; } }
      else if (!isWin && down && winDown) other = true;   // a Win+X shortcut: leave it to Windows
      else if (isWin && up && winDown) {
        winDown = false;
        bool sup = false; try { sup = Suppressed != null && Suppressed(); } catch (Exception ex) { Log("winkey suppressed-check failed: " + ex.Message); }
        if (!other && !sup) {
          Tap(0xE8);   // Windows now treats it as a combo and won't open its Start menu
          try { App.Bar.BeginInvoke((Action)(() => App.HubForm.OpenStart())); } catch { }
        }
      }
    }
    return CallNextHookEx(hook, code, w, l);
  }
}

// open top-level windows, like the taskbar shows them
public class TaskItem { public IntPtr Hwnd; public string Title; public volatile Bitmap Icon; public bool Flashing; public long Order; public volatile bool IconPending; public DateTime IconTried; }
public static class Tasks {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint c);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
  [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, IntPtr l, uint f, uint t, out IntPtr r);
  [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] static extern IntPtr GetClassLongPtr(IntPtr h, int i);
  [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
  [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
  [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr h, bool altTab);
  public static List<TaskItem> List = new List<TaskItem>();
  static Dictionary<IntPtr, TaskItem> known = new Dictionary<IntPtr, TaskItem>(); static long order; static int self = System.Diagnostics.Process.GetCurrentProcess().Id;
  static string Cls(IntPtr h) { var sb = new System.Text.StringBuilder(128); GetClassName(h, sb, 128); return sb.ToString(); }
  public static string Title(IntPtr h) { var sb = new System.Text.StringBuilder(256); GetWindowText(h, sb, 256); return sb.ToString(); }
  static bool Eligible(IntPtr h) {
    if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) return false;   // owned windows (dialogs) aren't taskbar items
    int ex = GetWindowLong(h, -20); if ((ex & 0x80) != 0 && (ex & 0x40000) == 0) return false;   // tool windows
    int cloaked; if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return false;   // hidden UWP frames / other desktops
    int pid; GetWindowThreadProcessId(h, out pid); if (pid == self) return false;
    var c = Cls(h); if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") return false;
    if (Docker.IsPinned(h)) return false;
    return Title(h).Length > 0;
  }
  public static bool Refresh(IntPtr _) {
    var seen = new List<IntPtr>(); EnumWindows((h, l) => { if (Eligible(h)) seen.Add(h); return true; }, IntPtr.Zero);
    bool changed = false; var fg = GetForegroundWindow();
    Docker.Tick();
    foreach (var h in new List<IntPtr>(seen)) if (Docker.Procs.Count > 0 && !known.ContainsKey(h)) { var pn = Docker.ProcOf(h); if (pn != null && Docker.Procs.Contains(pn)) { Docker.Pin(h, false); seen.Remove(h); } }
    foreach (var h in seen) { TaskItem t; if (!known.TryGetValue(h, out t)) { t = new TaskItem { Hwnd = h, Order = order++ }; known[h] = t; QueueIcon(t); changed = true; }
      var ti = Title(h); if (ti != t.Title) { t.Title = ti; changed = true; } if (h == fg && t.Flashing) { t.Flashing = false; changed = true; } if (t.Icon == null) QueueIcon(t); }
    foreach (var h in new List<IntPtr>(known.Keys)) if (!seen.Contains(h)) { known.Remove(h); changed = true; }
    if (changed || List.Count != known.Count) { var l = new List<TaskItem>(known.Values); l.Sort((a, b) => a.Order.CompareTo(b.Order)); List = l; return true; }
    if (iconArrived) { iconArrived = false; return true; }
    foreach (var t in List) if (t.Flashing) return true;   // keep the flash animating
    return fg != lastFg && (lastFg = fg) != IntPtr.Zero;
  }
  static IntPtr lastFg;
  public static void Flash(IntPtr h) { TaskItem t; if (known.TryGetValue(h, out t) && h != GetForegroundWindow()) t.Flashing = true; }
  // Icons are fetched on a pool thread: asking a busy/hung app for its icon (WM_GETICON, up to 3 x 100 ms) used to freeze the
  // bar's UI thread, so clicks on the taskbar buttons waited (2026-11-26). An app without an icon is asked again at most every 10 s.
  static volatile bool iconArrived;
  static void QueueIcon(TaskItem t) {
    if (t.Icon != null || t.IconPending || (DateTime.Now - t.IconTried).TotalSeconds < 10) return;
    t.IconPending = true; t.IconTried = DateTime.Now;
    System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { var b = IconFor(t.Hwnd); if (b != null) { t.Icon = b; iconArrived = true; } } finally { t.IconTried = DateTime.Now; t.IconPending = false; } });
  }
  static Bitmap IconFor(IntPtr h) {
    try {
      IntPtr r, ic = IntPtr.Zero;
      foreach (var k in new[] { 2, 0, 1 }) { SendMessageTimeout(h, 0x7F, new IntPtr(k), IntPtr.Zero, 2, 100, out r); if (r != IntPtr.Zero) { ic = r; break; } }
      if (ic == IntPtr.Zero) ic = GetClassLongPtr(h, -34); if (ic == IntPtr.Zero) ic = GetClassLongPtr(h, -14);
      if (ic != IntPtr.Zero) return Icon.FromHandle(ic).ToBitmap();
      int pid; GetWindowThreadProcessId(h, out pid); var exe = System.Diagnostics.Process.GetProcessById(pid).MainModule.FileName;
      var ico = Icon.ExtractAssociatedIcon(exe); return ico != null ? ico.ToBitmap() : null;
    } catch { return null; }
  }
  static IntPtr lastActivated; static DateTime lastActivatedAt;
  public static void Activate(IntPtr h, bool toggle) {
    // click the app that's really in front = minimise (like the taskbar); "in front" = foreground AND we raised it last / it isn't minimised
    if (toggle && h == GetForegroundWindow() && !IsIconic(h) && lastActivated == h && (DateTime.Now - lastActivatedAt).TotalSeconds > 0.4) { ShowWindow(h, 6); lastActivated = IntPtr.Zero; return; }
    // ONE restore only: SW_RESTORE brings back the previous maximised/snapped size; a second restore would un-snap it to the tiny normal size
    if (IsIconic(h)) ShowWindow(h, 9);
    if (IsIconic(h)) PostMessage(h, 0x0112, new IntPtr(0xF120), IntPtr.Zero);   // still minimised (some apps ignore SW_RESTORE from another process): WM_SYSCOMMAND SC_RESTORE
    Rescue(h);
    // Direct switch (user wanted faster than the Alt+Tab path, 2026-11-26): we just got the click, so Windows lets us set the foreground.
    // (Not SwitchToThisWindow(h, false): it sends the previously active window to the BOTTOM, so the window behind it popped up.)
    SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x4000);   // to the top WITHOUT waiting for the app (BringWindowToTop waits; a busy Termix held the bar ~4 s)
    if (!SetForegroundWindow(h) || GetForegroundWindow() != h) {
      int pid; uint fgThread = GetWindowThreadProcessId(GetForegroundWindow(), out pid), me = GetCurrentThreadId();
      if (fgThread != 0 && fgThread != me) { AttachThreadInput(me, fgThread, true); BringWindowToTop(h); SetForegroundWindow(h); AttachThreadInput(me, fgThread, false); }
    }
    if (GetForegroundWindow() != h) { SwitchToThisWindow(h, true); BringWindowToTop(h); }   // last resort: the Alt+Tab path
    lastActivated = h; lastActivatedAt = DateTime.Now;
  }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Docker.RECTD r);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
  // a window restored somewhere no screen can show (e.g. it was in the dock's parking spot) is moved back onto the main screen
  static void Rescue(IntPtr h) {
    if (IsIconic(h) || Docker.IsPinned(h)) return; Docker.RECTD r; if (!GetWindowRect(h, out r)) return;
    var vis = Rectangle.Intersect(SystemInformation.VirtualScreen, new Rectangle(r.L, r.T, r.R - r.L, r.B - r.T));
    if (vis.Width >= 80 && vis.Height >= 40) return;
    var pa = Screen.PrimaryScreen.WorkingArea; int w = Math.Min(r.R - r.L, pa.Width - 100), hh = Math.Min(r.B - r.T, pa.Height - 100);
    SetWindowPos(h, new IntPtr(-2), pa.Left + (pa.Width - w) / 2, pa.Top + (pa.Height - hh) / 2, w, hh, 0x10);
  }
  public static void Minimise(IntPtr h) { ShowWindow(h, 6); }
  // a click on a taskbar button: the app already in front gets minimised (Settings: ClickMinimizes), anything else comes forward.
  // The bars never take focus (WS_EX_NOACTIVATE), so the foreground window at press time is the app the user was using.
  public static void ClickTask(IntPtr h) {
    if (App.S.ClickMinimizes && h == GetForegroundWindow() && !IsIconic(h)) { ShowWindow(h, 6); return; }
    Activate(h, false);
  }
  public static void Close(IntPtr h) { PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); }
}

// where the Windows system tray is drawn (union of the tray buttons), via UI Automation
public static class TrayProbe {
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string t);
  public static Rectangle Find() {
    try {
      var root = System.Windows.Automation.AutomationElement.FromHandle(FindWindow("Shell_TrayWnd", null));
      var cond = new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.AutomationIdProperty, "SystemTrayIcon");
      var all = root.FindAll(System.Windows.Automation.TreeScope.Descendants, cond); Rectangle u = Rectangle.Empty;
      foreach (System.Windows.Automation.AutomationElement e in all) { var b = e.Current.BoundingRectangle; if (b.IsEmpty || b.Width <= 0) continue;
        var r = new Rectangle((int)b.X, (int)b.Y, (int)b.Width, (int)b.Height); u = u.IsEmpty ? r : Rectangle.Union(u, r); }
      return u;
    } catch { return Rectangle.Empty; }
  }
}

// ------------------------------------------------------------------ the hub panel, CMD\LN-style terminal deck (v2, 2026-11-22)
// Live activity feed: the headset helper's log (mic/sound/headset/calls/announcements) + changes seen in the ops data.
public class FeedRow { public DateTime T; public string Type, Msg; public bool Bad; }
public static class Feed {
  public static List<FeedRow> Rows = new List<FeedRow>();
  public static List<int> Cpu = new List<int>();
  static long logPos = -1; static Dictionary<string, object> prev;
  public static void Add(DateTime t, string type, string msg, bool bad = false) { Rows.Add(new FeedRow { T = t, Type = type, Msg = msg, Bad = bad }); if (Rows.Count > 300) Rows.RemoveAt(0); }
  public static void Start() {
    App.Updated += OnOps;
    var t = new System.Windows.Forms.Timer { Interval = 2000 }; t.Tick += (s, e) => ReadLog(); t.Start(); ReadLog();
  }
  static void ReadLog() {
    if (string.IsNullOrEmpty(App.LocalPath)) { if (logPos < 0) { logPos = 0; Add(DateTime.Now, "SYS", "ops bar online"); } return; }
    try {
      var f = Path.Combine(Path.GetDirectoryName(App.LocalPath), "keepalive.log"); var fi = new FileInfo(f); if (!fi.Exists) return;
      bool first = logPos < 0; if (fi.Length < logPos) logPos = 0;
      using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
        long start = first ? Math.Max(0, fi.Length - 20000) : logPos; fs.Seek(start, SeekOrigin.Begin);
        var text = new StreamReader(fs).ReadToEnd(); logPos = fi.Length;
        var lines = text.Split('\n'); var picked = new List<FeedRow>();
        foreach (var raw in lines) {
          var l = raw.TrimEnd('\r'); if (l.Length < 21 || l[4] != '-' || l[10] != 'T') continue;
          DateTime ts; if (!DateTime.TryParse(l.Substring(0, 19), out ts)) continue;
          var m = l.Substring(20); string ty = null, msg = m; bool bad = false;
          if (m.StartsWith("mic switch: boom down")) { ty = "MIC"; msg = "boom mic live"; }
          else if (m.StartsWith("mic switch: boom up")) { ty = "MIC"; msg = "desk mic live (wave:3)"; }
          else if (m.StartsWith("mute button:")) { ty = "MIC"; msg = m.Substring(13); }
          else if (m.StartsWith("audio -> ")) { ty = "SND"; msg = "output -> " + m.Substring(9); }
          else if (m.StartsWith("announced ")) { ty = "HS"; msg = "headset online, battery " + m.Substring(10); }
          else if (m.StartsWith("headset off")) { ty = "HS"; msg = "headset offline"; }
          else if (m.StartsWith("call started")) { ty = "CALL"; msg = "voice call started"; }
          else if (m.StartsWith("call ended")) { ty = "CALL"; msg = "voice call ended"; }
          else if (m.StartsWith("voice focus reloaded")) { ty = "FX"; msg = "voice focus reloaded"; }
          else if (m.StartsWith("played ")) { ty = "ANN"; msg = "announcement " + m.Substring(7).Replace(".wav", ""); }
          else if (m.StartsWith("bedtime ") && m.Contains("played")) { ty = "BED"; msg = m; }
          else if (m.StartsWith("routine popup")) { ty = "TODO"; msg = m.Substring(15); }
          else if (m.Contains("failed") || m.Contains("FAILED")) { ty = "ERR"; bad = true; }
          if (ty != null) picked.Add(new FeedRow { T = ts, Type = ty, Msg = msg.ToLower(), Bad = bad });
        }
        if (first && picked.Count > 30) picked = picked.GetRange(picked.Count - 30, 30);
        foreach (var r in picked) { Rows.Add(r); } if (Rows.Count > 300) Rows.RemoveRange(0, Rows.Count - 300);
        if (first) Add(DateTime.Now, "SYS", "ops console online");
      }
    } catch {}
  }
  static void OnOps() {
    var o = App.St.Ops; if (o == null) return;
    var h = State.D(o, "host"); int cpu = State.I(h, "cpu"); if (cpu >= 0 && (Cpu.Count == 0 || App.St.OpsAt != lastAt)) { Cpu.Add(cpu); if (Cpu.Count > 120) Cpu.RemoveAt(0); }
    lastAt = App.St.OpsAt;
    if (prev != null && !ReferenceEquals(prev, o)) {
      var pk = State.D(prev, "kuma"); var k = State.D(o, "kuma");
      var was = new HashSet<string>(); foreach (var d in State.L(pk, "down")) was.Add(d.ToString());
      var now = new HashSet<string>(); foreach (var d in State.L(k, "down")) now.Add(d.ToString());
      foreach (var d in now) if (!was.Contains(d)) Add(DateTime.Now, "SVC", d.ToLower() + " is DOWN", true);
      foreach (var d in was) if (!now.Contains(d)) Add(DateTime.Now, "SVC", d.ToLower() + " back up");
      var pmc = new Dictionary<string, object>(); foreach (var s in State.L(State.D(prev, "mc"), "servers")) pmc[State.S(s, "id")] = s;
      foreach (var s in State.L(State.D(o, "mc"), "servers")) {
        object p; if (!pmc.TryGetValue(State.S(s, "id"), out p)) continue;
        string a = State.S(p, "state"), b = State.S(s, "state"), title = (State.S(s, "title") ?? "").ToLower();
        if (a != b) Add(DateTime.Now, "MC", title + " -> " + b);
        var pp = new HashSet<string>(); foreach (var x in State.L(p, "players")) pp.Add(x.ToString());
        var np = new HashSet<string>(); foreach (var x in State.L(s, "players")) np.Add(x.ToString());
        foreach (var x in np) if (!pp.Contains(x)) Add(DateTime.Now, "MC", x + " joined " + title);
        foreach (var x in pp) if (!np.Contains(x)) Add(DateTime.Now, "MC", x + " left " + title);
      }
      bool pr = State.V(State.D(prev, "mc"), "relay") is bool && (bool)State.V(State.D(prev, "mc"), "relay");
      bool nr = State.V(State.D(o, "mc"), "relay") is bool && (bool)State.V(State.D(o, "mc"), "relay");
      if (pr != nr) Add(DateTime.Now, "NET", nr ? "relay link restored" : "relay unreachable", !nr);
    }
    prev = o;
  }
  static DateTime lastAt;
}

public static class Term {   // terminal-pane drawing helpers
  public static Font Tiny = Th.F(7.5f), Small = Th.F(8.5f), Body = Th.F(9f), Head = Th.F(8f, true), Big = Th.F(16f, true);
  public static void Box(Graphics g, Rectangle r, string num, string title, string right = null, bool glass = true) {
    if (glass) { using (var b = new SolidBrush(Color.FromArgb(165, 6, 6, 6))) g.FillRectangle(b, r); using (var p = new Pen(Color.FromArgb(14, 255, 255, 255))) for (int y = r.Top + 2; y < r.Bottom; y += 3) g.DrawLine(p, r.Left + 1, y, r.Right - 1, y); }
    using (var p = new Pen(Th.Line)) g.DrawRectangle(p, r);
    using (var p = new Pen(Th.AmberDim, 1.5f)) { int c = 7;   // brighter corner ticks
      g.DrawLines(p, new[] { new Point(r.Left, r.Top + c), new Point(r.Left, r.Top), new Point(r.Left + c, r.Top) });
      g.DrawLines(p, new[] { new Point(r.Right - c, r.Top), new Point(r.Right, r.Top), new Point(r.Right, r.Top + c) });
      g.DrawLines(p, new[] { new Point(r.Left, r.Bottom - c), new Point(r.Left, r.Bottom), new Point(r.Left + c, r.Bottom) });
      g.DrawLines(p, new[] { new Point(r.Right - c, r.Bottom), new Point(r.Right, r.Bottom), new Point(r.Right, r.Bottom - c) }); }
    string label = num + " // " + title;
    var sz = g.MeasureString(label, Head); var lr = new Rectangle(r.Left + 10, r.Top - 7, (int)sz.Width + 22, 15);
    using (var b = new SolidBrush(Th.Bg)) g.FillRectangle(b, lr);
    using (var b = new SolidBrush(Th.Amber)) g.FillRectangle(b, lr.Left + 4, lr.Top + 4, 7, 7);
    using (var b = new SolidBrush(Th.Text)) g.DrawString(label, Head, b, lr.Left + 14, lr.Top);
    if (right != null) { var rs = g.MeasureString(right, Tiny); var rr = new RectangleF(r.Right - rs.Width - 14, r.Top - 7, rs.Width + 6, 14);
      using (var b = new SolidBrush(Th.Bg)) g.FillRectangle(b, rr); using (var b = new SolidBrush(Th.Muted)) g.DrawString(right, Tiny, b, rr.X + 3, rr.Y); }
  }
  public static void Text(Graphics g, string s, Font f, Color c, float x, float y) { using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y); }
  public static void RText(Graphics g, string s, Font f, Color c, float right, float y) { var w = g.MeasureString(s, f).Width; Text(g, s, f, c, right - w, y); }
  public static string Bar(int pct, int n) { if (pct < 0) return new string('·', n); int k = (int)Math.Round(n * Math.Min(100, pct) / 100.0); return new string('█', k) + new string('░', n - k); }
  public static string Cut(string t, int n) { if (t == null) return ""; return t.Length > n ? t.Substring(0, n - 1) + "…" : t; }
}

// ---- per-pixel-alpha (layered) window: see-through glass panes over the wallpaper. Click-through where alpha = 0.
// Hub zoom (Settings.HubScale): every hub part draws at Zm.Z via a graphics transform and gets mouse positions divided back,
// so all the layout code keeps working in "logical" pixels.
public static class Zm {
  public static float Z = 1f;
  public static MouseEventArgs Scale(MouseEventArgs e) { return Z == 1f ? e : new MouseEventArgs(e.Button, e.Clicks, (int)(e.X / Z), (int)(e.Y / Z), e.Delta); }
  public static int P(float logical) { return (int)Math.Round(logical * Z); }   // logical -> physical pixels
}
public class ZControl : Control {
  protected int LW { get { return (int)Math.Ceiling(Width / Zm.Z); } }
  protected int LH { get { return (int)Math.Ceiling(Height / Zm.Z); } }
  protected Rectangle LClient { get { return new Rectangle(0, 0, LW, LH); } }
  protected static void ZoomG(Graphics g) { if (Zm.Z != 1f) g.ScaleTransform(Zm.Z, Zm.Z); }
  protected Point PhysToScreen(Point logical) { return PointToScreen(new Point(Zm.P(logical.X), Zm.P(logical.Y))); }
  protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(Zm.Scale(e)); }
  protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(Zm.Scale(e)); }
  protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(Zm.Scale(e)); }
  protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(Zm.Scale(e)); }
}

public class Layer : Form {
  [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
  [StructLayout(LayoutKind.Sequential)] struct SZ { public int cx, cy; }
  [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }
  [StructLayout(LayoutKind.Sequential)] struct BMIH { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
  [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, ref SZ size, IntPtr src, ref PT srcPos, int key, ref BLEND b, int flags);
  [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref PT pos, IntPtr size, IntPtr src, IntPtr srcPos, int key, ref BLEND b, int flags);
  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
  [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
  [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
  [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
  [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BMIH bmi, uint usage, out IntPtr bits, IntPtr sec, uint off);
  public Action<Graphics> Draw; public byte Alpha = 255; public bool ClickThrough;
  public float Zoom = 1f;   // hub layers use Zm.Z; draw code sees LW x LH logical pixels
  public int LW { get { return (int)Math.Ceiling(Width / Zoom); } }
  public int LH { get { return (int)Math.Ceiling(Height / Zoom); } }
  MouseEventArgs Zs(MouseEventArgs e) { return Zoom == 1f ? e : new MouseEventArgs(e.Button, e.Clicks, (int)(e.X / Zoom), (int)(e.Y / Zoom), e.Delta); }
  protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(Zs(e)); }
  protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(Zs(e)); }
  protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(Zs(e)); }
  protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(Zs(e)); }
  protected override void WndProc(ref Message m) { if (App.IgnoreCloseApp(ref m)) return; base.WndProc(ref m); }
  IntPtr memDC, hbm, oldBm, bits; Bitmap bmp; Graphics gfx; int bw, bh; bool drawn;
  protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x8 | 0x08000000 | (ClickThrough ? 0x20 : 0); return cp; } }
  protected override bool ShowWithoutActivation { get { return true; } }
  public Layer() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true; }
  void Ensure() {
    if (bmp != null && bw == Width && bh == Height) return;
    Free(); bw = Width; bh = Height;
    var bi = new BMIH { biSize = 40, biWidth = bw, biHeight = -bh, biPlanes = 1, biBitCount = 32 };
    IntPtr sdc = GetDC(IntPtr.Zero); memDC = CreateCompatibleDC(sdc); hbm = CreateDIBSection(sdc, ref bi, 0, out bits, IntPtr.Zero, 0); ReleaseDC(IntPtr.Zero, sdc);
    oldBm = SelectObject(memDC, hbm);
    bmp = new Bitmap(bw, bh, bw * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, bits);   // GDI+ draws premultiplied straight into the DIB
    gfx = Graphics.FromImage(bmp); gfx.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; gfx.SmoothingMode = SmoothingMode.AntiAlias;
  }
  void Free() { if (gfx != null) gfx.Dispose(); if (bmp != null) bmp.Dispose(); if (memDC != IntPtr.Zero) { SelectObject(memDC, oldBm); DeleteObject(hbm); DeleteDC(memDC); } gfx = null; bmp = null; memDC = IntPtr.Zero; drawn = false; }
  // redraw the content (only while open / when something changed)
  public void Render() {
    if (Width <= 0 || Height <= 0 || !IsHandleCreated) return;
    Ensure(); gfx.ResetTransform(); gfx.Clear(Color.Transparent); if (Zoom != 1f) gfx.ScaleTransform(Zoom, Zoom); if (Draw != null) Draw(gfx); gfx.Flush(); drawn = true; Present();
  }
  // push the cached image at the current position/alpha (cheap: used for every animation frame)
  public void Present() {
    if (!drawn || !IsHandleCreated || !Visible) return;
    var pos = new PT { x = Left, y = Top }; var sz = new SZ { cx = bw, cy = bh }; var src = new PT(); var bl = new BLEND { Op = 0, Flags = 0, Alpha = Alpha, Format = 1 };
    UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref sz, memDC, ref src, 0, ref bl, 2);
  }
  protected override void Dispose(bool d) { Free(); base.Dispose(d); }
}

// ---- the hub: a solid viewport window surrounded by glass layers: header, two tilted decks, audio mixer (Windows or Wave Link)
public class Hub : Form {
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint f);
  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
  [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
  [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr h, bool altTab);
  [DllImport("user32.dll")] static extern void keybd_event(byte v, byte s, uint f, UIntPtr e);
  void ForceFront() {
    Activate(); if (GetForegroundWindow() == Handle) return;
    // Windows' foreground lock: a synthetic Alt press lifts it (tagged so our Win-key hook ignores it); Alt-up then lands on us, harmlessly
    keybd_event(0x12, 0, 0, new UIntPtr(0x0F5C)); SetForegroundWindow(Handle); keybd_event(0x12, 0, 2, new UIntPtr(0x0F5C)); Activate();
    if (GetForegroundWindow() == Handle) return;
    int pid; uint fgT = GetWindowThreadProcessId(GetForegroundWindow(), out pid), me = GetCurrentThreadId();
    if (fgT != 0 && fgT != me) { AttachThreadInput(me, fgT, true); SetForegroundWindow(Handle); Activate(); AttachThreadInput(me, fgT, false); }
    if (GetForegroundWindow() != Handle) SwitchToThisWindow(Handle, false);
  }
  IntPtr prevFg;
  protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } }
  protected override bool ShowWithoutActivation { get { return true; } }   // we activate explicitly (ForceFront)
  static readonly Point Parked = new Point(-32000, -32000); System.Windows.Forms.Timer bg, meterT; int fxTick, lastRows; bool decksDirty;
  WebView2 web; Tabs tabs; Panel frame; Launcher launcher; FilesPane files; NotesForm notes; DockPane dockPane; string homarr = App.S.HomeUrl;
  Layer header, left, right, mixL; Deck deckL, deckR; MixerBase mixer;
  System.Windows.Forms.Timer anim, fx, watch; DateTime animStart, shownAt; bool closing, seenActive; int dy; byte alpha;
  public DateTime LastHidden = DateTime.MinValue;
  protected override void WndProc(ref Message m) { if (App.IgnoreCloseApp(ref m)) return; base.WndProc(ref m); }
  Rectangle R; // whole hub area (screen coords, without animation offset)
  // sizes in physical pixels: the design's limits (280..470 etc.) are logical, so they scale with the hub zoom
  static bool ShowL { get { return App.S.ShowLeftDeck; } }    // Settings: side decks can be switched off
  static bool ShowR { get { return App.S.ShowRightDeck; } }
  static int GL { get { return ShowL ? Zm.P(10) : 0; } }      // gap next to a deck (none when it's hidden)
  static int GR { get { return ShowR ? Zm.P(10) : 0; } }
  int SideL { get { return !ShowL ? 0 : Math.Max(Zm.P(280), Math.Min(Zm.P(470), (int)(R.Width * 0.26))); } }   // left deck width
  static bool ShowM { get { return App.S.ShowMixer; } }      // Settings: the audio mixer under the viewport can be switched off
  static int GM { get { return ShowM ? 6 : 0; } }             // gap between viewport and mixer
  int MixH { get { return !ShowM ? 0 : Math.Max(Zm.P(200), Math.Min(Zm.P(290), (int)(R.Height * 0.3))); } }   // mixer height: smaller on short screens; 0 = viewport takes the height
  int SideR { get { return !ShowR ? 0 : Math.Max(Zm.P(270), Math.Min(Zm.P(450), (int)(R.Width * 0.25))); } }   // right deck width
  static int HH { get { return Zm.P(46); } }   // header height
  public Hub() {
    FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; TopMost = true;
    BackColor = Th.Bg; KeyPreview = true;
    frame = new Panel { Dock = DockStyle.Fill, BackColor = Th.Bg, Padding = new Padding(Zm.P(10), Zm.P(18), Zm.P(10), Zm.P(10)) };
    frame.Paint += (s, e) => { e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; if (Zm.Z != 1f) e.Graphics.ScaleTransform(Zm.Z, Zm.Z); Term.Box(e.Graphics, new Rectangle(2, 9, (int)(frame.Width / Zm.Z) - 5, (int)(frame.Height / Zm.Z) - 12), "06", tabs == null || tabs.Mode == "home" ? "VIEWPORT" : tabs.Mode == "apps" ? "LAUNCHER" : "FILES", tabs != null && tabs.Mode == "home" && web != null && web.Source != null ? Term.Cut(web.Source.Host + web.Source.AbsolutePath, 70).ToUpper() : tabs != null && tabs.Mode == "apps" ? "TYPE TO SEARCH" : "", false); };
    tabs = new Tabs { Dock = DockStyle.Top, Height = Zm.P(30) };
    MakeWeb(WebFolder(Path.Combine(App.Dir, "webview")));
    launcher = new Launcher { Dock = DockStyle.Fill, Visible = false }; files = new FilesPane { Dock = DockStyle.Fill, Visible = false };
    dockPane = new DockPane { Dock = DockStyle.Fill, Visible = false }; dockPane.Host = () => this; dockPane.OpenRequested += h => OpenDocked(h);
    Docker.Changed += () => { tabs.Invalidate(); header.Render(); };
    Docker.SentBack += () => { if (openState) { SetMode("dock"); ForceFront(); header.Render(); } };
    launcher.Launched += () => SlideOut(); files.OpenedOutside += () => SlideOut();
    notes = new NotesForm(); notes.EscapePressed += () => SlideOut();
    var wrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, Zm.P(6), 0, 0), BackColor = Th.Bg }; wrap.Controls.Add(web); wrap.Controls.Add(launcher); wrap.Controls.Add(files); wrap.Controls.Add(dockPane);
    frame.Controls.Add(wrap); frame.Controls.Add(tabs); Controls.Add(frame);
    tabs.LinkClicked += (url, external) => {
      var local = LocalPath(url);   // a folder / file on this PC (C:\..., \\server\share, %USERPROFILE%\..., file:///...) isn't a web page
      if (local != null && Directory.Exists(local)) { if (external) App.OpenUrl("explorer.exe", "\"" + local + "\""); else { SetMode("files"); files.Go(local); } return; }
      if (local != null && File.Exists(local)) { App.OpenUrl(local); return; }   // a file: open it with its own program
      if (external) App.OpenUrl(url); else { SetMode("home"); Go(url); }
    };
    tabs.ModeClicked += m => SetMode(m);
    deckL = new Deck(false); deckR = new Deck(true); mixer = MixerBase.Create();
    header = new Layer { Draw = DrawHeader, Zoom = Zm.Z };
    header.MouseUp += (s, e) => { foreach (var hh in headerHits) if (hh.Key.Contains(e.Location)) { hh.Value(); return; } }; left = new Layer { Draw = g => deckL.Draw(g, left.LW, left.LH), Zoom = Zm.Z }; right = new Layer { Draw = g => deckR.Draw(g, right.LW, right.LH), Zoom = Zm.Z };
    mixL = new Layer { Draw = g => mixer.Draw(g, mixL.LW, mixL.LH), Zoom = Zm.Z };
    mixer.Attach(mixL); header.MouseUp += (s, e) => { if (e.X > header.LW - 60) SlideOut(); };
    App.Updated += () => tabs.Invalidate();
    fx = new System.Windows.Forms.Timer { Interval = 100 }; fx.Tick += (s, e) => { if (!openState) return; if (fxTick++ % 10 == 0) header.Render();
      if (decksDirty || Feed.Rows.Count != lastRows) { decksDirty = false; lastRows = Feed.Rows.Count; deckL.Tick(); deckR.Tick(); left.Render(); right.Render(); } };
    App.Updated += () => decksDirty = true;
    // Discord voice pane (right deck)
    DiscordRpc.Changed += () => { try { BeginInvoke((Action)(() => { decksDirty = true; })); } catch { } };
    right.MouseUp += (s2, e2) => {
      if (e2.Button == MouseButtons.Left) { deckR.Click(e2.Location); return; }
      if (e2.Button != MouseButtons.Right) return;
      var k = deckR.PaneAt(e2.Location); bool dc = DiscordRpc.Status == "READY";
      if (k != null) Widgets.PopMenu(k, Cursor.Position, k == "discord" && dc ? (Action)(() => DiscordPane.ShowPicker(this)) : null, "Pick voice channels…");
      else if (dc) DiscordPane.ShowPicker(this);
    };
    left.MouseUp += (s2, e2) => { if (e2.Button != MouseButtons.Right) return; var k = deckL.PaneAt(e2.Location); if (k != null) Widgets.PopMenu(k, Cursor.Position, null, null); };
    mixL.MouseUp += (s2, e2) => { if (e2.Button == MouseButtons.Right && e2.Y <= 18) Widgets.PopMenu("mixer", Cursor.Position, null, null); };
    DiscordPane.OpenSetup = () => { try { new DiscordSetupForm().Show(); } catch (Exception ex) { App.Diag("discord setup: " + ex.Message); } };
    DiscordPane.PickChannels = () => DiscordPane.ShowPicker(this);
    anim = new System.Windows.Forms.Timer { Interval = 15 }; anim.Tick += (s, e) => Animate();
    meterT = new System.Windows.Forms.Timer { Interval = 16 }; meterT.Tick += (s, e) => { if (openState && !closing && ShowM) mixL.Render(); };
    watch = new System.Windows.Forms.Timer { Interval = 300 }; watch.Tick += (s, e) => WatchFocus();
    KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) SlideOut(); };
    Feed.Start();
  }
  public void SetMode(string m) {
    tabs.Mode = m; tabs.Invalidate();
    if (Docker.Shown != IntPtr.Zero) Docker.Park(Docker.Shown);
    web.Visible = m == "home" && (webFail == null || webFail.IsDisposed); if (webFail != null && !webFail.IsDisposed) webFail.Visible = m == "home"; launcher.Visible = m == "apps"; files.Visible = m == "files"; dockPane.Visible = m == "dock";
    if (m == "apps") launcher.FocusSearch(); if (m == "files") files.Ensure();
    if (m == "dock") { var dr = dockPane.RectangleToScreen(dockPane.ClientRectangle); App.Diag("dockpane rect " + dr.X + "," + dr.Y + "," + dr.Width + "," + dr.Height); }
    frame.Invalidate();
  }
  static string FeedHost() { try { return new Uri(App.S.FeedUrl).Host; } catch { return App.S.FeedLabel; } }
  public void OpenDockedPublic(IntPtr h) { OpenDocked(h); }
  void OpenDocked(IntPtr h) {   // the real pinned window, placed over the viewport content area, focused
    var r = dockPane.RectangleToScreen(dockPane.ClientRectangle); Docker.ShowIn(h, r); header.Render();
  }
  public void OpenStart() { if (!openState) { SetMode("apps"); SlideIn(); } else if (tabs.Mode != "apps") SetMode("apps"); else SlideOut(); }   // OPS button / Win key
  static string LocalPath(string url) {
    if (string.IsNullOrWhiteSpace(url)) return null; var u = Environment.ExpandEnvironmentVariables(url.Trim().Trim('"'));
    if (u.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) { try { return new Uri(u).LocalPath; } catch { return null; } }
    if (u.StartsWith("~")) u = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + u.Substring(1);
    if ((u.Length >= 2 && char.IsLetter(u[0]) && u[1] == ':') || u.StartsWith("\\\\")) return u;
    return null;
  }
  // ---- the HOME tab's web view. If it can't start (its data folder still held by an old OPS Bar's web view after an update or
  //      a crash, or by one that ran as administrator; or the WebView2 runtime missing) it retries, then uses a fresh folder,
  //      and as a last resort says so in the tab with a fix, instead of just failing (tester report 2026-11-28).
  int webTries; string webWant;
  void MakeWeb(string folder) {
    web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Th.Bg };
    web.CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = folder };
    var me = web;
    web.CoreWebView2InitializationCompleted += (s, e) => {
      if (me != web) return;
      if (!e.IsSuccess) { WebFailed(e.InitializationException); return; }
      if (webTries > 0) Feed.Add(DateTime.Now, "SYS", "web view started (attempt " + (webTries + 1) + ")");
      web.CoreWebView2.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
      if (Zm.Z != 1f) web.ZoomFactor = Zm.Z;
      web.CoreWebView2.Settings.IsStatusBarEnabled = false;   // the link-preview bubble is its own popup and was left on screen when the hub hid
      web.CoreWebView2.NewWindowRequested += (s2, e2) => { e2.Handled = true; web.CoreWebView2.Navigate(e2.Uri); };
      web.CoreWebView2.SourceChanged += (s2, e2) => frame.Invalidate(new Rectangle(0, 0, frame.Width, 20));
    };
  }
  void WebFailed(Exception ex) {
    App.Diag("web view failed (attempt " + (webTries + 1) + "): " + ex);
    bool noRuntime = ex is WebView2RuntimeNotFoundException;
    if (!noRuntime && webTries < 2) {
      webTries++;
      Feed.Add(DateTime.Now, "SYS", "web view busy - retrying (" + webTries + "/2)");
      var t = new System.Windows.Forms.Timer { Interval = 4000 };
      t.Tick += (s, e) => { t.Stop(); t.Dispose(); ReplaceWeb(WebFolder(Path.Combine(App.Dir, webTries == 1 ? "webview" : "webview-" + DateTime.Now.ToString("yyyyMMddHHmmss")))); };   // 1st retry: same folder; 2nd: a fresh one
      t.Start(); return;
    }
    Feed.Add(DateTime.Now, "ERR", noRuntime ? "web view: Microsoft Edge WebView2 Runtime is missing" : "web view failed: " + ex.Message, true);
    var parent = web.Parent; if (parent == null) return;
    var box = new Panel { Dock = DockStyle.Fill, BackColor = Th.Bg, Visible = web.Visible };
    var msg = new Label { AutoSize = false, Dock = DockStyle.Top, Height = Zm.P(120), ForeColor = Th.Text, Padding = new Padding(Zm.P(18), Zm.P(18), Zm.P(18), 0), Font = Th.F(10f),
      Text = noRuntime ? "The HOME tab needs Microsoft's WebView2 Runtime, which isn't installed on this PC.\nInstall it (free, from Microsoft), then restart OPS Bar."
                       : "The HOME tab's web view couldn't start:\n" + ex.Message + "\nRestarting the PC usually clears this (an old OPS Bar may still be holding it). Everything else in OPS Bar works." };
    var btn = new Button { Text = noRuntime ? "Get WebView2 Runtime…" : "Try again", FlatStyle = FlatStyle.Flat, BackColor = Th.Panel, ForeColor = Th.Amber, AutoSize = true, Location = new Point(Zm.P(18), Zm.P(130)) };
    btn.FlatAppearance.BorderColor = Th.AmberDim;
    btn.Click += (s, e) => { if (noRuntime) App.OpenUrl("https://go.microsoft.com/fwlink/p/?LinkId=2124703"); else { webTries = 0; parent.Controls.Remove(box); box.Dispose(); web.Visible = tabs.Mode == "home"; ReplaceWeb(WebFolder(Path.Combine(App.Dir, "webview-" + DateTime.Now.ToString("yyyyMMddHHmmss")))); } };
    box.Controls.Add(btn); box.Controls.Add(msg);
    web.Visible = false; parent.Controls.Add(box); box.BringToFront(); webFail = box;
  }
  Panel webFail;
  // WebView2 shows its own error window ("couldn't create the data directory" / "can't read and write to its data directory")
  // if its folder isn't usable, e.g. created by an OPS Bar that ran as administrator. Check it ourselves first and use a
  // fallback folder instead, so that window never appears.
  static string WebFolder(string want) {
    foreach (var cand in new[] { want, want + "-2", Path.Combine(Path.GetTempPath(), "OPSBar-webview") }) {
      try {
        if (File.Exists(cand)) continue;   // a file where the folder should be
        Directory.CreateDirectory(cand);
        var probe = Path.Combine(cand, "write-test.tmp"); File.WriteAllText(probe, "ok"); File.Delete(probe);
        if (cand != want) { App.Diag("web view folder " + want + " not usable - using " + cand); Feed.Add(DateTime.Now, "SYS", "web view: using a fallback data folder"); }
        return cand;
      } catch (Exception e) { App.Diag("web view folder " + cand + ": " + e.Message); }
    }
    return want;
  }
  void ReplaceWeb(string folder) {
    var parent = web.Parent; bool vis = web.Visible; var url = webWant ?? (web.Source != null ? web.Source.ToString() : null);
    int idx = parent != null ? parent.Controls.GetChildIndex(web) : 0;
    if (parent != null) parent.Controls.Remove(web); try { web.Dispose(); } catch { }
    MakeWeb(folder); web.Visible = vis;
    if (parent != null) { parent.Controls.Add(web); parent.Controls.SetChildIndex(web, idx); }
    if (url != null) try { web.Source = new Uri(url); } catch { }
  }
  void Go(string url) { webWant = url; try { if (web.CoreWebView2 != null) web.CoreWebView2.Navigate(url); else web.Source = new Uri(url); } catch {} }
  bool openState; public bool Active { get { return openState; } }
  public void Toggle() { if (openState) SlideOut(); else SlideIn(); }
  void Place() {
    int x = R.X, y = R.Y + dy, W = R.Width, H = R.Height, lw = SideL, rw = SideR, mh = MixH, hh = HH;
    header.Bounds = new Rectangle(x, y, W, hh);
    left.Bounds = ShowL ? new Rectangle(x, y + hh + 6, lw, H - hh - 6) : new Rectangle(Parked, new Size(10, 10));   // a hidden deck just stays parked
    right.Bounds = ShowR ? new Rectangle(x + W - rw, y + hh + 6, rw, H - hh - 6) : new Rectangle(Parked, new Size(10, 10));
    Bounds = new Rectangle(x + lw + GL, y + hh + 8, W - lw - rw - GL - GR, H - hh - 8 - mh - GM);
    mixL.Bounds = ShowM ? new Rectangle(x + lw + GL, y + H - mh, W - lw - rw - GL - GR, mh) : new Rectangle(Parked, new Size(10, 10));
  }
  void SetAlpha(byte a) { alpha = a; header.Alpha = left.Alpha = right.Alpha = mixL.Alpha = a; ScanLine.Alpha = a; ScanLine.Active = a > 0 && (openState || closing); ScanLine.Track = new Rectangle(header.Left + 14, header.Bottom - 2, header.Width - 28, 2); }
  public bool IsOpen { get { return Visible && !closing; } }
  // 100% = the hub fitted to this screen (as designed); the % scales pane and contents together, never past the screen
  void Measure() {
    var wa = Screen.PrimaryScreen.WorkingArea; float z = Zm.Z;
    int W = (int)Math.Min(wa.Width - 60, Math.Min(2500, wa.Width - 60) * z), H = (int)Math.Min(wa.Height - 16, Math.Min(1340, wa.Height - 16) * z);
    R = new Rectangle(wa.Left + (wa.Width - W) / 2, wa.Bottom - H - 8, W, H);
  }
  void PlaceNotes() {   // in the right deck's free space, under 07 LOCAL_NODE
    if (!ShowR || !App.PanelOn("notes")) { notes.Location = Parked; return; }   // notes live in the right deck (and can be switched off)
    int top = right.Top + Zm.P(deckR.ContentBottom + 18), bottom = right.Bottom - Zm.P(16);
    if (bottom - top < 90) { notes.Location = Parked; return; }
    notes.Bounds = new Rectangle(right.Left + Zm.P(12), top, right.Width - Zm.P(26), bottom - top);
  }
  void ParkAll() {   // everything stays alive (web view keeps rendering, layers keep their image), just out of sight
    Location = Parked; notes.Location = Parked; SetAlpha(0);
    foreach (var l in new[] { header, left, right, mixL }) { l.Location = Parked; l.Present(); }
  }
  void RenderLayers() { deckL.Tick(); deckR.Tick(); header.Render(); left.Render(); right.Render(); mixer.Dirty = false; mixL.Render(); }
  public void Preload() {   // at startup: create + show everything parked, warm Homarr, pre-draw the glass; keep it fresh while closed
    Measure(); dy = 0; Place();
    if (!string.IsNullOrWhiteSpace(homarr)) { if (web.Source == null) { try { webWant = homarr; web.Source = new Uri(homarr); } catch (Exception e) { App.Diag("bad HomeUrl: " + e.Message); } } }
    else SetMode("apps");   // no home page configured: the hub opens on the app launcher
    ScanLine.Start();
    foreach (var l in new[] { header, left, right, mixL }) l.Show(); Show(); notes.Show(); ParkAll(); RenderLayers();
    bg = new System.Windows.Forms.Timer { Interval = 2000 }; bg.Tick += (s, e) => { if (!openState && !closing) { RenderLayers(); } }; bg.Start();
    App.Updated += () => { if (!openState && !closing) RenderLayers(); };
    mixer.Refresh();
  }
  void SlideIn() {
    if (Greeter.Current != null) Greeter.Current.Finish();   // opening the hub dismisses the welcome screen
    var old = R; Measure(); if (R != old) { dy = 0; Place(); RenderLayers(); }
    DiscordRpc.Fast = true; openState = true; prevFg = GetForegroundWindow(); closing = false; dy = 12; SetAlpha(0);
    header.Render();   // fresh clock; the rest was pre-drawn in the background
    int x = R.X, W = R.Width, H = R.Height, lw = SideL, rw = SideR, mh = MixH, hh = HH;
    Bounds = new Rectangle(x + lw + GL, R.Y + hh + 8, W - lw - rw - GL - GR, H - hh - 8 - mh - GM);   // viewport straight into place
    ForceFront(); seenActive = false; shownAt = DateTime.Now; if (tabs.Mode == "apps") launcher.FocusSearch();
    animStart = DateTime.Now; Animate(); anim.Start(); mixer.MetersOn = true; mixer.Opened(); mixer.Refresh(); App.Refresh(); meterT.Start();
  }
  void SlideOut() {
    if (!openState) return; DiscordRpc.Fast = false; openState = false; closing = true; animStart = DateTime.Now; watch.Stop(); fx.Stop(); meterT.Stop(); mixer.MetersOn = false; mixer.Closed();
    if (Docker.Shown != IntPtr.Zero) Docker.Park(Docker.Shown);
    Location = Parked; notes.Location = Parked; notes.Save();   // the web view and notes leave instantly; the glass fades
    try { if (prevFg != IntPtr.Zero && prevFg != Handle) SetForegroundWindow(prevFg); } catch {}
    anim.Start();
  }
  void Animate() {
    double dur = closing ? 80.0 : 90.0, t = Math.Min(1, (DateTime.Now - animStart).TotalMilliseconds / dur), ease = 1 - Math.Pow(1 - t, 3);
    dy = (int)(12 * (closing ? ease : 1 - ease)); SetAlpha((byte)(255 * (closing ? 1 - ease : ease)));
    int x = R.X, y = R.Y + dy, W = R.Width, H = R.Height, lw = SideL, rw = SideR, mh = MixH, hh = HH;
    header.Location = new Point(x, y); left.Location = ShowL ? new Point(x, y + hh + 6) : Parked; right.Location = ShowR ? new Point(x + W - rw, y + hh + 6) : Parked; mixL.Location = ShowM ? new Point(x + lw + GL, y + H - mh) : Parked;
    foreach (var l in new[] { header, left, right, mixL }) l.Present();
    if (t >= 1) {
      anim.Stop();
      if (closing) { ParkAll(); closing = false; LastHidden = DateTime.Now; }
      else { PlaceNotes(); fx.Start(); watch.Start(); }
    }
  }
  void WatchFocus() {   // hide when something outside the hub takes the foreground
    if (!openState || !Visible || closing || (DateTime.Now - shownAt).TotalMilliseconds < 800 || mixer.Dragging) return;
    var fg = GetForegroundWindow(); if (fg == IntPtr.Zero) return; var root = GetAncestor(fg, 2);
    if (fg == notes.Handle || root == notes.Handle || (Docker.Shown != IntPtr.Zero && (fg == Docker.Shown || root == Docker.Shown))) { seenActive = true; return; }
    if (root == Handle || fg == Handle || fg == header.Handle || fg == left.Handle || fg == right.Handle || fg == mixL.Handle || fg == App.Bar.Handle) { if (root == Handle || fg == Handle) seenActive = true; return; }
    int fpid; GetWindowThreadProcessId(fg, out fpid); if (fpid == System.Diagnostics.Process.GetCurrentProcess().Id) return;   // our own menus / rename box
    if (seenActive) SlideOut();   // only after we really had the foreground (Windows may refuse to activate us)
  }
  List<KeyValuePair<Rectangle, Action>> headerHits = new List<KeyValuePair<Rectangle, Action>>();
  void DrawHeader(Graphics g) {
    int W = header.LW, H = header.LH; headerHits.Clear();
    using (var b = new LinearGradientBrush(new Rectangle(0, 0, W, H), Color.FromArgb(200, 6, 6, 6), Color.FromArgb(120, 6, 6, 6), 90f)) g.FillRectangle(b, 0, 0, W, H);
    using (var p = new Pen(Color.FromArgb(16, 255, 255, 255))) for (int y = 1; y < H; y += 3) g.DrawLine(p, 0, y, W, y);
    Term.Text(g, "OPS BAR", Th.F(13f, true), Th.Amber, 20, 10);
    if (Docker.Shown != IntPtr.Zero) {   // a pinned window is open in the viewport: show it + back/unpin
      var it = Docker.Find(Docker.Shown); int x = 480;
      Term.Text(g, "▣ DOCKED // " + Term.Cut(it != null ? it.Title.ToUpper() : "", 50), Term.Body, Th.Amber, 120, 13);
      foreach (var bt in new[] { new object[] { "‹ BACK TO DOCK", (Action)(() => { var hw = Docker.Shown; if (hw != IntPtr.Zero) Docker.Park(hw); SetMode("dock"); ForceFront(); header.Render(); }) },
                                  new object[] { "UNPIN", (Action)(() => { var hw = Docker.Shown; if (hw != IntPtr.Zero) Docker.Unpin(hw); header.Render(); }) } }) {
        string lbl = (string)bt[0]; int w = (int)g.MeasureString(lbl, Term.Small).Width + 20; var r = new Rectangle(W / 2 - 40 + (x - 480), 9, w, 26);
        using (var b = new SolidBrush(Color.FromArgb(200, 14, 14, 14))) g.FillRectangle(b, r); using (var p = new Pen(Th.AmberDim)) g.DrawRectangle(p, r);
        Term.Text(g, lbl, Term.Small, Th.Text, r.Left + 10, r.Top + 6); headerHits.Add(new KeyValuePair<Rectangle, Action>(r, (Action)bt[1])); x += w + 10;
      }
    } else Term.Text(g, "v" + Application.ProductVersion.Split('+')[0] + "  //  COMMAND DECK", Term.Small, Th.Muted, 120, 15);
    bool link = App.St.Ops != null && (DateTime.Now - App.St.OpsAt).TotalSeconds < 90;
    Term.RText(g, DateTime.Now.ToString(App.Clock24 ? "HH:mm:ss" : "h:mm:ss tt") + "   " + (App.S.HasFeed ? (link ? "LINK ▲ " + FeedHost() : "LINK ▼ OFFLINE") : "LOCAL ● " + Environment.MachineName.ToUpperInvariant()), Term.Body, link ? Th.Text : Th.Bad, W - 80, 14);
    var cr = new Rectangle(W - 52, 9, 32, 26); using (var b = new SolidBrush(Color.FromArgb(200, 10, 10, 10))) g.FillRectangle(b, cr);
    using (var p = new Pen(Th.Line)) { g.DrawRectangle(p, cr); g.DrawLine(p, 14, H - 2, W - 14, H - 2); }
    Term.Text(g, "X", Term.Body, Th.Amber, cr.Left + 11, cr.Top + 6);
  }
}

public class Tabs : ZControl {   // [HOME] [APPS] [FILES] modes, then quick links as terminal tabs; right-click a link = browser
  public event Action<string, bool> LinkClicked; public event Action<string> ModeClicked; public string Mode = string.IsNullOrWhiteSpace(App.S.HomeUrl) ? "apps" : "home";
  static string[] Modes { get { return string.IsNullOrWhiteSpace(App.S.HomeUrl) ? new[] { "apps", "files", "dock" } : new[] { "home", "apps", "files", "dock" }; } }
  List<KeyValuePair<Rectangle, string>> hits = new List<KeyValuePair<Rectangle, string>>();
  public Tabs() { DoubleBuffered = true; BackColor = Th.Bg; }
  protected override void OnPaint(PaintEventArgs e) {
    ZoomG(e.Graphics);
    var g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; hits.Clear(); int x = 0;
    foreach (var m in Modes) {
      string t = "■ " + m.ToUpper() + (m == "dock" && Docker.Items.Count > 0 ? " " + Docker.Items.Count : ""); var w = (int)g.MeasureString(t, Term.Small).Width + 18; var r = new Rectangle(x, 4, w, 22); bool on = Mode == m;
      using (var b = new SolidBrush(on ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(10, 255, 255, 255))) g.FillRectangle(b, r);
      using (var p = new Pen(on ? Th.AmberDim : Th.Line)) g.DrawRectangle(p, r); Term.Text(g, t, Term.Small, on ? Th.Amber : Th.Text, x + 9, 8);
      hits.Add(new KeyValuePair<Rectangle, string>(r, "@" + m)); x += w + 6;
    }
    x += 10; using (var p = new Pen(Th.Line)) g.DrawLine(p, x - 8, 6, x - 8, 24);
    var links = new List<KeyValuePair<string, string>>();
    foreach (var ql in App.S.Links) if (ql != null && !string.IsNullOrWhiteSpace(ql.Url)) links.Add(new KeyValuePair<string, string>(ql.Name ?? ql.Url, ql.Url));
    if (App.St.Ops != null) foreach (var l in State.L(App.St.Ops, "links")) links.Add(new KeyValuePair<string, string>(State.S(l, "name") ?? "", State.S(l, "url")));
    int i = 1;
    foreach (var l in links) {
      string t = "[" + i.ToString("00") + "] " + Term.Cut(l.Key.ToUpper(), 12); var w = (int)g.MeasureString(t, Term.Small).Width + 14;
      if (x + w > LW) break;
      var r = new Rectangle(x, 4, w, 22); using (var p = new Pen(Th.Line)) g.DrawRectangle(p, r);
      Term.Text(g, t, Term.Small, Th.Text, x + 7, 8); hits.Add(new KeyValuePair<Rectangle, string>(r, l.Value)); x += w + 6; i++;
    }
  }
  protected override void OnMouseMove(MouseEventArgs e) { e = Zm.Scale(e); bool on = false; foreach (var h in hits) if (h.Key.Contains(e.Location)) on = true; Cursor = on ? Cursors.Hand : Cursors.Default; }
  protected override void OnMouseUp(MouseEventArgs e) { e = Zm.Scale(e);
    foreach (var h in hits) if (h.Key.Contains(e.Location)) {
      if (h.Value.StartsWith("@")) { if (ModeClicked != null) ModeClicked(h.Value.Substring(1)); }
      else if (LinkClicked != null) LinkClicked(h.Value, e.Button == MouseButtons.Right);
      return;
    }
  }
}


// ------------------------------------------------------------------ 08 // NOTES: a real text box (layered glass can't host one), sitting in the free space of the right deck
public class NotesForm : Form {
  protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; } }
  protected override bool ShowWithoutActivation { get { return true; } }
  protected override void WndProc(ref Message m) { if (App.IgnoreCloseApp(ref m)) return; base.WndProc(ref m); }
  TextBox tb; System.Windows.Forms.Timer saveT; string file; string status = "SAVED"; public event Action EscapePressed;
  public NotesForm() {
    FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; BackColor = Color.FromArgb(8, 8, 8); DoubleBuffered = true; Opacity = 0.94;
    file = Path.Combine(App.Dir, "notes.txt");
    tb = new TextBox { Multiline = true, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(8, 8, 8), ForeColor = Th.Text, Font = Th.F(9.5f * Zm.Z), ScrollBars = ScrollBars.Vertical, AcceptsTab = true, WordWrap = true };
    try { if (File.Exists(file)) tb.Text = File.ReadAllText(file); } catch { }
    if (tb.Text.Length == 0) tb.Text = "";
    Controls.Add(tb);
    saveT = new System.Windows.Forms.Timer { Interval = 800 }; saveT.Tick += (s, e) => { saveT.Stop(); Save(); };
    tb.TextChanged += (s, e) => { status = "EDITING"; Invalidate(new Rectangle(0, 0, Width, Zm.P(24))); saveT.Stop(); saveT.Start(); };
    tb.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { Save(); e.Handled = true; e.SuppressKeyPress = true; if (EscapePressed != null) EscapePressed(); } };
  }
  public void Save() { try { var tmp = file + ".tmp"; File.WriteAllText(tmp, tb.Text); if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file); status = "SAVED"; } catch (Exception e) { status = "SAVE FAILED"; Feed.Add(DateTime.Now, "ERR", "notes: " + e.Message, true); } Invalidate(new Rectangle(0, 0, Width, Zm.P(24))); }
  protected override void OnResize(EventArgs e) { base.OnResize(e); if (tb != null) tb.Bounds = new Rectangle(Zm.P(12), Zm.P(26), Math.Max(10, Width - Zm.P(20)), Math.Max(10, Height - Zm.P(34))); Invalidate(); }
  protected override void OnPaint(PaintEventArgs e) {
    var g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
    if (Zm.Z != 1f) g.ScaleTransform(Zm.Z, Zm.Z); int Width = (int)(this.Width / Zm.Z), Height = (int)(this.Height / Zm.Z);   // logical size
    var r = new Rectangle(0, 8, Width - 1, Height - 9);
    using (var p = new Pen(Th.Line)) g.DrawRectangle(p, r);
    using (var p = new Pen(Th.AmberDim, 1.5f)) { int c = 7;
      g.DrawLines(p, new[] { new Point(r.Left, r.Top + c), new Point(r.Left, r.Top), new Point(r.Left + c, r.Top) }); g.DrawLines(p, new[] { new Point(r.Right - c, r.Top), new Point(r.Right, r.Top), new Point(r.Right, r.Top + c) });
      g.DrawLines(p, new[] { new Point(r.Left, r.Bottom - c), new Point(r.Left, r.Bottom), new Point(r.Left + c, r.Bottom) }); g.DrawLines(p, new[] { new Point(r.Right - c, r.Bottom), new Point(r.Right, r.Bottom), new Point(r.Right, r.Bottom - c) }); }
    using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, 8, 0, 130, 16);
    using (var b = new SolidBrush(Th.Amber)) g.FillRectangle(b, 12, 4, 7, 7);
    Term.Text(g, "08 // NOTES", Term.Head, Th.Text, 22, 1);
    var sz = g.MeasureString(status, Term.Tiny); using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, Width - sz.Width - 20, 1, sz.Width + 8, 14);
    Term.Text(g, status, Term.Tiny, status == "SAVE FAILED" ? Th.Bad : Th.Muted, Width - sz.Width - 16, 2);
  }
}

// ---- side decks: drawn flat into an ARGB bitmap (glass panes, transparent gaps), then projected with a slight
// perspective tilt (outer edge full size, 96% next to the viewport) + rare flicker = holographic panel.
public class Deck {
  public bool RightSide; double sweep; DateTime last = DateTime.Now; Bitmap buf; Random rnd = new Random(); float flicker = 1;
  public int Width, Height, ContentBottom;
  public Deck(bool right) { RightSide = right; }
  // clickable areas painted this frame (deck coordinates, before the tilt); Click maps a layer point back through the tilt
  public List<KeyValuePair<Rectangle, Action>> Hits = new List<KeyValuePair<Rectangle, Action>>();
  float[] wStart; float wX0, wAcc;
  public bool Click(Point p) {
    if (wStart == null) return false; int w = wStart.Length - 1; if (w <= 0 || Height <= 0) return false;
    float pos = p.X + 0.5f - wX0; if (pos < 0 || pos >= wAcc) return false;
    int sx = 0; while (sx < w - 1 && wStart[sx + 1] <= pos) sx++;
    float t = RightSide ? sx / (float)w : 1 - sx / (float)w, sc = 0.96f + 0.04f * t, dyy = (Height - Height * sc) / 2f;
    var src = new Point(sx, (int)((p.Y - dyy) / sc));
    foreach (var h in Hits.ToArray()) if (h.Key.Contains(src)) { try { h.Value(); } catch (Exception e) { App.Diag("deck click: " + e.Message); } return true; }
    return false;
  }
  public void Tick() { var n = DateTime.Now; sweep = (sweep + (n - last).TotalSeconds * 90) % 360; last = n; flicker = rnd.NextDouble() < 0.02 ? 0.8f : 1f; }
  public void Draw(Graphics gg, int w, int h) {
    Width = w; Height = h; if (w < 50 || h < 50) return;
    if (buf == null || buf.Width != w || buf.Height != h) { if (buf != null) buf.Dispose(); buf = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb); }
    using (var g = Graphics.FromImage(buf)) {
      g.Clear(Color.Transparent); g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; g.SmoothingMode = SmoothingMode.AntiAlias;
      Hits.Clear(); if (RightSide) PaintRight(g); else PaintLeft(g);
    }
    Warp(w, h);
    gg.DrawImage(warped, new Rectangle(0, 0, w, h));   // 1:1 (the hub zoom transform, if any, scales it like before)
  }
  // Holographic tilt: each column is squeezed vertically (100% at the outer edge -> 96% next to the viewport) and slightly
  // narrowed. Done straight on the pixels (premultiplied, linear in y): the old 220 GDI+ DrawImage+ColorMatrix strips took
  // ~1.3 s per redraw on the UI thread and made the taskbar buttons lag (2026-11-26); this takes a few ms.
  Bitmap warped; int[] srcPx, dstPx;
  void Warp(int w, int h) {
    int n = w * h;
    if (warped == null || warped.Width != w || warped.Height != h) { if (warped != null) warped.Dispose(); warped = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); srcPx = new int[n]; dstPx = new int[n]; }
    var r = new Rectangle(0, 0, w, h);
    var sd = buf.LockBits(r, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
    System.Runtime.InteropServices.Marshal.Copy(sd.Scan0, srcPx, 0, n); buf.UnlockBits(sd);
    Array.Clear(dstPx, 0, n);
    const float minS = 0.96f;
    // destination column -> source column: source column x is drawn (0.97 + 0.03 t) px wide, packed toward the outer edge
    var start = new float[w + 1]; float acc = 0;
    for (int x = 0; x < w; x++) { float t = RightSide ? x / (float)w : 1 - x / (float)w; start[x] = acc; acc += 0.97f + 0.03f * t; }
    start[w] = acc; float x0 = RightSide ? w - acc : 0;
    wStart = start; wX0 = x0; wAcc = acc;
    int fa = (int)(flicker * 256);
    int sx = 0;
    for (int dx = 0; dx < w; dx++) {
      float pos = dx + 0.5f - x0; if (pos < 0 || pos >= acc) continue;
      while (sx < w - 1 && start[sx + 1] <= pos) sx++;
      float t = RightSide ? sx / (float)w : 1 - sx / (float)w;
      float sc = minS + (1 - minS) * t, dh = h * sc, dyy = (h - dh) / 2f;
      int y0 = (int)Math.Ceiling(dyy), y1 = Math.Min(h, (int)(dyy + dh));
      for (int dy = y0; dy < y1; dy++) {
        float fy = (dy + 0.5f - dyy) / sc - 0.5f; if (fy < 0) fy = 0;
        int iy = (int)fy; if (iy >= h - 1) iy = h - 2; int wy = (int)((fy - iy) * 256); if (wy > 256) wy = 256;
        int c0 = srcPx[iy * w + sx], c1 = srcPx[(iy + 1) * w + sx];
        if ((c0 | c1) == 0) continue;
        int a = Mix(c0 >> 24 & 255, c1 >> 24 & 255, wy), rr = Mix(c0 >> 16 & 255, c1 >> 16 & 255, wy), g = Mix(c0 >> 8 & 255, c1 >> 8 & 255, wy), b = Mix(c0 & 255, c1 & 255, wy);
        if (fa < 256) { a = a * fa >> 8; rr = rr * fa >> 8; g = g * fa >> 8; b = b * fa >> 8; }
        dstPx[dy * w + dx] = a << 24 | rr << 16 | g << 8 | b;
      }
    }
    var dd = warped.LockBits(r, System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
    System.Runtime.InteropServices.Marshal.Copy(dstPx, 0, dd.Scan0, n); warped.UnlockBits(dd);
  }
  static int Mix(int p, int q, int w) { return p + ((q - p) * w >> 8); }
  // ---- left: 01 SYS_STATUS, 02 ACTIVITY_LOG (full height). The panes themselves are in Panes (shared with pop-out widgets)
  public Dictionary<string, Rectangle> PaneRects = new Dictionary<string, Rectangle>();   // deck coords, for right-click "pop out"
  void PaintLeft(Graphics g) {
    int L = 14, W = Width - 26, y = 22; PaneRects.Clear();
    int b;
    if (App.PanelOn("sys")) { b = Panes.Sys(g, L, y, W); PaneRects["sys"] = new Rectangle(L, y - 8, W, b - y + 8); y = b + 20; }
    if (App.PanelOn("log")) { b = Panes.Log(g, L, y, W, Height - y - 16); PaneRects["log"] = new Rectangle(L, y - 8, W, b - y + 8); }
  }

  // ---- right: 03 MINECRAFT, 04 ROUTINE, 05 DISCORD, 07 LOCAL_NODE
  void PaintRight(Graphics g) {
    var loc = App.St.Local; int L = 12, W = Width - 26, y = 22, b; PaneRects.Clear();
    if (App.Has("mc") && App.PanelOn("mc")) { b = Panes.Mc(g, L, y, W); PaneRects["mc"] = new Rectangle(L, y - 8, W, b - y + 8); y = b + 14; }
    if (App.Has("routine") && App.PanelOn("routine")) { b = Panes.Routine(g, L, y, W); PaneRects["routine"] = new Rectangle(L, y - 8, W, b - y + 8); y = b + 14; }
    int lh = 84;
    // 05 DISCORD voice (replaced CPU_TRACE 2026-11-26; CPU % is still in SYS_STATUS)
    if (App.PanelOn("discord")) { b = DiscordPane.Paint(g, L, y, W, Hits, Math.Max(110, Height - y - lh - 14 - 150)); PaneRects["discord"] = new Rectangle(L, y - 8, W, b - y + 8); y = b + 14; }
    if (loc != null && App.PanelOn("local")) { b = Panes.Local(g, L, y, W); PaneRects["local"] = new Rectangle(L, y - 8, W, b - y + 8); ContentBottom = b; }   // only with a companion helper
    else ContentBottom = y;
  }
  // which pane is under a point of the (tilted) layer
  public string PaneAt(Point p) {
    if (wStart == null) return null; int w = wStart.Length - 1; if (w <= 0 || Height <= 0) return null;
    float pos = p.X + 0.5f - wX0; if (pos < 0 || pos >= wAcc) return null;
    int sx = 0; while (sx < w - 1 && wStart[sx + 1] <= pos) sx++;
    float t = RightSide ? sx / (float)w : 1 - sx / (float)w, sc = 0.96f + 0.04f * t, dyy = (Height - Height * sc) / 2f;
    var src = new Point(sx, (int)((p.Y - dyy) / sc));
    foreach (var kv in PaneRects) if (kv.Value.Contains(src)) return kv.Key;
    return null;
  }
}

// ------------------------------------------------------------------ shell helpers: icons, app list, launching
public static class ShellX {
  [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
  [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm); }
  [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
  static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
  [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, ref BITMAP bm);
  [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
  // Icons load on a background STA thread: the shell can take 100-300 ms per icon, which froze the hub/taskbar while the
  // APPS page painted (2026-11-26). Icon() returns null until it's ready; Loaded fires so the launcher repaints.
  static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
  static readonly HashSet<string> queued = new HashSet<string>();
  static readonly System.Collections.Concurrent.BlockingCollection<string[]> work = new System.Collections.Concurrent.BlockingCollection<string[]>();
  static System.Threading.Thread loader;
  public static event Action Loaded;
  public static Bitmap Icon(string parsingName, int size) {
    string key = size + "|" + parsingName;
    lock (cache) {
      Bitmap b; if (cache.TryGetValue(key, out b)) return b;
      if (!queued.Add(key)) return null;
      if (loader == null) {
        loader = new System.Threading.Thread(() => {
          foreach (var job in work.GetConsumingEnumerable()) {
            var bm = Load(job[1], int.Parse(job[0]));
            lock (cache) { cache[job[0] + "|" + job[1]] = bm; queued.Remove(job[0] + "|" + job[1]); }
            if (work.Count == 0 || bm != null) { var h = Loaded; if (h != null) try { h(); } catch { } }
          }
        }) { IsBackground = true, Name = "IconLoader" };
        loader.SetApartmentState(System.Threading.ApartmentState.STA); loader.Start();
      }
    }
    work.Add(new[] { size.ToString(), parsingName });
    return null;
  }
  public static void Prefetch(string parsingName, int size) { Icon(parsingName, size); }
  static Bitmap Load(string parsingName, int size) {
    Bitmap b = null;
    try {
      IShellItemImageFactory f; SHCreateItemFromParsingName(parsingName, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out f);
      IntPtr hb; if (f.GetImage(new SIZE { cx = size, cy = size }, 0x1 | 0x4, out hb) == 0 && hb != IntPtr.Zero) {   // BIGGERSIZEOK | ICONONLY
        var bm = new BITMAP(); GetObject(hb, Marshal.SizeOf(typeof(BITMAP)), ref bm);
        if (bm.bmBitsPixel == 32 && bm.bmBits != IntPtr.Zero) {   // keep the alpha channel (Image.FromHbitmap drops it)
          using (var raw = new Bitmap(bm.bmWidth, Math.Abs(bm.bmHeight), bm.bmWidthBytes, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, bm.bmBits)) {
            b = new Bitmap(raw.Width, raw.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); using (var g = Graphics.FromImage(b)) g.DrawImage(raw, 0, 0, raw.Width, raw.Height);
            if (bm.bmHeight > 0) b.RotateFlip(RotateFlipType.RotateNoneFlipY);
          }
        } else b = Image.FromHbitmap(hb);
        DeleteObject(hb);
      }
      Marshal.ReleaseComObject(f);
    } catch { b = null; }
    return b;
  }
  public static string Expand(string p) { return Environment.ExpandEnvironmentVariables(p); }
  public static string Parsing(string target) { return target.StartsWith("app:") ? "shell:AppsFolder\\" + target.Substring(4) : Expand(target); }
  public static void Launch(string target) {
    try {
      if (target.StartsWith("app:")) System.Diagnostics.Process.Start("explorer.exe", "shell:AppsFolder\\" + target.Substring(4));
      else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Expand(target)) { UseShellExecute = true });
      Feed.Add(DateTime.Now, "APP", "launch " + target.Substring(Math.Max(0, target.LastIndexOfAny(new[] { '\\', '!' }) + 1)).ToLower().Replace(".lnk", ""));
    } catch (Exception e) { Feed.Add(DateTime.Now, "ERR", "launch failed: " + e.Message, true); }
  }
  // "Run as administrator": own thread, because ShellExecute waits until the UAC prompt is answered
  public static void LaunchAdmin(string name, string target) {
    var t = new System.Threading.Thread(() => {
      try {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Parsing(target)) { UseShellExecute = true, Verb = "runas" });
        Feed.Add(DateTime.Now, "APP", "launch as admin " + name.ToLower());
      } catch (System.ComponentModel.Win32Exception e) {
        if (e.NativeErrorCode == 1223) { Feed.Add(DateTime.Now, "APP", "admin launch cancelled: " + name.ToLower()); return; }   // "No" on the UAC prompt
        Feed.Add(DateTime.Now, "ERR", "admin launch failed: " + e.Message, true);
        MessageBox.Show("Windows can't run \"" + name + "\" as administrator.\n\n" + e.Message, "OPS Bar", MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, (MessageBoxOptions)0x40000);   // topmost
      } catch (Exception e) { Feed.Add(DateTime.Now, "ERR", "admin launch failed: " + e.Message, true); }
    }) { IsBackground = true };
    t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start();
  }
  // every installed app (Start menu "All apps"): name + AppsFolder parsing path
  public static volatile List<string[]> Known = new List<string[]>();
  public static List<string[]> AllApps() { var l = ListApps(); Known = l; return l; }
  static List<string[]> ListApps() {
    var res = new List<string[]>();
    try {
      var t = Type.GetTypeFromProgID("Shell.Application"); var shell = Activator.CreateInstance(t);
      var ns = t.InvokeMember("NameSpace", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { "shell:AppsFolder" });
      var items = ns.GetType().InvokeMember("Items", System.Reflection.BindingFlags.InvokeMethod, null, ns, null);
      int n = (int)items.GetType().InvokeMember("Count", System.Reflection.BindingFlags.GetProperty, null, items, null);
      for (int i = 0; i < n; i++) {
        var it = items.GetType().InvokeMember("Item", System.Reflection.BindingFlags.InvokeMethod, null, items, new object[] { i });
        string name = (string)it.GetType().InvokeMember("Name", System.Reflection.BindingFlags.GetProperty, null, it, null);
        string path = (string)it.GetType().InvokeMember("Path", System.Reflection.BindingFlags.GetProperty, null, it, null);
        if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(path)) res.Add(new[] { name, "app:" + path });
      }
    } catch { }
    res.Sort((a, b) => string.Compare(a[0], b[0], StringComparison.OrdinalIgnoreCase)); return res;
  }
}

// ------------------------------------------------------------------ APPS: Start-menu replacement inside the viewport
public class Launcher : ZControl {
  volatile bool iconRepaint;
  class Pin { public string Name, Target, Folder; public List<Pin> Items; }
  List<Pin> pins = new List<Pin>(); List<string[]> all; string openFolder; TextBox box; int sel; string confirm; DateTime confirmAt;
  List<KeyValuePair<Rectangle, Action>> hits = new List<KeyValuePair<Rectangle, Action>>(), rhits = new List<KeyValuePair<Rectangle, Action>>(); Point mouse;
  public event Action Launched;
  public Launcher() {
    DoubleBuffered = true; BackColor = Th.Bg;
    ShellX.Loaded += () => { if (!IsHandleCreated || iconRepaint) return; iconRepaint = true; try { BeginInvoke((Action)(() => { iconRepaint = false; Invalidate(); })); } catch { iconRepaint = false; } };
    box = new TextBox { BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(14, 14, 14), ForeColor = Th.Amber, Font = Th.F(14f * Zm.Z), Left = Zm.P(54), Top = Zm.P(22), Width = Zm.P(600) };
    Controls.Add(box);
    box.TextChanged += (s, e) => { sel = 0; Invalidate(); };
    box.KeyDown += (s, e) => {
      if (e.KeyCode == Keys.Down) { sel++; Invalidate(); e.Handled = true; } else if (e.KeyCode == Keys.Up) { sel = Math.Max(0, sel - 1); Invalidate(); e.Handled = true; }
      else if (e.KeyCode == Keys.Enter) { var r = Results(); if (r.Count > 0) { var a = r[Math.Min(sel, r.Count - 1)]; if (e.Control && e.Shift) RunAdmin(a[0], a[1]); else Run(a[1]); } e.Handled = true; e.SuppressKeyPress = true; }   // Ctrl+Shift+Enter = as administrator, like Start
      else if (e.KeyCode == Keys.Escape && (box.Text.Length > 0 || openFolder != null)) { box.Text = ""; openFolder = null; Invalidate(); e.Handled = true; e.SuppressKeyPress = true; }
    };
    MouseMove += (s, e) => { mouse = e.Location; bool on = false; foreach (var h in hits) if (h.Key.Contains(e.Location)) on = true; Cursor = on ? Cursors.Hand : Cursors.Default; Invalidate(); };
    MouseUp += (s, e) => {
      if (e.Button == MouseButtons.Right) { foreach (var h in new List<KeyValuePair<Rectangle, Action>>(rhits)) if (h.Key.Contains(e.Location)) { h.Value(); Invalidate(); return; } return; }
      if (e.Button != MouseButtons.Left) return; foreach (var h in new List<KeyValuePair<Rectangle, Action>>(hits)) if (h.Key.Contains(e.Location)) { h.Value(); Invalidate(); return; } };
    LoadPins(); TaskMenus.PinToLauncher = PinTarget;
    var t = new Thread(() => { var a = ShellX.AllApps(); try { BeginInvoke((Action)(() => { all = a; Invalidate(); })); } catch { all = a; } }); t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start();
  }
  void LoadPins() {
    pins.Clear();
    try {
      var d = State.Parse(File.ReadAllText(Path.Combine(App.Dir, "pins.json")));
      foreach (var x in State.L(d, "items")) {
        if (State.S(x, "folder") != null) { var f = new Pin { Folder = State.S(x, "folder"), Name = State.S(x, "folder"), Items = new List<Pin>() }; foreach (var y in State.L(x, "items")) f.Items.Add(new Pin { Name = State.S(y, "name"), Target = State.S(y, "target") }); pins.Add(f); }
        else pins.Add(new Pin { Name = State.S(x, "name"), Target = State.S(x, "target") });
      }
    } catch (Exception e) { Feed.Add(DateTime.Now, "ERR", "pins.json: " + e.Message, true); }
    foreach (var pn in pins) {   // warm the icon cache so the APPS page opens with icons already there
      if (pn.Items != null) { for (int i = 0; i < Math.Min(4, pn.Items.Count); i++) if (pn.Items[i].Target != null) ShellX.Prefetch(ShellX.Parsing(pn.Items[i].Target), 32); }
      else if (pn.Target != null) ShellX.Prefetch(ShellX.Parsing(pn.Target), 48);
    }
  }
  // ---- pin editing (right-click a tile or a search result); saved straight back to pins.json
  string PinsPath { get { return Path.Combine(App.Dir, "pins.json"); } }
  void SavePins() {
    try {
      Dictionary<string, object> d = null; try { d = State.Parse(File.ReadAllText(PinsPath)); } catch { }
      if (d == null) d = new Dictionary<string, object>();
      var items = new List<object>();
      foreach (var p in pins) {
        if (p.Folder != null) { var kids = new List<object>(); foreach (var k in p.Items) kids.Add(new Dictionary<string, object> { { "name", k.Name }, { "target", k.Target } });
          items.Add(new Dictionary<string, object> { { "folder", p.Folder }, { "items", kids } }); }
        else items.Add(new Dictionary<string, object> { { "name", p.Name }, { "target", p.Target } });
      }
      d["items"] = items;   // "note" and "places" are kept as they were
      File.WriteAllText(PinsPath, Settings.Pretty(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(d)), new System.Text.UTF8Encoding(false));
    } catch (Exception e) { Feed.Add(DateTime.Now, "ERR", "save pins: " + e.Message, true); }
    Invalidate();
  }
  List<Pin> ListOf(Pin p) { if (pins.Contains(p)) return pins; foreach (var f in pins) if (f.Folder != null && f.Items.Contains(p)) return f.Items; return null; }
  void Shift(Pin p, int by) { var l = ListOf(p); int i = l.IndexOf(p), j = i + by; if (j < 0 || j >= l.Count) return; l.RemoveAt(i); l.Insert(j, p); SavePins(); }
  void Unpin(Pin p) { var l = ListOf(p); l.Remove(p); DropEmptyFolders(); SavePins(); Feed.Add(DateTime.Now, "APP", "unpinned " + p.Name.ToLower()); }
  void DropEmptyFolders() { pins.RemoveAll(f => f.Folder != null && f.Items.Count == 0); if (openFolder != null && !pins.Exists(f => f.Folder == openFolder)) openFolder = null; }
  void ToFolder(Pin p, string folder) {
    ListOf(p).Remove(p);
    if (folder == null) pins.Add(p);
    else { var f = pins.Find(x => x.Folder == folder); if (f == null) { f = new Pin { Folder = folder, Name = folder, Items = new List<Pin>() }; pins.Add(f); } f.Items.Add(p); }
    DropEmptyFolders(); SavePins();
  }
  public void PinTarget(string name, string target) {
    foreach (var p in pins) if (p.Target == target) return;
    pins.Add(new Pin { Name = name, Target = target }); SavePins(); Feed.Add(DateTime.Now, "APP", "pinned " + name.ToLower());
  }
  ContextMenuStrip NewMenu() {
    var m = new ContextMenuStrip { ShowImageMargin = false, BackColor = Th.Panel, ForeColor = Th.Text, Font = Th.F(9.5f), Renderer = new OpsMenuRenderer() };
    return m;
  }
  ShellMenu shell;
  // Open, Run as administrator (when Windows offers it) and everything else Windows has for this app
  void AppItems(ContextMenuStrip m, string name, string target) {
    if (shell != null) shell.Dispose();
    var owner = FindForm() != null ? FindForm().Handle : Handle;
    shell = ShellMenu.For(ShellX.Parsing(target), owner, (ModifierKeys & Keys.Shift) != 0);   // Shift+right-click adds Windows' extended commands
    var op = m.Items.Add("Open", null, (s, e) => Run(target)); op.Font = new Font(op.Font, FontStyle.Bold);
    if (shell == null || shell.Find("runas") != null) m.Items.Add("Run as administrator", null, (s, e) => RunAdmin(name, target));
    m.Items.Add(new ToolStripSeparator()); int n = m.Items.Count;
    Action ran = () => { box.Text = ""; openFolder = null; if (Launched != null) Launched(); };
    if (shell != null) shell.AddTo(m.Items, owner, ran);
    int bang = target.IndexOf('!');   // Store apps (PackageFamily!App): Windows' settings page for the app, like Start
    if (target.StartsWith("app:") && bang > 4) m.Items.Add("App settings", null, (s, e) => { ran(); App.OpenUrl("ms-settings:appsfeatures-app?" + target.Substring(4, bang - 4)); });
    if (m.Items.Count == n) m.Items.RemoveAt(n - 1);
  }
  void PinMenu(Pin p) {
    var m = NewMenu(); var l = ListOf(p); int i = l.IndexOf(p);
    if (p.Folder == null) AppItems(m, p.Name, p.Target);
    else m.Items.Add("Open folder", null, (s, e) => { openFolder = p.Folder; Invalidate(); });
    m.Items.Add(new ToolStripSeparator());
    m.Items.Add("‹  Move left", null, (s, e) => Shift(p, -1)).Enabled = i > 0;
    m.Items.Add("Move right  ›", null, (s, e) => Shift(p, 1)).Enabled = i < l.Count - 1;
    m.Items.Add("Rename…", null, (s, e) => { var n = Ask(p.Folder != null ? "Folder name" : "Pin name", p.Folder ?? p.Name); if (n == null) return;
      if (p.Folder != null) { if (openFolder == p.Folder) openFolder = n; p.Folder = n; p.Name = n; } else p.Name = n; SavePins(); });
    if (p.Folder == null) {
      var fm = new ToolStripMenuItem("Move to folder") { ForeColor = Th.Text };
      foreach (var f in pins) if (f.Folder != null && !f.Items.Contains(p)) { var fn = f.Folder; fm.DropDownItems.Add(fn, null, (s, e) => ToFolder(p, fn)); }
      fm.DropDownItems.Add("New folder…", null, (s, e) => { var n = Ask("New folder name", ""); if (n != null) ToFolder(p, n); });
      if (l != pins) fm.DropDownItems.Add("Out of folder", null, (s, e) => ToFolder(p, null));
      foreach (ToolStripItem it in fm.DropDownItems) it.ForeColor = Th.Text;
      ((ToolStripDropDownMenu)fm.DropDown).ShowImageMargin = false; fm.DropDown.BackColor = Th.Panel;
      m.Items.Add(fm);
    }
    m.Items.Add(new ToolStripSeparator());
    var un = m.Items.Add(p.Folder != null ? "Remove folder (" + p.Items.Count + " pins)" : "Unpin", null, (s, e) => {
      if (p.Folder != null && p.Items.Count > 0 && MessageBox.Show(FindForm(), "Remove the folder \"" + p.Folder + "\" and its " + p.Items.Count + " pins?", "OPS Bar", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
      Unpin(p); });
    un.ForeColor = Th.Bad;
    m.Show(this, new Point(Zm.P(mouse.X), Zm.P(mouse.Y)));
  }
  void ResultMenu(string name, string target) {
    var m = NewMenu(); bool already = pins.Exists(p => p.Target == target) || pins.Exists(f => f.Folder != null && f.Items.Exists(k => k.Target == target));
    AppItems(m, name, target); m.Items.Add(new ToolStripSeparator());
    m.Items.Add(already ? "Already pinned" : "Pin to launcher", null, (s, e) => { PinTarget(name, target); box.Text = ""; }).Enabled = !already;
    m.Show(this, new Point(Zm.P(mouse.X), Zm.P(mouse.Y)));
  }
  string Ask(string label, string value) {
    using (var f = new Form { Text = "OPS Bar", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(360, 110), TopMost = true, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, BackColor = Th.Bg, ForeColor = Th.Text, Font = Th.F(9.5f) }) {
      var lb = new Label { Text = label, Left = 14, Top = 12, AutoSize = true, ForeColor = Th.AmberDim };
      var tb = new TextBox { Text = value, Left = 14, Top = 36, Width = 332, BackColor = Th.Panel, ForeColor = Th.Text, BorderStyle = BorderStyle.FixedSingle };
      var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = 190, Top = 72, Width = 75, FlatStyle = FlatStyle.Flat, ForeColor = Th.Amber };
      var cn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = 271, Top = 72, Width = 75, FlatStyle = FlatStyle.Flat };
      f.Controls.AddRange(new Control[] { lb, tb, ok, cn }); f.AcceptButton = ok; f.CancelButton = cn;
      if (f.ShowDialog(FindForm()) != DialogResult.OK) return null;
      var v = tb.Text.Trim(); return v.Length == 0 ? null : v;
    }
  }
  public void FocusSearch() { box.Text = ""; openFolder = null; sel = 0; box.Focus(); Invalidate(); }
  void Run(string target) { ShellX.Launch(target); box.Text = ""; openFolder = null; if (Launched != null) Launched(); }
  void RunAdmin(string name, string target) { ShellX.LaunchAdmin(name, target); box.Text = ""; openFolder = null; if (Launched != null) Launched(); }
  List<string[]> Results() {
    var q = box.Text.Trim(); var r = new List<string[]>(); if (q.Length == 0 || all == null) return r;
    foreach (var a in all) if (a[0].StartsWith(q, StringComparison.OrdinalIgnoreCase)) r.Add(a);
    foreach (var a in all) if (!a[0].StartsWith(q, StringComparison.OrdinalIgnoreCase) && a[0].IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) r.Add(a);
    return r;
  }
  protected override void OnResize(EventArgs e) { base.OnResize(e); box.Width = Zm.P(Math.Max(200, LW - 120)); }
  void Tile(Graphics g, Rectangle r, string name, Bitmap icon, Action click, bool folder, List<Pin> kids) {
    bool hov = r.Contains(mouse);
    using (var b = new SolidBrush(hov ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(14, 255, 255, 255))) g.FillRectangle(b, r);
    using (var p = new Pen(hov ? Th.AmberDim : Th.Line)) g.DrawRectangle(p, r);
    if (folder) {   // 2x2 mini icons like the Start menu folder tile
      for (int i = 0; i < Math.Min(4, kids.Count); i++) { var ic = ShellX.Icon(ShellX.Parsing(kids[i].Target), 32); if (ic != null) g.DrawImage(ic, new Rectangle(r.Left + r.Width / 2 - 26 + (i % 2) * 28, r.Top + 10 + (i / 2) * 26, 24, 24)); }
      using (var p = new Pen(Th.AmberDim)) { g.DrawLine(p, r.Left + 4, r.Top + 4, r.Left + 12, r.Top + 4); g.DrawLine(p, r.Left + 4, r.Top + 4, r.Left + 4, r.Top + 12); }
    } else if (icon != null) { int isz = r.Height >= 90 ? 40 : 30, it = r.Height >= 90 ? 12 : 9; g.DrawImage(icon, new Rectangle(r.Left + r.Width / 2 - isz / 2, r.Top + it, isz, isz)); }
    var sf = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
    using (var b = new SolidBrush(folder ? Th.Amber : Th.Text)) g.DrawString(folder ? name.ToUpper() + "  [" + kids.Count + "]" : name, Term.Small, b, new RectangleF(r.Left + 4, r.Bottom - 26, r.Width - 8, 18), sf);
    hits.Add(new KeyValuePair<Rectangle, Action>(r, click));
  }
  void TileFor(Graphics g, Rectangle r, Pin p) {
    var pp = p;
    if (p.Folder != null) Tile(g, r, p.Folder, null, () => { openFolder = pp.Folder; }, true, p.Items);
    else Tile(g, r, p.Name, ShellX.Icon(ShellX.Parsing(p.Target), 48), () => Run(pp.Target), false, null);
    rhits.Add(new KeyValuePair<Rectangle, Action>(r, () => PinMenu(pp)));
  }
  protected override void OnPaint(PaintEventArgs e) {
    var g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; g.InterpolationMode = InterpolationMode.HighQualityBicubic; hits.Clear(); rhits.Clear(); ZoomG(g);
    int W = LW, H = LH;
    // search line
    var sr = new Rectangle(16, 12, W - 32, 40); using (var b = new SolidBrush(Color.FromArgb(14, 14, 14))) g.FillRectangle(b, sr); using (var p = new Pen(box.Focused ? Th.AmberDim : Th.Line)) g.DrawRectangle(p, sr);
    Term.Text(g, ">", Th.F(14f, true), Th.Amber, 30, 20);
    if (box.Text.Length == 0) Term.Text(g, "type to search apps ...", Th.F(12f), Th.Muted, 56, 22);
    box.Top = Zm.P(22); box.Left = Zm.P(54);
    int y = 70;
    var res = Results();
    if (box.Text.Trim().Length > 0) {
      Term.Text(g, "// RESULTS  " + res.Count + (all == null ? "  (indexing...)" : ""), Term.Head, Th.AmberDim, 18, y); y += 22;
      for (int i = 0; i < res.Count && y < H - 70; i++) {
        var r = new Rectangle(16, y, W - 32, 34); bool s = i == Math.Min(sel, res.Count - 1);
        if (s || r.Contains(mouse)) using (var b = new SolidBrush(Color.FromArgb(s ? 36 : 20, 255, 255, 255))) g.FillRectangle(b, r);
        var ic = ShellX.Icon(ShellX.Parsing(res[i][1]), 32); if (ic != null) g.DrawImage(ic, new Rectangle(26, y + 5, 24, 24));
        Term.Text(g, res[i][0], Term.Body, s ? Th.Amber : Th.Text, 62, y + 9); if (s) Term.RText(g, "ENTER ↵", Term.Tiny, Th.Muted, W - 28, y + 11);
        string tg = res[i][1], nm = res[i][0]; hits.Add(new KeyValuePair<Rectangle, Action>(r, () => Run(tg))); rhits.Add(new KeyValuePair<Rectangle, Action>(r, () => ResultMenu(nm, tg))); y += 36;
      }
    } else {
      List<Pin> show = pins; string title = "// PINNED";
      if (openFolder != null) foreach (var p in pins) if (p.Folder == openFolder) { show = p.Items; title = "// " + p.Folder.ToUpper(); }
      Term.Text(g, title, Term.Head, Th.AmberDim, 18, y);
      if (openFolder == null) Term.RText(g, show.Count == 0 ? "search an app, right-click it → pin" : "right-click a tile to edit", Term.Tiny, Th.Muted, W - 18, y + 2);
      if (openFolder != null) { var br = new Rectangle(W - 110, y - 4, 92, 22); using (var p = new Pen(Th.Line)) g.DrawRectangle(p, br); Term.Text(g, "‹ BACK", Term.Small, Th.Text, br.Left + 18, br.Top + 3); hits.Add(new KeyValuePair<Rectangle, Action>(br, () => { openFolder = null; })); }
      y += 26;
      int tw = 132, th = 92, gap = 10, cols = Math.Max(1, (W - 32 + gap) / (tw + gap)), i = 0;
      int rowsNeeded = (show.Count + cols - 1) / cols, rowsFit = Math.Max(1, (H - 60 - y + gap) / (th + gap));
      if (rowsNeeded > rowsFit) { tw = 108; th = 72; cols = Math.Max(1, (W - 32 + gap) / (tw + gap)); }   // compact tiles on short screens
      foreach (var p in show) {
        var r = new Rectangle(16 + (i % cols) * (tw + gap), y + (i / cols) * (th + gap), tw, th); if (r.Bottom > H - 60) break;
        TileFor(g, r, p); i++;
      }
    }
    // power row
    int py = H - 46; using (var p = new Pen(Th.Line)) g.DrawLine(p, 16, py - 8, W - 16, py - 8);
    var acts = new[] { new[] { "LOCK", "lock" }, new[] { "SLEEP", "sleep" }, new[] { "RESTART", "restart" }, new[] { "SHUT DOWN", "shutdown" } };
    int bx = W - 16;
    for (int k = acts.Length - 1; k >= 0; k--) {
      string lbl = confirm == acts[k][1] && (DateTime.Now - confirmAt).TotalSeconds < 4 ? "CONFIRM?" : acts[k][0]; int w = (int)g.MeasureString(lbl, Term.Small).Width + 24; bx -= w;
      var r = new Rectangle(bx, py, w, 28); bool hov = r.Contains(mouse), danger = lbl == "CONFIRM?";
      using (var b = new SolidBrush(danger ? Color.FromArgb(160, Th.Bad) : hov ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(10, 255, 255, 255))) g.FillRectangle(b, r);
      using (var p = new Pen(danger ? Th.Bad : Th.Line)) g.DrawRectangle(p, r); Term.Text(g, lbl, Term.Small, danger ? Color.White : Th.Text, r.Left + 12, r.Top + 7);
      string act = acts[k][1]; hits.Add(new KeyValuePair<Rectangle, Action>(r, () => Power(act))); bx -= 8;
    }
    string who = Environment.UserName.ToUpper() + " @ " + Environment.MachineName.ToUpper();
    if (18 + g.MeasureString(who, Term.Small).Width + 12 < bx) Term.Text(g, who, Term.Small, Th.Muted, 18, py + 8);
  }
  [DllImport("user32.dll")] static extern bool LockWorkStation();
  [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
  void Power(string act) {
    if ((act == "restart" || act == "shutdown") && !(confirm == act && (DateTime.Now - confirmAt).TotalSeconds < 4)) { confirm = act; confirmAt = DateTime.Now; return; }   // click twice
    confirm = null; if (Launched != null) Launched();
    if (act == "lock") LockWorkStation();
    else if (act == "sleep") SetSuspendState(false, false, false);
    else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("shutdown.exe", act == "restart" ? "/r /t 0" : "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
  }
}

// ------------------------------------------------------------------ FILES: the real Explorer view (ExplorerBrowser), with quick places
[ComImport, Guid("dfd3b6b5-c10c-4be9-85f6-a66969f402f6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IExplorerBrowser {
  [PreserveSig] int Initialize(IntPtr hwndParent, ref EB_RECT prc, ref FOLDERSETTINGS pfs);
  [PreserveSig] int Destroy();
  [PreserveSig] int SetRect(IntPtr phdwp, EB_RECT rcBrowser);
  [PreserveSig] int SetPropertyBag([MarshalAs(UnmanagedType.LPWStr)] string bag);
  [PreserveSig] int SetEmptyText([MarshalAs(UnmanagedType.LPWStr)] string text);
  [PreserveSig] int SetFolderSettings(ref FOLDERSETTINGS pfs);
  [PreserveSig] int Advise(IntPtr psbe, out uint cookie);
  [PreserveSig] int Unadvise(uint cookie);
  [PreserveSig] int SetOptions(int flags);
  [PreserveSig] int GetOptions(out int flags);
  [PreserveSig] int BrowseToIDList(IntPtr pidl, uint flags);
  [PreserveSig] int BrowseToObject([MarshalAs(UnmanagedType.IUnknown)] object punk, uint flags);
  [PreserveSig] int FillFromObject([MarshalAs(UnmanagedType.IUnknown)] object punk, int flags);
  [PreserveSig] int RemoveAll();
  [PreserveSig] int GetCurrentView(ref Guid riid, out IntPtr ppv);
}
[StructLayout(LayoutKind.Sequential)] struct EB_RECT { public int L, T, R, B; }
[StructLayout(LayoutKind.Sequential)] struct FOLDERSETTINGS { public int ViewMode; public int fFlags; }
[ComImport, Guid("71f96385-ddd6-48d3-a0c1-ae06e8b055fb")] class ExplorerBrowserCo { }
[ComImport, Guid("cde725b0-ccc9-4519-917e-325d72fab4ce"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IFolderView { [PreserveSig] int GetCurrentViewMode(out int m); [PreserveSig] int SetCurrentViewMode(int m); [PreserveSig] int GetFolder(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv); }
[ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IShellItemX { [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv); [PreserveSig] int GetParent(out IShellItemX ppsi); [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name); }

public class FilesPane : ZControl {
  // dark mode for the hosted Explorer view: uxtheme's (undocumented, but what Explorer itself uses) app-mode switch
  [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
  [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();
  [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);
  delegate bool EnumChild(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumChild f, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  static bool darkSet;
  void DarkenChildren() {
    EnumChildWindows(host.Handle, (h, l) => { var sb = new System.Text.StringBuilder(64); GetClassName(h, sb, 64); var c = sb.ToString();
      SetWindowTheme(h, c == "SysListView32" || c == "DirectUIHWND" ? "DarkMode_ItemsView" : "DarkMode_Explorer", null); return true; }, IntPtr.Zero);
  }
  [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr pbc, out IntPtr pidl, uint sfgao, out uint attrs);
  [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr p);
  string shownPath = ""; List<string> history = new List<string>(); bool backNav;
  IShellItemX CurrentItem() {
    try { var iid = typeof(IFolderView).GUID; IntPtr pv; if (eb.GetCurrentView(ref iid, out pv) != 0 || pv == IntPtr.Zero) return null;
      var fv = (IFolderView)Marshal.GetObjectForIUnknown(pv); Marshal.Release(pv); var sid = typeof(IShellItemX).GUID; object o; if (fv.GetFolder(ref sid, out o) != 0) return null; return (IShellItemX)o; } catch { return null; }
  }
  static string SiName(IShellItemX si, uint sigdn) { IntPtr p; if (si == null || si.GetDisplayName(sigdn, out p) != 0) return null; var s = Marshal.PtrToStringUni(p); CoTaskMemFree(p); return s; }
  void Track() {
    var si = CurrentItem(); var parse = SiName(si, 0x80028000); if (parse == null) return;   // SIGDN_DESKTOPABSOLUTEPARSING
    if (parse != shownPath) { if (!backNav && shownPath != "") history.Add(shownPath); backNav = false; shownPath = parse; label = SiName(si, 0x80058000) ?? SiName(si, 0) ?? parse; Invalidate(new Rectangle(0, 0, Width, Zm.P(44))); }
  }
  string label = "";
  public event Action OpenedOutside;
  void OpenExplorer() {   // a separate, normal Explorer window at the folder shown here; the hub then gets out of the way
    try {
      string arg = shownPath == "" ? "" : shownPath.StartsWith("::") ? "shell:" + shownPath : "\"" + shownPath + "\"";
      System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", arg) { UseShellExecute = true });
      if (OpenedOutside != null) OpenedOutside();
    } catch (Exception e) { Feed.Add(DateTime.Now, "ERR", "explorer: " + e.Message, true); }
  }
  void Back() { if (history.Count == 0) return; var p = history[history.Count - 1]; history.RemoveAt(history.Count - 1); backNav = true; Go(p); }
  void Up() { var si = CurrentItem(); if (si == null) return; IShellItemX parent; if (si.GetParent(out parent) == 0 && parent != null) { var p = SiName(parent, 0x80028000); if (p != null) Go(p); } }
  IExplorerBrowser eb; Panel host; List<KeyValuePair<Rectangle, string>> places = new List<KeyValuePair<Rectangle, string>>(); string current = "shell:Downloads"; Point mouse;
  List<string[]> placeList = new List<string[]>();
  public FilesPane() {
    DoubleBuffered = true; BackColor = Th.Bg;
    host = new Panel { BackColor = Color.FromArgb(20, 20, 20) }; Controls.Add(host);
    host.Resize += (s, e) => { if (eb != null) eb.SetRect(IntPtr.Zero, new EB_RECT { L = 0, T = 0, R = host.Width, B = host.Height }); };
    MouseMove += (s, e) => { mouse = e.Location; Invalidate(new Rectangle(0, 0, Width, Zm.P(76))); };
    MouseUp += (s, e) => { foreach (var p in places) if (p.Key.Contains(e.Location)) { if (p.Value == "@explorer") OpenExplorer(); else if (p.Value == "@back") Back(); else if (p.Value == "@up") Up(); else Go(p.Value); return; } };
    try { var d = State.Parse(File.ReadAllText(Path.Combine(App.Dir, "pins.json"))); foreach (var x in State.L(d, "places")) placeList.Add(new[] { State.S(x, "name"), State.S(x, "path") }); } catch { }
  }
  protected override void OnResize(EventArgs e) { base.OnResize(e); host.Bounds = new Rectangle(0, Zm.P(76), Width, Math.Max(10, Height - Zm.P(76))); }
  public void Ensure() {
    if (eb != null) return;
    try {
      if (!darkSet) { try { SetPreferredAppMode(2); FlushMenuThemes(); } catch { } darkSet = true; }   // 2 = force dark
      eb = (IExplorerBrowser)new ExplorerBrowserCo();
      var rc = new EB_RECT { L = 0, T = 0, R = host.Width, B = host.Height }; var fs = new FOLDERSETTINGS { ViewMode = 4, fFlags = 0 };   // details view
      eb.Initialize(host.Handle, ref rc, ref fs);
      eb.SetOptions(0x8);   // EBO_NOBORDER; no frames: the nav tree + command bar ignore dark mode, we draw our own back/up/path
      Go(current); DarkenChildren();
      var t = new System.Windows.Forms.Timer { Interval = 600 }; t.Tick += (s2, e2) => { if (!Visible) return; DarkenChildren(); Track(); }; t.Start();   // new child views appear as you browse; follow the folder
    } catch (Exception ex) { Feed.Add(DateTime.Now, "ERR", "files pane: " + ex.Message, true); eb = null; }
  }
  public void Go(string path) {
    current = path; if (eb == null) return;
    IntPtr pidl; uint a; if (SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, out a) == 0) { eb.BrowseToIDList(pidl, 0); CoTaskMemFree(pidl); }
    Invalidate();
  }
  void Btn(Graphics g, ref int x, int y, string t, string val, bool on) {
    int w = (int)g.MeasureString(t, Term.Small).Width + 20; var r = new Rectangle(x, y, w, 26); bool hov = r.Contains(mouse);
    using (var b = new SolidBrush(on ? Color.FromArgb(40, 255, 255, 255) : hov ? Color.FromArgb(22, 255, 255, 255) : Color.FromArgb(8, 255, 255, 255))) g.FillRectangle(b, r);
    using (var pen = new Pen(on ? Th.AmberDim : Th.Line)) g.DrawRectangle(pen, r); Term.Text(g, t, Term.Small, on ? Th.Amber : Th.Text, x + 10, y + 6);
    places.Add(new KeyValuePair<Rectangle, string>(r, val)); x += w + 6;
  }
  protected override void OnPaint(PaintEventArgs e) {
    var g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; places.Clear(); int x = 0; ZoomG(g);
    Btn(g, ref x, 6, "‹ BACK", "@back", false); Btn(g, ref x, 6, "↑ UP", "@up", false);
    var pr = new Rectangle(x, 6, LW - x - 1, 26); using (var b = new SolidBrush(Color.FromArgb(14, 14, 14))) g.FillRectangle(b, pr); using (var pen = new Pen(Th.Line)) g.DrawRectangle(pen, pr);
    Term.Text(g, "> " + Term.Cut(shownPath.StartsWith("::") ? label : shownPath, Math.Max(10, pr.Width / 8)), Term.Small, Th.Amber, pr.Left + 10, pr.Top + 6);
    x = 0; var all = new List<string[]>(placeList); all.Add(new[] { "OPEN IN EXPLORER ↗", "@explorer" });
    foreach (var p in all) Btn(g, ref x, 40, p[0].ToUpper(), p[1], p[1] == current && p[1].StartsWith("shell:") ? false : string.Equals(p[1].TrimEnd('\\'), shownPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

  }
}

// ------------------------------------------------------------------ DOCK: pin windows into OPS (2026-11-22)
// A pinned window leaves the OPS taskbar, is parked off-screen (still running/rendering), shows as a live DWM thumbnail
// in the ■ DOCK tab, and can be opened inside the viewport. Unpin restores its original placement. Pinned process names
// are remembered (dock.json) and auto-pinned when they open again.
public class DockItem { public IntPtr Hwnd; public string Title, Proc; public byte[] Placement; public string FocusClass, FocusName; }
public static class Docker {
  [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, byte[] wp);
  [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h, byte[] wp);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
  [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  public static List<DockItem> Items = new List<DockItem>(); public static List<string> Procs = new List<string>();
  public static List<string> ClickFocus = new List<string>();   // optional per app: also click in the middle (UI Automation focus restore is the default)
  public static IntPtr Shown = IntPtr.Zero; public static event Action Changed;
  public static event Action SentBack;   // the open window was minimised -> it went back to its dock tile
  static string File_ { get { return Path.Combine(App.Dir, "dock.json"); } }
  public static void Load() { try { var d = State.Parse(File.ReadAllText(File_)); foreach (var p in State.L(d, "procs")) Procs.Add(p.ToString()); if (State.V(d, "clickFocus") != null) { ClickFocus.Clear(); foreach (var p in State.L(d, "clickFocus")) ClickFocus.Add(p.ToString()); } } catch { } }
  static string J(List<string> l) { return "[" + string.Join(",", l.ConvertAll(p => "\"" + p.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"").ToArray()) + "]"; }
  static void Save() { try { File.WriteAllText(File_, "{\"procs\":" + J(Procs) + ",\"clickFocus\":" + J(ClickFocus) + "}"); } catch { } }
  public static bool AutoClick(string proc) { return proc != null && ClickFocus.Contains(proc); }
  public static void ToggleAutoClick(string proc) { if (proc == null) return; if (!ClickFocus.Remove(proc)) ClickFocus.Add(proc); Save(); if (Changed != null) Changed(); }
  public static bool IsPinned(IntPtr h) { foreach (var i in Items) if (i.Hwnd == h) return true; return false; }
  public static string ProcOf(IntPtr h) { try { int pid; GetWindowThreadProcessId(h, out pid); return System.Diagnostics.Process.GetProcessById(pid).ProcessName; } catch { return null; } }
  public static DockItem Find(IntPtr h) { foreach (var i in Items) if (i.Hwnd == h) return i; return null; }
  static Rectangle ParkRect(IntPtr h) { var v = SystemInformation.VirtualScreen; return new Rectangle(v.Right + 400, v.Top + 100, 0, 0); }
  public static void Pin(IntPtr h, bool remember) {
    if (IsPinned(h) || !IsWindow(h)) return;
    { RECTD wr; GetWindowRect(h, out wr); var v = SystemInformation.VirtualScreen;   // stranded in the parking area (e.g. after a crash)? bring it back first
      if (wr.L >= v.Right || wr.R <= v.Left || wr.T >= v.Bottom || wr.B <= v.Top) { var pa = Screen.PrimaryScreen.WorkingArea; int w = Math.Min(wr.R - wr.L, pa.Width - 100), hh = Math.Min(wr.B - wr.T, pa.Height - 100);
        SetWindowPos(h, IntPtr.Zero, pa.Left + (pa.Width - w) / 2, pa.Top + (pa.Height - hh) / 2, w, hh, 0x4 | 0x10); } }
    var it = new DockItem { Hwnd = h, Title = Tasks.Title(h), Proc = ProcOf(h), Placement = new byte[44] };
    BitConverter.GetBytes(44).CopyTo(it.Placement, 0); GetWindowPlacement(h, it.Placement);
    Items.Add(it); CaptureFocus(h); if (remember && it.Proc != null && !Procs.Contains(it.Proc)) { Procs.Add(it.Proc); Save(); }
    Park(h); Feed.Add(DateTime.Now, "DOCK", "pinned " + Term.Cut(it.Title, 30).ToLower()); if (Changed != null) Changed();
  }
  public static void Park(IntPtr h) {   // off-screen, normal (not minimised: minimised windows stop drawing and the live preview freezes)
    if (Shown == h) CaptureFocus(h);
    if (IsIconic(h) || IsZoomed(h)) ShowWindow(h, 4);   // SW_SHOWNOACTIVATE = restore without stealing focus
    var r = ParkRect(h); SetWindowPos(h, new IntPtr(-2), r.X, r.Y, 0, 0, 0x1 | 0x10);   // HWND_NOTOPMOST, keep size, no activate
    if (Shown == h) Shown = IntPtr.Zero;
  }
  public static Rectangle ShownRect;
  [DllImport("user32.dll")] static extern void keybd_event(byte v, byte s, uint f, UIntPtr e);
  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECTD r);
  [StructLayout(LayoutKind.Sequential)] public struct RECTD { public int L, T, R, B; }
  delegate bool EnumChild(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumChild f, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
  [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
  [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  // Remember which element inside the window had keyboard focus (e.g. Termix's "Terminal input"), so opening it from the
  // dock can put focus straight back there: no click needed. Electron apps otherwise end up with focus on the page itself.
  public static void CaptureFocus(IntPtr h) {
    var it = Find(h); if (it == null) return;
    try { int pid; GetWindowThreadProcessId(h, out pid); var fe = System.Windows.Automation.AutomationElement.FocusedElement; if (fe == null) return;
      var c = fe.Current; if (c.ProcessId != pid) return;
      if (c.ControlType == System.Windows.Automation.ControlType.Document || c.ControlType == System.Windows.Automation.ControlType.Window) return;   // nothing specific
      it.FocusClass = c.ClassName; it.FocusName = c.Name; App.Diag("dock: remembered focus in " + it.Proc + ": " + c.ClassName + " / " + c.Name);
    } catch { }
  }
  static void RestoreFocus(IntPtr h) {
    var it = Find(h); if (it == null) return;
    string cls = it.FocusClass, name = it.FocusName;
    if (string.IsNullOrEmpty(cls) && it.Proc == "Termix") { cls = "xterm-helper-textarea"; name = null; }   // sensible default for Termix
    if (string.IsNullOrEmpty(cls) && string.IsNullOrEmpty(name)) return;
    var th = new Thread(() => {
      try {
        var root = System.Windows.Automation.AutomationElement.FromHandle(h);
        System.Windows.Automation.Condition cond = new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ClassNameProperty, cls ?? "");
        if (string.IsNullOrEmpty(cls)) cond = new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty, name);
        var el = root.FindFirst(System.Windows.Automation.TreeScope.Descendants, cond);
        if (el == null && !string.IsNullOrEmpty(name)) el = root.FindFirst(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty, name));
        if (el != null) { el.SetFocus(); App.Diag("dock: focus restored in " + it.Proc); } else App.Diag("dock: focus target not found in " + it.Proc);
      } catch (Exception e) { App.Diag("dock: focus restore failed: " + e.Message); }
    }) { IsBackground = true }; th.Start();
  }
  public static void Focus(IntPtr h) {   // after the click that opened it has finished; Alt trick lifts the foreground lock
    var t = new System.Windows.Forms.Timer { Interval = 180 }; t.Tick += (s, e) => { t.Stop(); t.Dispose();
      keybd_event(0x12, 0, 0, new UIntPtr(0x0F5C)); SetForegroundWindow(h); keybd_event(0x12, 0, 2, new UIntPtr(0x0F5C)); Tasks.Activate(h, false);
      FocusContent(h); RestoreFocus(h);
      var it = Find(h); if (it != null && AutoClick(it.Proc)) ClickCenter(h); }; t.Start();
  }
  [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [StructLayout(LayoutKind.Sequential)] struct MOUSEIN { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct INPUTM { public uint type; public MOUSEIN mi; }
  [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUTM[] i, int size);
  static void ClickCenter(IntPtr h) {
    // one real click in the middle of the window. The click carries its own absolute position (a plain click uses wherever the
    // pointer is when Windows gets round to it, and we used to move the pointer back too early); pointer restored afterwards.
    RECTD r; if (!GetWindowRect(h, out r)) return; Point back; GetCursorPos(out back);
    var v = SystemInformation.VirtualScreen; int x = (r.L + r.R) / 2, y = r.T + (r.B - r.T) * 2 / 3;
    int ax = (int)((x - v.Left) * 65535.0 / (v.Width - 1)), ay = (int)((y - v.Top) * 65535.0 / (v.Height - 1));
    uint abs = 0x8000 | 0x4000 | 0x1;   // ABSOLUTE | VIRTUALDESK | MOVE
    var inp = new[] { new INPUTM { type = 0, mi = new MOUSEIN { dx = ax, dy = ay, flags = abs } }, new INPUTM { type = 0, mi = new MOUSEIN { dx = ax, dy = ay, flags = abs | 0x2, extra = new IntPtr(0x0F5C) } }, new INPUTM { type = 0, mi = new MOUSEIN { dx = ax, dy = ay, flags = abs | 0x4, extra = new IntPtr(0x0F5C) } } };
    SendInput(3, inp, Marshal.SizeOf(typeof(INPUTM)));
    var t = new System.Windows.Forms.Timer { Interval = 120 }; t.Tick += (s, e) => { t.Stop(); t.Dispose(); SetCursorPos(back.X, back.Y); }; t.Start();
  }
  // Chromium/Electron apps (Termix, Discord, browsers) keep keyboard focus in an inner render widget; activating the
  // outer frame doesn't always hand it down, so set focus on that child directly (attached to the app's input thread).
  static void FocusContent(IntPtr h) {
    IntPtr target = IntPtr.Zero;
    EnumChildWindows(h, (c, l) => { var sb = new System.Text.StringBuilder(64); GetClassName(c, sb, 64); if (sb.ToString() == "Chrome_RenderWidgetHostHWND") { target = c; return false; } return true; }, IntPtr.Zero);
    if (target == IntPtr.Zero) return;
    int pid; uint th = GetWindowThreadProcessId(target, out pid), me = GetCurrentThreadId();
    if (th == 0) return;
    AttachThreadInput(me, th, true); SetFocus(target); AttachThreadInput(me, th, false);
    SendMessage(h, 0x0006, new IntPtr(1), IntPtr.Zero);   // WM_ACTIVATE(WA_ACTIVE): Chromium restores its focused element on activation
  }
  public static void ShowIn(IntPtr h, Rectangle screenRect) {   // the real window, sized into the hub viewport and focused
    if (IsIconic(h)) ShowWindow(h, 4);
    Shown = h; ShownRect = screenRect; if (Changed != null) Changed();   // set first: the dock pane drops its live preview of this window (a window drawn inside a copy of itself = lag)
    SetWindowPos(h, new IntPtr(-1), screenRect.X, screenRect.Y, screenRect.Width, screenRect.Height, 0x40);   // TOPMOST over the hub, SHOWWINDOW
    Focus(h);
  }
  public static void Unpin(IntPtr h) { Unpin(h, null, false); }
  // dropAt: put its top-left there (dragged out of OPS); keep: leave it where the user dragged it
  public static void Unpin(IntPtr h, Point? dropAt, bool keep) {
    var it = Find(h); if (it == null) return; Items.Remove(it); if (Shown == h) Shown = IntPtr.Zero;
    if (it.Proc != null && Procs.Remove(it.Proc)) Save();
    if (App.HubForm != null && App.HubForm.Active) App.HubForm.Toggle();   // get the hub out of the way first
    if (IsWindow(h)) {
      SetWindowPos(h, new IntPtr(-2), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);   // no longer topmost
      if (!keep) {
        SetWindowPlacement(h, it.Placement);
        if (dropAt.HasValue) { RECTD r; GetWindowRect(h, out r); if (IsZoomed(h)) { ShowWindow(h, 9); GetWindowRect(h, out r); }
          SetWindowPos(h, IntPtr.Zero, dropAt.Value.X - (r.R - r.L) / 2, dropAt.Value.Y - 14, 0, 0, 0x1 | 0x4); }
      }
      Focus(h);
    }
    Feed.Add(DateTime.Now, "DOCK", "unpinned " + Term.Cut(it.Title, 30).ToLower()); if (Changed != null) Changed();
  }
  public static void Tick() {   // drop closed windows, refresh titles, auto-pin remembered apps
    bool ch = false;
    foreach (var it in new List<DockItem>(Items)) { if (!IsWindow(it.Hwnd)) { Items.Remove(it); if (Shown == it.Hwnd) Shown = IntPtr.Zero; ch = true; } else { var t = Tasks.Title(it.Hwnd); if (t != it.Title && t.Length > 0) { it.Title = t; ch = true; } } }
    if (Shown != IntPtr.Zero && IsWindow(Shown) && IsIconic(Shown)) {   // its own minimise button: back to the dock, not "dragged out"
      // (a minimised window reports its position as -32000,-32000, which used to look like the user had moved it away -> it got
      //  unpinned as a stuck minimised window)
      var hw = Shown; Park(hw); Feed.Add(DateTime.Now, "DOCK", "back to dock: " + Term.Cut(Tasks.Title(hw), 26).ToLower());
      if (SentBack != null) SentBack(); if (Changed != null) Changed(); return;
    }
    if (Shown != IntPtr.Zero && IsWindow(Shown)) {
      RECTD r; GetWindowRect(Shown, out r); var now = new Rectangle(r.L, r.T, r.R - r.L, r.B - r.T);
      if (Math.Abs(now.X - ShownRect.X) > 40 || Math.Abs(now.Y - ShownRect.Y) > 40) {   // moved by the user
        var inter = Rectangle.Intersect(now, ShownRect); if (inter.Width * inter.Height < now.Width * now.Height / 2) { var hw = Shown; Unpin(hw, null, true); return; }
      }
    }
    if (ch && Changed != null) Changed();
  }
  public static void UnpinAll() { foreach (var it in new List<DockItem>(Items)) { if (IsWindow(it.Hwnd)) { SetWindowPos(it.Hwnd, new IntPtr(-2), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); SetWindowPlacement(it.Hwnd, it.Placement); } } Items.Clear(); }
}

// ■ DOCK tab: live previews of pinned windows (DWM thumbnails drawn onto the hub window)
public class DockPane : ZControl {
  [StructLayout(LayoutKind.Sequential)] struct DRECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] struct PSIZE { public int x, y; }
  [StructLayout(LayoutKind.Sequential)] struct THUMBPROPS { public int dwFlags; public DRECT rcDestination; public DRECT rcSource; public byte opacity; public int fVisible; public int fSourceClientAreaOnly; }
  [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
  [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
  [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref THUMBPROPS p);
  [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out PSIZE size);
  Dictionary<IntPtr, IntPtr> thumbs = new Dictionary<IntPtr, IntPtr>();
  List<KeyValuePair<Rectangle, Action>> hits = new List<KeyValuePair<Rectangle, Action>>(); Point mouse;
  public Func<Form> Host; public event Action<IntPtr> OpenRequested;
  List<KeyValuePair<Rectangle, IntPtr>> cards = new List<KeyValuePair<Rectangle, IntPtr>>(); Point dragFrom; IntPtr dragHw; bool dragging;
  public DockPane() {
    DoubleBuffered = true; BackColor = Th.Bg;
    MouseMove += (s, e) => { mouse = e.Location; bool on = false; foreach (var h in hits) if (h.Key.Contains(e.Location)) on = true; Cursor = on ? Cursors.Hand : Cursors.Default; Invalidate(); };
    MouseDown += (s, e) => { dragFrom = e.Location; dragHw = IntPtr.Zero; foreach (var c in cards) if (c.Key.Contains(e.Location)) dragHw = c.Value; dragging = false; };
    MouseMove += (s, e) => { if (e.Button == MouseButtons.Left && dragHw != IntPtr.Zero && !dragging && (Math.Abs(e.X - dragFrom.X) + Math.Abs(e.Y - dragFrom.Y)) > 12) { dragging = true; Capture = true; } if (dragging) Cursor = LClient.Contains(e.Location) ? Cursors.SizeAll : Cursors.PanSouth; };
    MouseUp += (s, e) => {
      if (e.Button != MouseButtons.Left) return;
      if (dragging) { dragging = false; Capture = false; Cursor = Cursors.Default; var hw = dragHw; dragHw = IntPtr.Zero;
        if (!LClient.Contains(e.Location)) { var at = PhysToScreen(e.Location); Docker.Unpin(hw, at, false); } return; }   // dropped outside OPS = undock there
      foreach (var h in new List<KeyValuePair<Rectangle, Action>>(hits)) if (h.Key.Contains(e.Location)) { h.Value(); return; } };
    VisibleChanged += (s, e) => { if (!Visible) ClearThumbs(); else Invalidate(); };
    Docker.Changed += () => { if (Visible) Invalidate(); };
  }
  public void ClearThumbs() { foreach (var t in thumbs.Values) DwmUnregisterThumbnail(t); thumbs.Clear(); }
  protected override void OnPaint(PaintEventArgs e) {
    var g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; hits.Clear(); cards.Clear(); ZoomG(g);
    var items = Docker.Items; var host = Host != null ? Host() : null;
    Term.Text(g, "// PINNED WINDOWS  " + items.Count, Term.Head, Th.AmberDim, 16, 10);
    Term.Text(g, "pin: right-click an app on the OPS taskbar  //  undock: UNPIN, or drag a card out of OPS", Term.Small, Th.Muted, 220, 10);
    foreach (var h in new List<IntPtr>(thumbs.Keys)) if (!Docker.IsPinned(h) || h == Docker.Shown) { DwmUnregisterThumbnail(thumbs[h]); thumbs.Remove(h); }
    if (items.Count == 0) { Term.Text(g, "> nothing pinned yet", Term.Body, Th.Muted, 16, 44); return; }
    int cols = items.Count == 1 ? 1 : items.Count <= 4 ? 2 : 3, rows = (items.Count + cols - 1) / cols, gap = 14;
    int cw = (LW - 32 - (cols - 1) * gap) / cols, ch = Math.Min((LH - 50 - (rows - 1) * gap) / Math.Max(1, rows), (int)(cw * 0.66) + 60);
    for (int i = 0; i < items.Count; i++) {
      var it = items[i]; var r = new Rectangle(16 + (i % cols) * (cw + gap), 40 + (i / cols) * (ch + gap), cw, ch);
      bool hov = r.Contains(mouse);
      using (var b = new SolidBrush(Color.FromArgb(hov ? 26 : 12, 255, 255, 255))) g.FillRectangle(b, r); using (var p = new Pen(hov ? Th.AmberDim : Th.Line)) g.DrawRectangle(p, r);
      Term.Text(g, Term.Cut(it.Title, Math.Max(8, cw / 8 - 18)), Term.Small, Th.Text, r.Left + 10, r.Top + 8);
      var unr = new Rectangle(r.Right - 82, r.Top + 4, 74, 22); var opr = new Rectangle(unr.Left - 80, r.Top + 4, 74, 22);
      foreach (var bt in new[] { new object[] { opr, "OPEN" }, new object[] { unr, "UNPIN" } }) { var br = (Rectangle)bt[0]; using (var p = new Pen(Th.Line)) g.DrawRectangle(p, br); Term.Text(g, (string)bt[1], Term.Small, Th.Text, br.Left + 16, br.Top + 4); }
      bool ac = Docker.AutoClick(it.Proc); string acl = "AUTO-CLICK " + (ac ? "ON" : "OFF"); int acw = (int)g.MeasureString(acl, Term.Tiny).Width + 14; var acr = new Rectangle(opr.Left - acw - 6, r.Top + 4, acw, 22);
      using (var b = new SolidBrush(ac ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(8, 255, 255, 255))) g.FillRectangle(b, acr); using (var p = new Pen(ac ? Th.AmberDim : Th.Line)) g.DrawRectangle(p, acr);
      Term.Text(g, acl, Term.Tiny, ac ? Th.Amber : Th.Muted, acr.Left + 7, acr.Top + 5); var pn = it.Proc; hits.Add(new KeyValuePair<Rectangle, Action>(acr, () => Docker.ToggleAutoClick(pn)));
      var hw = it.Hwnd; hits.Add(new KeyValuePair<Rectangle, Action>(unr, () => Docker.Unpin(hw))); hits.Add(new KeyValuePair<Rectangle, Action>(opr, () => { if (OpenRequested != null) OpenRequested(hw); }));
      cards.Add(new KeyValuePair<Rectangle, IntPtr>(r, hw));
      var pr = new Rectangle(r.Left + 8, r.Top + 32, r.Width - 16, r.Height - 40); hits.Add(new KeyValuePair<Rectangle, Action>(pr, () => { if (OpenRequested != null) OpenRequested(hw); }));
      // live thumbnail, aspect-fit into pr (coordinates in the host window's client space)
      if (host == null || hw == Docker.Shown) continue;
      IntPtr th; if (!thumbs.TryGetValue(hw, out th)) { if (DwmRegisterThumbnail(host.Handle, hw, out th) != 0) continue; thumbs[hw] = th; }
      PSIZE sz; DwmQueryThumbnailSourceSize(th, out sz); if (sz.x <= 0 || sz.y <= 0) continue;
      double sc = Math.Min(pr.Width / (double)sz.x, pr.Height / (double)sz.y); int w = (int)(sz.x * sc), h = (int)(sz.y * sc);
      var dst = new Rectangle(pr.Left + (pr.Width - w) / 2, pr.Top + (pr.Height - h) / 2, w, h);
      var tl = host.PointToClient(PhysToScreen(dst.Location)); int pw = Zm.P(w), ph = Zm.P(h);   // DWM wants physical pixels
      var pp = new THUMBPROPS { dwFlags = 0x1 | 0x4 | 0x8 | 0x10, rcDestination = new DRECT { L = tl.X, T = tl.Y, R = tl.X + pw, B = tl.Y + ph }, opacity = 255, fVisible = 1, fSourceClientAreaOnly = 0 };
      DwmUpdateThumbnailProperties(th, ref pp);
    }
  }
}

// ---- Wave Link mixer (07): Personal Mix volume + mute per channel, master, and app-to-channel assignment
public class WaveLinkMixer : MixerBase {
  Dictionary<string, double[]> shown = new Dictionary<string, double[]>(); DateTime lastFrame = DateTime.Now;
  double Ballistic(string key, int ch, double target, double dt) {   // jump up instantly, fall ~1.6 full-scale per second
    double[] v; if (!shown.TryGetValue(key, out v)) { v = new double[2]; shown[key] = v; }
    v[ch] = target >= v[ch] ? target : Math.Max(target, v[ch] - 1.6 * dt); return v[ch];
  }
  class Ch { public string Id, Name; public double Level; public bool Muted, InMix; public List<string> Apps = new List<string>(); }
  List<Ch> chans = new List<Ch>(); string mixId = "PCM_IN_01_V_00_SD1"; double master = 1; bool masterMuted;
  List<string[]> active = new List<string[]>();   // {appName, channelName}
  string sel; Layer L; string dragId; Rectangle dragTrack; DateTime lastSend; string err;
  List<KeyValuePair<Rectangle, Action<MouseEventArgs>>> hits = new List<KeyValuePair<Rectangle, Action<MouseEventArgs>>>();
  string hoverApp; System.Windows.Forms.Timer poll;
  public override void Opened() { LevelMeters.Start(); }
  public override void Closed() { if (!Widgets.MixerOpen) LevelMeters.UnsubscribeAll(); }   // a mixer widget still needs the meters
  public override void Attach(Layer l) {
    L = l;
    l.MouseDown += (s, e) => { foreach (var h in hits) if (h.Key.Contains(e.Location)) { h.Value(e); break; } };
    l.MouseMove += (s, e) => { if (Dragging) Drag(e.Y, false); string ha = null; foreach (var h in hits) if (h.Key.Contains(e.Location) && h.Key.Height == 16) ha = h.Key.ToString(); if (ha != hoverApp) { hoverApp = ha; Dirty = true; } };
    l.MouseUp += (s, e) => { if (Dragging) { Drag(e.Y, true); Dragging = false; } };
    poll = new System.Windows.Forms.Timer { Interval = 2000 }; poll.Tick += (s, e) => { if (L.Visible && !Dragging) Refresh(); }; poll.Start();
  }
  static string Q(string s) { return s.Replace("\\", "\\\\").Replace("\"", "\\\""); }
  void Send(string method, string json) { ThreadPool.QueueUserWorkItem(_ => { try { KeepAliveCall(method, json); } catch (Exception e) { err = e.Message; Dirty = true; } }); }
  static string KeepAliveCall(string m, string p) { return WaveLinkRpc.Call(m, p); }
  public override void Refresh() {
    ThreadPool.QueueUserWorkItem(_ => {
      try {
        var ch = State.Parse(WaveLinkRpc.Call("getChannels", null)); var mx = State.Parse(WaveLinkRpc.Call("getMixes", null));
        var list = new List<Ch>(); double ml = 1; bool mm = false;
        foreach (var m in State.L(State.V(mx, "result"), "mixes")) if (State.S(m, "name") == "Personal Mix" || State.S(m, "id") == mixId) { mixId = State.S(m, "id"); ml = Convert.ToDouble(State.V(m, "level")); mm = State.V(m, "isMuted") is bool && (bool)State.V(m, "isMuted"); }
        foreach (var c in State.L(State.V(ch, "result"), "channels")) {
          var x = new Ch { Id = State.S(c, "id"), Name = State.S(c, "name") };
          foreach (var m in State.L(c, "mixes")) if (State.S(m, "id") == mixId) { x.InMix = true; x.Level = Convert.ToDouble(State.V(m, "level")); x.Muted = State.V(m, "isMuted") is bool && (bool)State.V(m, "isMuted"); }
          foreach (var a in State.L(c, "apps")) x.Apps.Add(State.S(a, "id"));
          if (State.S(c, "type") == "Software" && x.InMix) list.Add(x);
        }
        var act = new List<string[]>(); List<string[]> rec; lock (FocusWatch.Recent) rec = new List<string[]>(FocusWatch.Recent);
        foreach (var r in rec) {
          string cur = "SYSTEM"; foreach (var c in list) foreach (var a in c.Apps) if (a == r[0]) cur = c.Name.ToUpper();
          act.Add(new[] { r[0], cur, r[1] });
        }
        L.BeginInvoke((Action)(() => { if (Dragging) return; chans = list; master = ml; masterMuted = mm; active = act; err = null; if (sel == null && list.Count > 0) sel = list[0].Id; Dirty = true;
          if (MetersOn) { var ids = new List<string>(); foreach (var c in list) ids.Add(c.Id); LevelMeters.Subscribe(ids, mixId); } }));
      } catch (Exception e) { err = "wave link: " + e.Message; Dirty = true; }
    });
  }
  void Drag(int y, bool final) {
    double v = Math.Max(0, Math.Min(1, 1 - (y - dragTrack.Top) / (double)dragTrack.Height));
    if (dragId == "master") master = v; else foreach (var c in chans) if (c.Id == dragId) c.Level = v;
    Dirty = true;
    if (final || (DateTime.Now - lastSend).TotalMilliseconds > 80) {
      lastSend = DateTime.Now; string val = v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
      if (dragId == "master") Send("setMix", "{\"id\":\"" + Q(mixId) + "\",\"level\":" + val + "}");
      else Send("setChannel", "{\"id\":\"" + Q(dragId) + "\",\"mixes\":[{\"id\":\"" + Q(mixId) + "\",\"level\":" + val + "}]}");
    }
  }
  public override void Draw(Graphics g, int W, int H) {
    hits.Clear(); var nowF = DateTime.Now; double dt = Math.Min(0.1, (nowF - lastFrame).TotalSeconds); lastFrame = nowF;
    var box = new Rectangle(1, 10, W - 3, H - 13);
    Term.Box(g, box, "07", "AUDIO // WAVE LINK", err != null ? "OFFLINE" : "LIVE", true);
    int n = chans.Count + 1, sw = 100, x0 = 18, top = 34;
    for (int i = 0; i < n; i++) {
      bool isM = i == chans.Count; var c = isM ? null : chans[i]; int sx = x0 + i * sw;
      string name = isM ? "MASTER" : Term.Cut(c.Name.ToUpper().Replace("ANNOUNCEMENTS", "ANNOUNCE").Replace("VOICE CHAT", "VOICE"), 10);
      double lv = isM ? master : c.Level; bool mu = isM ? masterMuted : c.Muted; bool selected = !isM && c.Id == sel;
      var nr = new Rectangle(sx, top, sw - 10, 18);
      if (selected) using (var b = new SolidBrush(Color.FromArgb(60, 255, 255, 255))) g.FillRectangle(b, nr);
      Term.Text(g, name, Term.Small, selected ? Th.Amber : Th.Text, sx + 4, top + 2);
      if (!isM) { string id = c.Id; hits.Add(new KeyValuePair<Rectangle, Action<MouseEventArgs>>(nr, e => { sel = id; Dirty = true; })); Term.Text(g, c.Apps.Count + " APPS", Term.Tiny, Th.Muted, sx + 4, top + 20); }
      var tr = new Rectangle(sx + 36, top + 40, 14, H - top - 110);
      using (var b = new SolidBrush(Color.FromArgb(150, 20, 20, 20))) g.FillRectangle(b, tr); using (var p = new Pen(Th.Line)) g.DrawRectangle(p, tr);
      int fh = (int)(tr.Height * lv); using (var b = new SolidBrush(mu ? Color.FromArgb(120, Th.Bad) : Color.FromArgb(200, Th.Amber))) g.FillRectangle(b, tr.Left + 3, tr.Bottom - fh, tr.Width - 5, fh);
      for (int q = 1; q < 10; q++) using (var p = new Pen(Th.Line)) g.DrawLine(p, tr.Left - 6, tr.Top + tr.Height * q / 10, tr.Left - 2, tr.Top + tr.Height * q / 10);
      var knob = new Rectangle(tr.Left - 10, tr.Bottom - fh - 4, tr.Width + 20, 8); using (var b = new SolidBrush(Th.Amber)) g.FillRectangle(b, knob);
      // live stereo meter beside the fader (Wave Link level, Personal Mix), with a peak-hold tick
      string mkey = isM ? mixId : c.Id + "|" + mixId; var lv2 = LevelMeters.Get(mkey);
      for (int ch2 = 0; ch2 < 2; ch2++) {
        var mr2 = new Rectangle(tr.Right + 12 + ch2 * 7, tr.Top, 5, tr.Height); using (var b = new SolidBrush(Color.FromArgb(120, 22, 22, 22))) g.FillRectangle(b, mr2);
        if (lv2 == null) continue; double v = Ballistic(mkey, ch2, Math.Min(1, ch2 == 0 ? lv2.L : lv2.R), dt), pk = Math.Min(1, ch2 == 0 ? lv2.PeakL : lv2.PeakR);
        int hv = (int)(mr2.Height * v); if (hv > 0) using (var b = new LinearGradientBrush(new Rectangle(mr2.Left, mr2.Top, mr2.Width, mr2.Height), Th.Bad, Color.FromArgb(220, Th.Amber), 90f)) {
          var cb = new ColorBlend(3); cb.Colors = new[] { Th.Bad, Color.FromArgb(230, Th.Amber), Color.FromArgb(150, Th.Amber) }; cb.Positions = new[] { 0f, 0.15f, 1f }; b.InterpolationColors = cb; g.FillRectangle(b, mr2.Left, mr2.Bottom - hv, mr2.Width, hv); }
        int py = mr2.Bottom - (int)(mr2.Height * pk); if (pk > 0.01) using (var b = new SolidBrush(pk > 0.9 ? Th.Bad : Th.Amber)) g.FillRectangle(b, mr2.Left, py - 1, mr2.Width, 2);
      }
      string did = isM ? "master" : c.Id; var hit = new Rectangle(tr.Left - 14, tr.Top - 6, tr.Width + 28, tr.Height + 12);
      hits.Add(new KeyValuePair<Rectangle, Action<MouseEventArgs>>(hit, e => { Dragging = true; dragId = did; dragTrack = tr; Drag(e.Y, false); }));
      Term.Text(g, ((int)Math.Round(lv * 100)).ToString() + "%", Term.Small, Th.Text, sx + 28, tr.Bottom + 6);
      var mr = new Rectangle(sx + 14, tr.Bottom + 28, 58, 20);
      using (var b = new SolidBrush(mu ? Color.FromArgb(200, Th.Bad) : Color.FromArgb(160, 12, 12, 12))) g.FillRectangle(b, mr); using (var p = new Pen(mu ? Th.Bad : Th.Line)) g.DrawRectangle(p, mr);
      Term.Text(g, mu ? "MUTED" : "MUTE", Term.Tiny, mu ? Color.White : Th.Text, mr.Left + (mu ? 10 : 13), mr.Top + 4);
      bool newMute = !mu;
      hits.Add(new KeyValuePair<Rectangle, Action<MouseEventArgs>>(mr, e => {
        if (did == "master") { masterMuted = newMute; Send("setMix", "{\"id\":\"" + Q(mixId) + "\",\"isMuted\":" + (newMute ? "true" : "false") + "}"); }
        else { foreach (var cc in chans) if (cc.Id == did) cc.Muted = newMute; Send("setChannel", "{\"id\":\"" + Q(did) + "\",\"mixes\":[{\"id\":\"" + Q(mixId) + "\",\"isMuted\":" + (newMute ? "true" : "false") + "}]}"); }
        Dirty = true; }));
    }
    // right side: apps in the selected channel + apps playing audio right now (click = move into the selected channel)
    int ax = x0 + n * sw + 14, aw = W - ax - 18; Ch sc = null; foreach (var c in chans) if (c.Id == sel) sc = c;
    if (aw < 200) return;
    int colW = aw / 2 - 10;
    using (var p = new Pen(Th.Line)) g.DrawLine(p, ax - 8, top, ax - 8, H - 18);
    Term.Text(g, "APPS IN " + (sc == null ? "-" : sc.Name.ToUpper()), Term.Head, Th.AmberDim, ax, top);
    int rows = (H - top - 50) / 16, ry = top + 22, k = 0;
    if (sc != null) foreach (var a in sc.Apps) { if (k >= rows * 2) { Term.Text(g, "+" + (sc.Apps.Count - k) + " more", Term.Tiny, Th.Muted, ax, H - 30); break; }
      int cx = ax + (k / rows) * (colW / 2 + 4), cy = ry + (k % rows) * 16; Term.Text(g, "· " + Term.Cut(a, 20), Term.Tiny, Th.Text, cx, cy); k++; }
    int bx = ax + colW + 20;
    Term.Text(g, "RECENT APPS  →  CLICK TO MOVE INTO " + (sc == null ? "-" : sc.Name.ToUpper()), Term.Head, Th.AmberDim, bx, top);
    ry = top + 22;
    if (active.Count == 0) { Term.Text(g, "> switch to an app or game, then open this", Term.Small, Th.Muted, bx, ry); Term.Text(g, "  hub again: it appears here to assign.", Term.Small, Th.Muted, bx, ry + 17); }
    foreach (var a in active) {
      if (ry > H - 34) break;
      var rr = new Rectangle(bx - 4, ry - 1, colW, 16); bool hov = hoverApp == rr.ToString();
      if (hov) using (var b = new SolidBrush(Color.FromArgb(55, 255, 255, 255))) g.FillRectangle(b, rr);
      bool here = sc != null && a[1] == sc.Name.ToUpper();
      Term.Text(g, (here ? "■ " : "› ") + Term.Cut(a[2], 26), Term.Small, here ? Th.Amber : Th.Text, bx, ry);
      Term.RText(g, a[1], Term.Tiny, Th.Muted, bx + colW - 10, ry + 1);
      string app = a[0];
      if (sc != null && !here) { string cid = sc.Id; hits.Add(new KeyValuePair<Rectangle, Action<MouseEventArgs>>(rr, e => {
        Send("addToChannel", "{\"appId\":\"" + Q(app) + "\",\"channelId\":\"" + Q(cid) + "\"}"); Feed.Add(DateTime.Now, "SND", a[2].ToLower() + " -> " + sc.Name.ToLower() + " channel");
        ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(600); try { L.BeginInvoke((Action)Refresh); } catch {} }); })); }
      ry += 17;
    }
    if (err != null) Term.Text(g, Term.Cut(err, 80), Term.Tiny, Th.Bad, ax, H - 26);
  }
}

// Wave Link tells subscribers which app has focus, with its own app id (the id addToChannel needs).
// We keep the last few distinct apps so the mixer can offer "move this app into <channel>".
public static class FocusWatch {
  public static List<string[]> Recent = new List<string[]>();   // {id, name}, newest first
  static readonly string[] skip = { "Windows PowerShell", "Elgato Wave Link", "Wave Link", "Windows Explorer", "Search", "Start", "Task Switching" };
  public static void Start() { var t = new Thread(Loop) { IsBackground = true }; t.Start(); }
  static void Loop() {
    while (true) {
      try {
        var f = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), @"Packages\Elgato.WaveLink_g54w8ztgkx496\LocalState\ws-info.json");
        int port = int.Parse(System.Text.RegularExpressions.Regex.Match(File.ReadAllText(f), "\"port\"\\s*:\\s*(\\d+)").Groups[1].Value);
        using (var ws = new System.Net.WebSockets.ClientWebSocket()) {
          ws.Options.SetRequestHeader("Origin", "streamdeck://"); ws.ConnectAsync(new Uri("ws://127.0.0.1:" + port), CancellationToken.None).Wait();
          var req = "{\"jsonrpc\":\"2.0\",\"method\":\"setSubscription\",\"id\":1,\"params\":{\"focusedAppChanged\":{\"isEnabled\":true}}}";
          ws.SendAsync(new ArraySegment<byte>(System.Text.Encoding.UTF8.GetBytes(req)), System.Net.WebSockets.WebSocketMessageType.Text, true, CancellationToken.None).Wait();
          var buf = new byte[65536];
          while (ws.State == System.Net.WebSockets.WebSocketState.Open) {
            var ms = new MemoryStream(); System.Net.WebSockets.WebSocketReceiveResult r;
            do { r = ws.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None).Result; ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
            var s = System.Text.Encoding.UTF8.GetString(ms.ToArray()); if (!s.Contains("focusedAppChanged") || !s.Contains("\"params\"")) continue;
            var d = State.Parse(s); var p = State.V(d, "params"); string id = State.S(p, "id"), name = State.S(p, "name") ?? id;
            if (string.IsNullOrEmpty(id) || Array.IndexOf(skip, id) >= 0) continue;
            lock (Recent) { Recent.RemoveAll(x => x[0] == id); Recent.Insert(0, new[] { id, name }); if (Recent.Count > 14) Recent.RemoveAt(Recent.Count - 1); }
          }
        }
      } catch { }
      Thread.Sleep(10000);   // Wave Link not running / restarted: try again
    }
  }
}


// ------------------------------------------------------------------ live level meters from Wave Link (2026-11-22)
// setSubscription {levelMeterChanged:{type:"channel"|"mix", id, subId?, isEnabled}} -> notifications with
// channels/mixes arrays of {id, subId?, levelLeftPercentage, levelRightPercentage}. Subscribed only while the hub is open.
public static class LevelMeters {
  public class Lvl { public double L, R, PeakL, PeakR; public DateTime PeakAt, At; }
  public static Dictionary<string, Lvl> Levels = new Dictionary<string, Lvl>();   // key: id (+"|"+subId)
  static System.Net.WebSockets.ClientWebSocket ws; static readonly object sendLock = new object(); static List<string> subs = new List<string>();
  static Thread t; static int idn = 100;
  public static void Start() { if (t != null) return; t = new Thread(Loop) { IsBackground = true }; t.Start(); }
  static void Send(string json) { lock (sendLock) { try { if (ws != null && ws.State == System.Net.WebSockets.WebSocketState.Open) ws.SendAsync(new ArraySegment<byte>(System.Text.Encoding.UTF8.GetBytes(json)), System.Net.WebSockets.WebSocketMessageType.Text, true, CancellationToken.None).Wait(2000); } catch { } } }
  static string Sub(string type, string id, string subId, bool on) {
    return "{\"jsonrpc\":\"2.0\",\"method\":\"setSubscription\",\"id\":" + Interlocked.Increment(ref idn) + ",\"params\":{\"levelMeterChanged\":{\"type\":\"" + type + "\",\"id\":\"" + id.Replace("\\", "\\\\") + "\"" + (subId != null ? ",\"subId\":\"" + subId + "\"" : "") + ",\"isEnabled\":" + (on ? "true" : "false") + "}}}";
  }
  // channels: Personal-Mix level of each channel; plus the Personal Mix itself (MASTER)
  public static void Subscribe(List<string> channelIds, string mixId) {
    var list = new List<string>(); foreach (var c in channelIds) list.Add("channel|" + c + "|" + mixId); list.Add("mix|" + mixId + "|");
    lock (subs) { foreach (var x in subs) if (!list.Contains(x)) { var p = x.Split('|'); Send(Sub(p[0], p[1], p[2] == "" ? null : p[2], false)); }
      foreach (var x in list) if (!subs.Contains(x)) { var p = x.Split('|'); Send(Sub(p[0], p[1], p[2] == "" ? null : p[2], true)); }
      subs = list; }
  }
  public static void UnsubscribeAll() { lock (subs) { foreach (var x in subs) { var p = x.Split('|'); Send(Sub(p[0], p[1], p[2] == "" ? null : p[2], false)); } subs = new List<string>(); } lock (Levels) Levels.Clear(); }
  public static Lvl Get(string key) { lock (Levels) { Lvl l; if (!Levels.TryGetValue(key, out l)) return null; if ((DateTime.Now - l.At).TotalMilliseconds > 600) { l.L = l.R = 0; } return l; } }
  static void Loop() {
    while (true) {
      try {
        var f = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), @"Packages\Elgato.WaveLink_g54w8ztgkx496\LocalState\ws-info.json");
        int port = int.Parse(System.Text.RegularExpressions.Regex.Match(File.ReadAllText(f), "\"port\"\\s*:\\s*(\\d+)").Groups[1].Value);
        var w = new System.Net.WebSockets.ClientWebSocket(); w.Options.SetRequestHeader("Origin", "streamdeck://"); w.ConnectAsync(new Uri("ws://127.0.0.1:" + port), CancellationToken.None).Wait();
        lock (sendLock) ws = w;
        lock (subs) { var again = subs; subs = new List<string>(); foreach (var x in again) { var p = x.Split('|'); Send(Sub(p[0], p[1], p[2] == "" ? null : p[2], true)); subs.Add(x); } }   // re-subscribe after a reconnect
        var buf = new byte[131072];
        while (w.State == System.Net.WebSockets.WebSocketState.Open) {
          var ms = new MemoryStream(); System.Net.WebSockets.WebSocketReceiveResult r;
          do { r = w.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None).Result; ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
          var s = System.Text.Encoding.UTF8.GetString(ms.ToArray()); if (!s.Contains("levelMeterChanged") || !s.Contains("\"params\"")) continue;
          var d = State.Parse(s); var p = State.V(d, "params"); var now = DateTime.Now;
          lock (Levels) foreach (var kind in new[] { "channels", "mixes" }) foreach (var e in State.L(p, kind)) {
            string key = State.S(e, "id") + (State.S(e, "subId") != null ? "|" + State.S(e, "subId") : "");
            double l = Convert.ToDouble(State.V(e, "levelLeftPercentage") ?? 0), rr = Convert.ToDouble(State.V(e, "levelRightPercentage") ?? 0);   // already 0..1 (the Stream Deck plugin draws 13 * value)
            Lvl x; if (!Levels.TryGetValue(key, out x)) { x = new Lvl(); Levels[key] = x; }
            x.L = l; x.R = rr; x.At = now;
            if (l >= x.PeakL || rr >= x.PeakR || (now - x.PeakAt).TotalMilliseconds > 1200) { x.PeakL = Math.Max(l, (now - x.PeakAt).TotalMilliseconds > 1200 ? 0 : x.PeakL); x.PeakR = Math.Max(rr, (now - x.PeakAt).TotalMilliseconds > 1200 ? 0 : x.PeakR); x.PeakAt = now; }
          }
        }
      } catch { }
      lock (sendLock) ws = null; Thread.Sleep(5000);
    }
  }
}

// minimal Wave Link JSON-RPC client (same protocol the headset helper uses)
public static class WaveLinkRpc {
  static int nextId = 1;
  static int Port() { var f = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA"), @"Packages\Elgato.WaveLink_g54w8ztgkx496\LocalState\ws-info.json");
    var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(f), "\"port\"\\s*:\\s*(\\d+)"); return int.Parse(m.Groups[1].Value); }
  public static string Call(string method, string paramsJson) {
    using (var ws = new System.Net.WebSockets.ClientWebSocket()) {
      ws.Options.SetRequestHeader("Origin", "streamdeck://"); var cts = new CancellationTokenSource(5000);
      ws.ConnectAsync(new Uri("ws://127.0.0.1:" + Port()), cts.Token).Wait();
      int id = Interlocked.Increment(ref nextId);
      string req = "{\"jsonrpc\":\"2.0\",\"method\":\"" + method + "\",\"id\":" + id + (!string.IsNullOrEmpty(paramsJson) ? ",\"params\":" + paramsJson : "") + "}";
      ws.SendAsync(new ArraySegment<byte>(System.Text.Encoding.UTF8.GetBytes(req)), System.Net.WebSockets.WebSocketMessageType.Text, true, cts.Token).Wait();
      var buf = new byte[262144];
      while (true) {
        var ms = new MemoryStream(); System.Net.WebSockets.WebSocketReceiveResult r;
        do { r = ws.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token).Result; ms.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
        var s = System.Text.Encoding.UTF8.GetString(ms.ToArray());
        if (s.Contains("\"error\"") || System.Text.RegularExpressions.Regex.IsMatch(s, "\"id\"\\s*:\\s*" + id + "\\b")) { try { ws.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).Wait(1000); } catch {} return s; }
      }
    }
  }
}

// apps with an audio session right now (name = product name, which is what Wave Link uses as the app id)
public static class AudioApps {
  [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDE { }
  [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IEnum { [PreserveSig] int EnumAudioEndpoints(int f, int m, out IColl d); }
  [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IColl { [PreserveSig] int GetCount(out int c); [PreserveSig] int Item(int i, out IDev d); }
  [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IDev { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
  [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IMgr2 { [PreserveSig] int A(IntPtr a, int b, out IntPtr c); [PreserveSig] int B(IntPtr a, int b, out IntPtr c); [PreserveSig] int GetSessionEnumerator(out ISEnum e); }
  [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISEnum { [PreserveSig] int GetCount(out int c); [PreserveSig] int GetSession(int i, out ICtl2 s); }
  [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ICtl2 {
    [PreserveSig] int GetState(out int s); [PreserveSig] int a1(out IntPtr s); [PreserveSig] int a2(IntPtr s, IntPtr g); [PreserveSig] int a3(out IntPtr s); [PreserveSig] int a4(IntPtr s, IntPtr g);
    [PreserveSig] int a5(out Guid g); [PreserveSig] int a6(IntPtr g, IntPtr c); [PreserveSig] int a7(IntPtr n); [PreserveSig] int a8(IntPtr n); [PreserveSig] int a9(out IntPtr s); [PreserveSig] int a10(out IntPtr s); [PreserveSig] int GetProcessId(out int pid); }
  static Dictionary<int, string> names = new Dictionary<int, string>(); static int self = System.Diagnostics.Process.GetCurrentProcess().Id;
  static readonly string[] skip = { "Elgato Wave Link", "Wave Link", "Windows PowerShell", "audiodg", "System", "Idle", "Windows Shell Experience Host", "Host Process for Windows Services" };
  public static List<string> Active() {
    var res = new List<string>(); var en = (IEnum)new MMDE(); IColl col; en.EnumAudioEndpoints(0, 1, out col); int n; col.GetCount(out n); Guid iid = typeof(IMgr2).GUID;
    for (int i = 0; i < n; i++) {
      IDev d; col.Item(i, out d); object o; if (d.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) continue;
      ISEnum se; ((IMgr2)o).GetSessionEnumerator(out se); int c; se.GetCount(out c);
      for (int j = 0; j < c; j++) { ICtl2 s; se.GetSession(j, out s); int st, pid; s.GetState(out st); s.GetProcessId(out pid); if (st == 2 || pid == 0 || pid == self) continue;
        string nm; if (!names.TryGetValue(pid, out nm)) { try { var p = System.Diagnostics.Process.GetProcessById(pid); try { var vi = p.MainModule.FileVersionInfo; nm = !string.IsNullOrWhiteSpace(vi.ProductName) ? vi.ProductName : vi.FileDescription; } catch {} /* Wave Link names apps by product name */ if (string.IsNullOrWhiteSpace(nm)) nm = p.ProcessName; } catch { nm = null; } names[pid] = nm; }
        if (nm != null && Array.IndexOf(skip, nm) < 0 && !res.Contains(nm)) res.Add(nm); }
    }
    res.Sort(StringComparer.OrdinalIgnoreCase); return res;
  }
}
}
