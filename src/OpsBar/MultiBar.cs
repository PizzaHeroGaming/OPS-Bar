// OPS bar on every monitor (v0.5.0, 2026-11-27, from user feedback). Settings > Keys & Taskbar > "Show the OPS bar on every
// monitor". Each extra monitor gets its own bar: OPS button, the apps on that monitor (or all apps), and a clock.
// Where Windows has a taskbar on that monitor (Overlay mode) the bar sits over it; otherwise (Full mode, or no Windows
// taskbar there) it reserves the strip as an app bar, so maximised windows stop above it like they do for a taskbar.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ops {
  public static class MultiBar {
    static readonly List<SideBar> bars = new List<SideBar>();
    public static bool On { get { return App.S.BarAllMonitors && Screen.AllScreens.Length > 1; } }
    // main bar: which apps to show (with "own monitor only", just the ones on the main screen)
    public static bool OnMain(IntPtr h) { return !On || !App.S.BarOwnApps || ScreenOf(h).Primary; }

    public static void Start() {
      Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (s, e) => { try { App.Bar.BeginInvoke((Action)Rebuild); } catch { } };
      Application.ApplicationExit += (s, e) => { foreach (var b in bars) b.Release(); };
      Rebuild();
      var t = new System.Windows.Forms.Timer { Interval = 600 };
      t.Tick += (s, e) => {
        if (bars.Count == 0) return;
        if (!App.Bar.Visible) Tasks.Refresh(IntPtr.Zero);   // the main bar normally keeps the app list fresh; not while it's hidden
        foreach (var b in bars) b.Tick();
      };
      t.Start();
    }
    // test hook (open.flag "sidebar-test"): a bar for the MAIN screen, lifted above the real one, so a one-monitor test PC can see it
    public static void Test(string align) { var b = new SideBar(Screen.PrimaryScreen.DeviceName) { TestLift = 70 + 50 * bars.Count, TestAlign = align }; bars.Add(b); b.Show(); b.Place(); App.Diag("sidebar test bar shown (" + align + ")"); }
    public static void RepaintAll() { foreach (var b in bars) b.Invalidate(); }
    static void Rebuild() {
      foreach (var b in bars) { b.Release(); b.Close(); b.Dispose(); } bars.Clear();
      if (!App.S.BarAllMonitors) return;
      foreach (var sc in Screen.AllScreens) if (!sc.Primary) { var b = new SideBar(sc.DeviceName); bars.Add(b); b.Show(); b.Place(); }
      App.Diag("multi-monitor bars: " + bars.Count);
    }

    // where a monitor sits relative to the main one, in words (Settings) and the "toward the main monitor" alignment
    public static string Side(Screen sc) {
      var p = Screen.PrimaryScreen.Bounds; var b = sc.Bounds; int cx = b.Left + b.Width / 2, cy = b.Top + b.Height / 2;
      if (cx < p.Left) return "left"; if (cx > p.Right) return "right"; if (cy < p.Top) return "above"; if (cy > p.Bottom) return "below"; return "main";
    }
    public static string AlignFor(Screen sc) {
      string a; if (App.S.BarAlign == null || !App.S.BarAlign.TryGetValue(sc.DeviceName, out a) || string.IsNullOrEmpty(a)) a = "auto";
      if (a != "auto") return a;
      var side = Side(sc); return side == "left" ? "right" : side == "right" ? "left" : "center";   // toward the main monitor
    }
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT wp);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct WINDOWPLACEMENT { public int length, flags, showCmd; public Point min, max; public RECT normal; }
    // the monitor a window belongs to (a minimised window: where it was before it was minimised)
    public static Screen ScreenOf(IntPtr h) {
      RECT r;
      if (IsIconic(h)) { var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf(typeof(WINDOWPLACEMENT)) }; GetWindowPlacement(h, ref wp); r = wp.normal; }
      else GetWindowRect(h, out r);
      return Screen.FromPoint(new Point((r.L + r.R) / 2, (r.T + r.B) / 2));
    }
  }

  public class SideBar : Form {
    [StructLayout(LayoutKind.Sequential)] struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public MultiBar.RECT rc; public IntPtr lParam; }
    [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x8; return cp; } }
    protected override void WndProc(ref Message m) { if (App.IgnoreCloseApp(ref m)) return; base.WndProc(ref m); }

    string lastState; Rectangle clockR; readonly string device; bool appbar; Rectangle reserved; public int TestLift; public string TestAlign = "left";
    Rectangle startR; readonly List<KeyValuePair<Rectangle, IntPtr>> hits = new List<KeyValuePair<Rectangle, IntPtr>>();
    IntPtr hover, menuFor; readonly ContextMenuStrip taskMenu; readonly ToolTip tip = new ToolTip(); string tipText;
    readonly Font font = Th.F(9f), fontB = Th.F(9.5f, true), fontT = Th.F(8.5f); string lastClock = "";

    public SideBar(string deviceName) {
      device = deviceName;
      FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
      BackColor = Th.Bg; DoubleBuffered = true; Opacity = 0.97;
      taskMenu = new ContextMenuStrip { BackColor = Th.Panel, ForeColor = Th.Text, ShowImageMargin = false, Font = Th.F(9.5f) };
      taskMenu.Items.Add("Switch to", null, (s, e) => Tasks.Activate(menuFor, false));
      taskMenu.Items.Add("Pin into OPS", null, (s, e) => Docker.Pin(menuFor, true));
      taskMenu.Items.Add("Minimise", null, (s, e) => Tasks.Minimise(menuFor));
      taskMenu.Items.Add("Close window", null, (s, e) => Tasks.Close(menuFor));
      MouseDown += (s, e) => { if (e.Button != MouseButtons.Left) return; foreach (var h in hits) if (h.Key.Contains(e.Location)) { Tasks.ClickTask(h.Value); Invalidate(); return; } };
      MouseUp += (s, e) => {
        if (clockR.Contains(e.Location)) { if (e.Button == MouseButtons.Right) MiniBar.ClockMenu(Invalidate).Show(Cursor.Position); else TaskbarCtl.WinKey(0x4E); return; }
        if (startR.Contains(e.Location)) { if (e.Button == MouseButtons.Left) App.HubForm.OpenStart(); else if (e.Button == MouseButtons.Right) App.Bar.ShowMenuAt(Cursor.Position); return; }
        foreach (var h in hits) if (h.Key.Contains(e.Location)) {
          if (e.Button == MouseButtons.Right) { menuFor = h.Value; taskMenu.Show(this, e.Location); } else if (e.Button == MouseButtons.Middle) Tasks.Close(h.Value);
          return;
        }
        if (e.Button == MouseButtons.Right) App.Bar.ShowMenuAt(Cursor.Position);
      };
      MouseMove += (s, e) => {
        IntPtr h = IntPtr.Zero; foreach (var t in hits) if (t.Key.Contains(e.Location)) h = t.Value;
        if (h != hover) { hover = h; Invalidate(); string tt = h != IntPtr.Zero ? Tasks.Title(h) : startR.Contains(e.Location) ? "OPS console (" + MiniBar.HotkeyText + ")" : null; if (tt != tipText) { tipText = tt; tip.SetToolTip(this, tt); } }
      };
      MouseLeave += (s, e) => { hover = IntPtr.Zero; Invalidate(); };
    }
    Screen Scr { get { foreach (var s in Screen.AllScreens) if (s.DeviceName == device) return s; return null; } }

    public void Place() {
      var sc = Scr; if (sc == null) return;
      var b = sc.Bounds; var wa = WorkArea(sc); int band = b.Bottom - wa.Bottom;
      if (TestLift > 0) { Bounds = new Rectangle(b.Left + 8, wa.Bottom - TestLift, b.Width - 16, 40); Invalidate(); return; }
      // How much of the bottom does WINDOWS (not us) keep free here? Its taskbar on this monitor keeps its strip even while
      // it's hidden in Full mode (tester screenshot 2026-11-28: maximised windows stopped ~60 px above the bar because we
      // reserved a second strip on top of Windows' one). So: Windows holds a strip -> sit inside it, reserve nothing;
      // it holds none -> reserve our own. Re-checked every tick, so it follows Windows hiding/showing its taskbar.
      // our own share of the band is everything from the top of our strip down to the screen edge (Windows may have
      // placed our strip ABOVE an invisible taskbar edge, see Reserve) - never count that as Windows' own
      int other = appbar ? band - (b.Bottom - reserved.Top) : band;
      string how;
      if (other >= 30) {
        if (appbar) Release();
        int h = Math.Max(30, Math.Min(other, 48) - 8); Bounds = new Rectangle(b.Left + 8, b.Bottom - other + (other - h) / 2, b.Width - 16, h); how = "in Windows' strip";
      } else { var r = Reserve(b, 44, wa); Bounds = new Rectangle(b.Left, r.Top, b.Width, b.Bottom - r.Top); how = "own strip"; }   // from our strip down to the edge: no gap, no overlap
      var state = how + " band " + band + " other " + other + " bar " + Bounds;
      if (state != lastState) { lastState = state; App.Diag("monitor bar " + device + ": " + state + " work " + wa); }
      Invalidate();
    }
    // reserve the bottom strip of this monitor (app bar), so maximised windows end above the bar
    DateTime lastSet = DateTime.MinValue;
    Rectangle Reserve(Rectangle b, int height, Rectangle wa) {
      var want = new Rectangle(b.Left, b.Bottom - height, b.Width, height);
      // already registered AND Windows really keeps windows above it -> nothing to do. Explorer recalculates the work area
      // when its own taskbars change (e.g. Full mode hiding them right after we start) and can drop our strip: then set it again.
      bool honoured = wa.Bottom <= reserved.Top;
      if (appbar && honoured) ignored = 0;
      if (appbar && reserved.Height > 0 && reserved.Left == want.Left && reserved.Width == want.Width && (honoured || (DateTime.Now - lastSet).TotalSeconds < 10 || ignored >= 3)) return reserved;   // give Windows time; re-register at most 3 times
      if (appbar && !honoured) {
        // Windows accepted the strip but maximised windows still go under it: register again (a few times at most)
        ignored++;
        App.Diag("monitor bar " + device + ": strip not honoured (work " + wa + "), registering again (" + ignored + ")");
        Release();
      }
      lastSet = DateTime.Now;
      uint cb = RegisterWindowMessage("OPSBarSideAppBarMsg"); var none = Rectangle.Empty;
      if (!appbar) { var ok = ExplorerAppBar.Send(0, Handle, cb, 3, ref none); appbar = true; App.Diag("monitor bar " + device + ": ABM_NEW " + ok); }   // straight to Explorer (see ExplorerAppBar)
      var q = new Rectangle(b.Left, b.Bottom - height, b.Width, height);
      ExplorerAppBar.Send(2, Handle, cb, 3, ref q);
      var d = new { rc = new MultiBar.RECT { L = q.Left, T = q.Top, R = q.Right, B = q.Bottom } };
      // On some PCs Windows' hidden taskbar on this monitor still owns the bottom edge, so the strip we're given starts above
      // it (tester, 2026-11-28: ~50 px up, which left a gap). Then reserve only the part still needed for a 44 px bar; the bar
      // window stretches from the strip down to the screen edge (Place), covering that unused edge as well.
      int phantom = Math.Max(0, b.Bottom - d.rc.B);
      int h = phantom > 0 ? Math.Max(1, height - phantom) : height;
      var sp = Rectangle.FromLTRB(d.rc.L, d.rc.B - h, d.rc.R, d.rc.B); ExplorerAppBar.Send(3, Handle, cb, 3, ref sp);
      App.Diag("monitor bar " + device + ": QUERYPOS " + q + " -> SETPOS " + sp);
      reserved = sp;   // where Windows actually gave us the strip
      if (reserved.Height <= 0) reserved = want;
      return reserved;
    }
    int ignored;
    public void Release() {
      if (!appbar) return;
      try { var none = Rectangle.Empty; ExplorerAppBar.Send(1, Handle, 0, 3, ref none); } catch { }
      appbar = false; reserved = Rectangle.Empty;
    }
    // the monitor's current work area straight from Windows (Screen.WorkingArea can lag behind app-bar changes)
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public MultiBar.RECT rcMonitor, rcWork; public int dwFlags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point pt, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFO mi);
    static Rectangle WorkArea(Screen sc) {
      var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
      var c = new Point(sc.Bounds.Left + sc.Bounds.Width / 2, sc.Bounds.Top + sc.Bounds.Height / 2);
      if (GetMonitorInfo(MonitorFromPoint(c, 2), ref mi)) return new Rectangle(mi.rcWork.L, mi.rcWork.T, mi.rcWork.R - mi.rcWork.L, mi.rcWork.B - mi.rcWork.T);
      return sc.WorkingArea;
    }

    public void Tick() {
      var sc = Scr; if (sc == null) return;
      bool fs = FullScreenHere(sc);
      Place();   // always, hidden or not: monitors/taskbars change under us and the strip must stay reserved (a hidden bar used to stop checking)
      if (fs && Visible) Hide(); else if (!fs && !Visible) { Show(); Place(); }
      if (Visible) { SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10); var ck = App.ClockText(DateTime.Now); if (ck != lastClock) lastClock = ck; Invalidate(); }
    }
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    bool FullScreenHere(Screen sc) {
      var h = GetForegroundWindow(); if (h == IntPtr.Zero || h == Handle) return false;
      if (IsZoomed(h)) return false;   // a maximised window is not a full-screen app (it should stop above the bar, not hide it)
      var sb = new System.Text.StringBuilder(64); GetClassName(h, sb, 64); var c = sb.ToString();
      if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") return false;
      MultiBar.RECT r; if (!GetWindowRectX(h, out r)) return false; var b = sc.Bounds;
      return r.L <= b.Left && r.T <= b.Top && r.R >= b.Right && r.B >= b.Bottom;
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowRect")] static extern bool GetWindowRectX(IntPtr h, out MultiBar.RECT r);

    protected override void OnPaint(PaintEventArgs e) {
      var g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
      int W = Width, H = Height; var sc = Scr; hits.Clear();
      using (var p = new Pen(Th.Line)) { g.DrawLine(p, 0, 0, W, 0); g.DrawLine(p, 0, H - 1, W, H - 1); g.DrawLine(p, 0, 0, 0, H - 1); g.DrawLine(p, W - 1, 0, W - 1, H - 1); }
      using (var p = new Pen(Th.AmberDim, 1.5f)) { int c = 6; g.DrawLines(p, new[] { new Point(0, c), new Point(0, 0), new Point(c, 0) }); g.DrawLines(p, new[] { new Point(0, H - 1 - c), new Point(0, H - 1), new Point(c, H - 1) });
        g.DrawLines(p, new[] { new Point(W - 1 - c, 0), new Point(W - 1, 0), new Point(W - 1, c) }); g.DrawLines(p, new[] { new Point(W - 1 - c, H - 1), new Point(W - 1, H - 1), new Point(W - 1, H - 1 - c) }); }
      using (var p = new Pen(Color.FromArgb(14, 255, 255, 255))) for (int y = 2; y < H - 1; y += 3) g.DrawLine(p, 1, y, W - 1, y);
      // layout: [OPS][apps…] as one group, aligned left / centre / right (Settings, per monitor); the clock takes the opposite end
      string align = sc != null ? (TestLift > 0 ? TestAlign : MultiBar.AlignFor(sc)) : "left";
      var now = DateTime.Now; string tm = App.ClockText(now), dt = now.ToString("ddd dd MMM").ToUpper();
      int cw = (int)Math.Max(g.MeasureString(tm, fontB).Width, g.MeasureString(dt, fontT).Width) + 16;
      bool clockLeft = align == "right"; int cx = clockLeft ? 8 : W - cw - 8; clockR = new Rectangle(cx, 4, cw, H - 8);
      Term.Text(g, tm, fontB, Th.Amber, cx + 8, H / 2 - 16); Term.Text(g, dt, fontT, Th.Muted, cx + 8, H / 2 + 1);
      using (var p = new Pen(Th.Line)) { int lx = clockLeft ? cx + cw + 8 : cx - 8; g.DrawLine(p, lx, 8, lx, H - 8); }
      int areaL = clockLeft ? cx + cw + 20 : 6, areaR = clockLeft ? W - 6 : cx - 20;
      var list = new List<TaskItem>(); foreach (var t in Tasks.List) if (!App.S.BarOwnApps || (sc != null && MultiBar.ScreenOf(t.Hwnd).DeviceName == sc.DeviceName)) list.Add(t);
      int availApps = areaR - areaL - 98, bw = list.Count == 0 ? 0 : Math.Min(200, Math.Max(40, availApps / list.Count - 4)), fit = bw == 0 ? 0 : Math.Min(list.Count, Math.Max(0, (availApps + 4) / (bw + 4)));
      int groupW = 86 + (fit > 0 ? 12 + fit * (bw + 4) - 4 : 0);
      int gx = align == "right" ? areaR - groupW : align == "center" ? (W - groupW) / 2 : areaL;
      gx = Math.Max(areaL, Math.Min(gx, areaR - groupW));
      // OPS button
      startR = new Rectangle(gx, 5, 86, H - 10); bool sh = startR.Contains(PointToClient(Cursor.Position)) || App.HubForm.Active;
      using (var b = new SolidBrush(sh ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(18, 255, 255, 255))) g.FillRectangle(b, startR);
      using (var p = new Pen(Th.Line)) g.DrawRectangle(p, startR);
      using (var b = new SolidBrush(Th.Amber)) g.FillRectangle(b, startR.Left + 10, H / 2 - 4, 8, 8);
      Term.Text(g, "OPS", fontB, Th.Amber, startR.Left + 26, H / 2 - 9);
      // apps: the ones on this monitor (or all of them)
      int tx = startR.Right + 12, shown = 0; if (fit == 0) return;
      bool labels = bw >= 90; var fg = GetForegroundWindow();
      foreach (var t in list) {
        if (shown++ >= fit) break;
        var r = new Rectangle(tx, 4, bw, H - 8); bool act = t.Hwnd == fg, hov = t.Hwnd == hover, fl = t.Flashing && !act;
        if (act || hov || fl) using (var b = new SolidBrush(fl ? Color.FromArgb(((int)(DateTime.Now.TimeOfDay.TotalMilliseconds / 500) % 2 == 0) ? 90 : 40, 255, 255, 255) : Color.FromArgb(act ? 34 : 22, 255, 255, 255))) g.FillRectangle(b, r);
        if (act) using (var b = new SolidBrush(Th.Amber)) g.FillRectangle(b, r.Left + 4, r.Bottom - 2, r.Width - 8, 2);
        else using (var b = new SolidBrush(Th.Line)) g.FillRectangle(b, r.Left + 10, r.Bottom - 2, r.Width - 20, 1);
        if (t.Icon != null) g.DrawImage(t.Icon, new Rectangle(r.Left + 8, H / 2 - 10, 20, 20));
        else { using (var b = new SolidBrush(Th.Line)) g.FillRectangle(b, r.Left + 8, H / 2 - 10, 20, 20); Term.Text(g, (t.Title.Length > 0 ? t.Title.Substring(0, 1) : "?").ToUpper(), fontT, Th.Text, r.Left + 13, H / 2 - 8); }
        if (labels) Term.Text(g, Term.Cut(t.Title, Math.Max(4, (bw - 40) / 7)), fontT, act ? Th.Amber : Th.Text, r.Left + 34, H / 2 - 8);
        hits.Add(new KeyValuePair<Rectangle, IntPtr>(r, t.Hwnd)); tx += bw + 4;
      }
    }
  }
}
