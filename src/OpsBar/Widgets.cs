// Pop-out widgets (v0.4.0, 2026-11-27, from user feedback): any hub panel can be detached into its own small always-on-top
// window that keeps updating without opening the hub. Right-click a panel in the hub (or OPS bar menu > Widgets) to pop it
// out. Per widget: drag to move, opacity, click-through, lock position, hide over full-screen apps. Saved in widgets.json.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ops {
  public class WidgetCfg { public string Kind; public int X, Y, W; public int Opacity = 100; public bool ClickThrough, Locked, HideFullscreen; }

  public class Widget : Layer {
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    public WidgetCfg Cfg; public MixerBase Mixer;
    readonly List<KeyValuePair<Rectangle, Action>> hits = new List<KeyValuePair<Rectangle, Action>>();
    int contentH = 160; Point shift = Point.Empty; bool hiddenFs; Point mouse = new Point(-1, -1);
    public const int Strip = 14;   // grab strip above the panel's label (drag here; for the mixer it's the only drag area)

    public Widget(WidgetCfg c) {
      Cfg = c; Zoom = Zm.Z; Draw = PaintWidget;
      if (c.Kind == "mixer") { Mixer = MixerBase.Create(); Mixer.MetersOn = true; }
      MouseDown += (s, e) => {
        if (e.Button != MouseButtons.Left || Cfg.Locked) return;
        if (Kind == "mixer" && e.Y > 18) return;          // the mixer uses the rest for its faders
        foreach (var h in hits) if (h.Key.Contains(e.Location)) return;   // a button in the panel
        ReleaseCapture(); SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero);   // WM_NCLBUTTONDOWN / HTCAPTION: Windows moves it
        Cfg.X = Left - shift.X; Cfg.Y = Top - shift.Y; Widgets.Save();
      };
      MouseUp += (s, e) => {
        if (e.Button == MouseButtons.Right) { if (Kind != "mixer" || e.Y <= 18) ShowMenu(); return; }
        if (e.Button != MouseButtons.Left) return;
        foreach (var h in hits.ToArray()) if (h.Key.Contains(e.Location)) { try { h.Value(); } catch (Exception ex) { App.Diag("widget click: " + ex.Message); } Render(); return; }
      };
      MouseMove += (s, e) => { mouse = e.Location; bool on = false; foreach (var h in hits) if (h.Key.Contains(e.Location)) on = true; Cursor = on ? Cursors.Hand : Cfg.Locked || (Kind == "mixer" && e.Y > 18) ? Cursors.Default : Cursors.SizeAll; };
      HandleCreated += (s, e) => { if (Mixer != null) { Mixer.Attach(this); Mixer.Opened(); } ApplyClickThrough(); };
    }
    public string Kind { get { return Cfg.Kind; } }
    public static string Title(string kind) {
      switch (kind) { case "sys": return "System status"; case "log": return "Activity log"; case "mc": return "Minecraft"; case "routine": return "Routine";
        case "discord": return "Discord voice"; case "local": return "Local node"; case "mixer": return "Audio mixer"; default: return kind; }
    }
    int DefaultW { get { return Kind == "mixer" ? 900 : Kind == "log" ? 520 : 420; } }

    void PaintWidget(Graphics g) {
      int W = LW, L = 8, y = Strip + 6; hits.Clear();
      // grab strip: a faint bar with a menu glyph, so there's always somewhere to drag / right-click
      if (Kind != "mixer") {
        using (var b = new SolidBrush(Color.FromArgb(Cfg.Locked ? 0 : 90, 10, 10, 10))) g.FillRectangle(b, L, 0, W - 2 * L, Strip - 2);
        if (!Cfg.Locked) Term.Text(g, "⋮⋮", Term.Tiny, Th.Muted, W / 2 - 8, 0);
      }
      using (var bk = new SolidBrush(Color.FromArgb(150, 4, 4, 4))) g.FillRectangle(bk, Kind == "mixer" ? 1 : L, Kind == "mixer" ? 10 : y, W - (Kind == "mixer" ? 3 : 2 * L), Math.Max(10, contentH - (Kind == "mixer" ? 13 : y + 8)));
      int b2;
      switch (Kind) {
        case "sys": b2 = Panes.Sys(g, L, y, W - 2 * L); break;
        case "log": b2 = Panes.Log(g, L, y, W - 2 * L, 300); break;
        case "mc": b2 = App.Has("mc") ? Panes.Mc(g, L, y, W - 2 * L) : Missing(g, L, y, W, "MINECRAFT"); break;
        case "routine": b2 = App.Has("routine") ? Panes.Routine(g, L, y, W - 2 * L) : Missing(g, L, y, W, "ROUTINE"); break;
        case "discord": b2 = DiscordPane.Paint(g, L, y, W - 2 * L, hits, 420); break;
        case "local": b2 = Panes.Local(g, L, y, W - 2 * L); break;
        case "mixer":
          Mixer.Draw(g, W, Math.Max(200, LH)); b2 = 282; break;   // drawn at 0,0 so its own click areas line up; drag by its label row
        default: b2 = y + 40; break;
      }
      contentH = b2 + 8;
    }
    int Missing(Graphics g, int L, int y, int W, string title) {
      var r = new Rectangle(L, y, W - 2 * L, 44); Term.Box(g, r, "--", title, "NO DATA");
      Term.Text(g, "> no " + title.ToLower() + " data from the feed", Term.Small, Th.Muted, L + 14, y + 16); return r.Bottom;
    }

    // redraw; grows/shrinks to fit the panel (one extra pass when the height changed)
    public void Refresh2() {
      if (IsDisposed) return;
      Render();
      int want = (int)Math.Ceiling(contentH * Zoom), wantW = (int)Math.Ceiling(Cfg.W * Zoom);
      if (Math.Abs(Height - want) > 1 || Width != wantW) { Size = new Size(wantW, Math.Max(40, want)); Render(); }
    }
    public void PlaceFromCfg() {
      if (Cfg.W <= 0) Cfg.W = DefaultW;
      var r = new Rectangle(Cfg.X, Cfg.Y, (int)(Cfg.W * Zoom), 60); bool seen = false;
      foreach (var sc in Screen.AllScreens) if (sc.WorkingArea.IntersectsWith(r)) seen = true;
      if (!seen) { var wa = Screen.PrimaryScreen.WorkingArea; Cfg.X = wa.Left + wa.Width / 2 - r.Width / 2; Cfg.Y = wa.Top + 80; }   // its monitor is gone: bring it back
      Bounds = new Rectangle(Cfg.X + shift.X, Cfg.Y + shift.Y, (int)(Cfg.W * Zoom), Math.Max(40, (int)(contentH * Zoom)));
      Alpha = (byte)(255 * Math.Max(15, Math.Min(100, Cfg.Opacity)) / 100);
    }
    public void ApplyClickThrough() {
      if (!IsHandleCreated) return; int ex = GetWindowLong(Handle, -20);
      SetWindowLong(Handle, -20, Cfg.ClickThrough ? ex | 0x20 : ex & ~0x20);
    }
    public void KeepOnTop() {   // other topmost windows (and Explorer) can end up above us; quietly re-assert
      if (Visible && !hiddenFs && !(App.HubForm != null && App.HubForm.Active)) SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
    }
    // OLED care: a 1 px walk around the saved spot every few minutes
    static readonly Point[] walk = { new Point(0, 0), new Point(1, 0), new Point(1, 1), new Point(0, 1) };
    public void PixelShift(int step) { shift = walk[step % walk.Length]; Location = new Point(Cfg.X + shift.X, Cfg.Y + shift.Y); Present(); }
    public void CheckFullscreen() {
      bool fs = false;
      if (Cfg.HideFullscreen) {
        var h = GetForegroundWindow(); RECT r;
        if (h != IntPtr.Zero && h != Handle && GetWindowRect(h, out r)) {
          var sb = new System.Text.StringBuilder(64); GetClassName(h, sb, 64); var c = sb.ToString();
          var b = Screen.FromControl(this).Bounds;
          fs = c != "Progman" && c != "WorkerW" && c != "Shell_TrayWnd" && r.L <= b.Left && r.T <= b.Top && r.R >= b.Right && r.B >= b.Bottom;
        }
      }
      if (fs != hiddenFs) { hiddenFs = fs; Sync(); }
    }
    bool hubHidden;   // the open hub shows the same panels: widgets step aside until it closes
    public void HubOpen(bool open) { if (open != hubHidden) { hubHidden = open; Sync(); } }
    void Sync() { bool show = !hiddenFs && !hubHidden; if (show && !Visible) { Show(); Present(); } else if (!show && Visible) Hide(); }

    void ShowMenu() {
      var m = new ContextMenuStrip { ShowImageMargin = false, BackColor = Th.Panel, ForeColor = Th.Text, Font = Th.F(9.5f) };
      m.Items.Add(new ToolStripMenuItem(Title(Kind).ToUpper()) { Enabled = false });
      var op = new ToolStripMenuItem("Opacity") { BackColor = Th.Panel, ForeColor = Th.Text };
      foreach (var v in new[] { 100, 85, 70, 55, 40 }) { int vv = v; var it = new ToolStripMenuItem(v + "%") { Checked = Cfg.Opacity == v, BackColor = Th.Panel, ForeColor = Th.Text };
        it.Click += (s, e) => { Cfg.Opacity = vv; Alpha = (byte)(255 * vv / 100); Present(); Widgets.Save(); }; op.DropDownItems.Add(it); }
      m.Items.Add(op);
      if (Kind != "mixer" && Kind != "sys") {
        var wd = new ToolStripMenuItem("Width") { BackColor = Th.Panel, ForeColor = Th.Text };
        foreach (var v in new[] { 340, 420, 520, 640 }) { int vv = v; var it = new ToolStripMenuItem(v + " px") { Checked = Cfg.W == v, BackColor = Th.Panel, ForeColor = Th.Text };
          it.Click += (s, e) => { Cfg.W = vv; Refresh2(); Widgets.Save(); }; wd.DropDownItems.Add(it); }
        m.Items.Add(wd);
      }
      var ct = new ToolStripMenuItem("Click-through (turn off again from the OPS bar menu)") { Checked = Cfg.ClickThrough };
      ct.Click += (s, e) => { Cfg.ClickThrough = !Cfg.ClickThrough; ApplyClickThrough(); Widgets.Save(); }; m.Items.Add(ct);
      var lk = new ToolStripMenuItem("Lock position") { Checked = Cfg.Locked }; lk.Click += (s, e) => { Cfg.Locked = !Cfg.Locked; Render(); Widgets.Save(); }; m.Items.Add(lk);
      var fs = new ToolStripMenuItem("Hide over full-screen apps") { Checked = Cfg.HideFullscreen }; fs.Click += (s, e) => { Cfg.HideFullscreen = !Cfg.HideFullscreen; CheckFullscreen(); Widgets.Save(); }; m.Items.Add(fs);
      m.Items.Add(new ToolStripSeparator());
      m.Items.Add("Close widget", null, (s, e) => Widgets.Close(Kind));
      m.Show(Cursor.Position);
    }
    protected override void OnFormClosed(FormClosedEventArgs e) { if (Mixer != null) try { Mixer.MetersOn = false; Mixer.Closed(); } catch { } base.OnFormClosed(e); }
  }

  public static class Widgets {
    public static readonly string[] Kinds = { "sys", "log", "mc", "routine", "discord", "local", "mixer" };
    static readonly List<Widget> open = new List<Widget>();
    static List<WidgetCfg> cfgs = new List<WidgetCfg>();
    static System.Windows.Forms.Timer slow, fast; static int tick;
    static string FilePath { get { return Path.Combine(App.Dir, "widgets.json"); } }
    public static event Action Changed;

    public static bool Available(string kind) {
      if (kind == "mc" || kind == "routine") return App.Has(kind);
      if (kind == "local") return App.St.Local != null;
      return true;
    }
    public static bool IsOpen(string kind) { foreach (var w in open) if (w.Kind == kind) return true; return false; }
    public static bool MixerOpen { get { return IsOpen("mixer"); } }

    public static void Start() {
      Load();
      foreach (var c in cfgs.ToArray()) Show(c);
      slow = new System.Windows.Forms.Timer { Interval = 1000 };
      slow.Tick += (s, e) => {
        tick++;
        foreach (var w in open.ToArray()) {
          if (w.Kind == "discord") DiscordRpc.Fast = true;   // the hub turns fast polling off when it closes
          if (w.Kind != "mixer") w.Refresh2();
          w.CheckFullscreen(); if (tick % 2 == 0) w.KeepOnTop();
          if (tick % 180 == 0) w.PixelShift(tick / 180);
        }
      };
      slow.Start();
      fast = new System.Windows.Forms.Timer { Interval = 50 };   // mixer meters
      fast.Tick += (s, e) => {
        bool hub = (App.HubForm != null && App.HubForm.Active) || SettingsForm.IsShowing;
        foreach (var w in open.ToArray()) { w.HubOpen(hub); if (w.Kind == "mixer" && w.Visible) w.Refresh2(); }
      };
      fast.Start();
      App.Updated += () => { foreach (var w in open.ToArray()) if (w.Kind != "mixer") w.Refresh2(); };
    }

    public static void Toggle(string kind) { if (IsOpen(kind)) Close(kind); else Open(kind, Point.Empty); }
    // at: screen point to put it near (e.g. where the hub panel was right-clicked); empty = remembered spot / screen centre
    public static void Open(string kind, Point at) {
      if (IsOpen(kind)) return;
      var c = cfgs.Find(x => x.Kind == kind);
      if (c == null) {
        c = new WidgetCfg { Kind = kind };
        var sc = at != Point.Empty ? Screen.FromPoint(at) : Screen.PrimaryScreen; var wa = sc.WorkingArea;
        int w = (int)((kind == "mixer" ? 900 : kind == "log" ? 520 : 420) * Zm.Z), h = (int)((kind == "mixer" ? 282 : kind == "log" ? 330 : 200) * Zm.Z);
        if (w > wa.Width - 40) { w = wa.Width - 40; c.W = (int)(w / Zm.Z); }
        var spot = FreeSpot(wa, w, h, at); c.X = spot.X; c.Y = spot.Y;
        cfgs.Add(c);
      }
      Show(c); Save(); Feed.Add(DateTime.Now, "UI", "widget out: " + Widget.Title(kind).ToLower());
    }
    // first place (top-right first, then down, then leftwards) that doesn't cover another widget; near "at" when given
    static Point FreeSpot(Rectangle wa, int w, int h, Point at) {
      Func<Rectangle, bool> free = r => { if (!wa.Contains(r)) return false; foreach (var o in open) if (o.Bounds.IntersectsWith(Rectangle.Inflate(r, 6, 6))) return false; return true; };
      if (at != Point.Empty) { var r0 = new Rectangle(Math.Max(wa.Left, Math.Min(at.X - w / 2, wa.Right - w)), Math.Max(wa.Top, Math.Min(at.Y - 20, wa.Bottom - h)), w, h); if (free(r0)) return r0.Location; }
      Point best = new Point(wa.Left + (wa.Width - w) / 2, wa.Top + 40); long bestCover = long.MaxValue;
      for (int x = Math.Max(wa.Left, wa.Right - w - 20); x >= wa.Left; x -= 40)
        for (int y = wa.Top + 20; y + h <= wa.Bottom; y += 20) {
          var r = new Rectangle(x, y, w, h); if (free(r)) return r.Location;
          long cover = 0; foreach (var o in open) { var i = Rectangle.Intersect(o.Bounds, r); cover += (long)i.Width * i.Height; }   // no free spot: cover the least
          if (cover < bestCover) { bestCover = cover; best = r.Location; }
        }
      return best;
    }
    static void Show(WidgetCfg c) {
      try {
        var w = new Widget(c); w.PlaceFromCfg(); open.Add(w); w.Show(); w.Refresh2(); w.PlaceFromCfg(); w.Present();
        if (w.Mixer != null) w.Mixer.Refresh();
      } catch (Exception e) { App.Diag("widget " + c.Kind + ": " + e.Message); }
      if (Changed != null) Changed();
    }
    public static void Close(string kind) {
      foreach (var w in open.ToArray()) if (w.Kind == kind) { open.Remove(w); try { w.Close(); w.Dispose(); } catch { } }
      cfgs.RemoveAll(x => x.Kind == kind); Save();
      if (Changed != null) Changed();
    }
    public static void ClickThroughOffAll() { foreach (var w in open) { w.Cfg.ClickThrough = false; w.ApplyClickThrough(); } Save(); }
    public static void UnlockAll() { foreach (var w in open) { w.Cfg.Locked = false; w.Render(); } Save(); }

    // ---- widgets.json
    static void Load() {
      cfgs.Clear();
      try {
        if (!File.Exists(FilePath)) return;
        foreach (var o in State.L(State.Parse(File.ReadAllText(FilePath)), "widgets")) {
          var k = State.S(o, "kind"); if (Array.IndexOf(Kinds, k) < 0) continue;
          cfgs.Add(new WidgetCfg { Kind = k, X = State.I(o, "x", 100), Y = State.I(o, "y", 100), W = State.I(o, "w", 0), Opacity = State.I(o, "opacity", 100),
            ClickThrough = State.V(o, "clickThrough") is bool && (bool)State.V(o, "clickThrough"), Locked = State.V(o, "locked") is bool && (bool)State.V(o, "locked"),
            HideFullscreen = State.V(o, "hideFullscreen") is bool && (bool)State.V(o, "hideFullscreen") });
        }
      } catch (Exception e) { App.Diag("widgets.json: " + e.Message); }
    }
    public static void Save() {
      try {
        var list = new List<object>();
        foreach (var c in cfgs) list.Add(new Dictionary<string, object> { { "kind", c.Kind }, { "x", c.X }, { "y", c.Y }, { "w", c.W }, { "opacity", c.Opacity },
          { "clickThrough", c.ClickThrough }, { "locked", c.Locked }, { "hideFullscreen", c.HideFullscreen } });
        var json = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "widgets", list } });
        File.WriteAllText(FilePath, Settings.Pretty(json), new System.Text.UTF8Encoding(false));
      } catch (Exception e) { App.Diag("save widgets: " + e.Message); }
    }

    // OPS bar right-click menu: Widgets > ...
    public static ToolStripMenuItem MenuItem() {
      var root = new ToolStripMenuItem("Widgets (always on top)") { BackColor = Th.Panel, ForeColor = Th.Text };
      root.DropDown.BackColor = Th.Panel;
      root.DropDownOpening += (s, e) => {
        root.DropDownItems.Clear();
        foreach (var k in Kinds) { if (!Available(k) && !IsOpen(k)) continue; var kk = k;
          var it = new ToolStripMenuItem(Widget.Title(k)) { Checked = IsOpen(k), BackColor = Th.Panel, ForeColor = Th.Text }; it.Click += (a, b) => Toggle(kk); root.DropDownItems.Add(it); }
        root.DropDownItems.Add(new ToolStripSeparator());
        var ct = new ToolStripMenuItem("Turn click-through off on all") { BackColor = Th.Panel, ForeColor = Th.Text }; ct.Click += (a, b) => ClickThroughOffAll(); root.DropDownItems.Add(ct);
        var ul = new ToolStripMenuItem("Unlock all") { BackColor = Th.Panel, ForeColor = Th.Text }; ul.Click += (a, b) => UnlockAll(); root.DropDownItems.Add(ul);
        var tip = new ToolStripMenuItem("Tip: right-click a panel in the hub to pop it out") { Enabled = false, BackColor = Th.Panel }; root.DropDownItems.Add(tip);
      };
      root.DropDownItems.Add("…");   // so the arrow shows; rebuilt on open
      return root;
    }
    // hub: right-click on a panel
    public static void PopMenu(string kind, Point screenAt, Action extra, string extraLabel) {
      var m = new ContextMenuStrip { ShowImageMargin = false, BackColor = Th.Panel, ForeColor = Th.Text, Font = Th.F(9.5f) };
      if (IsOpen(kind)) m.Items.Add("Close " + Widget.Title(kind).ToLower() + " widget", null, (s, e) => Close(kind));
      else m.Items.Add("Pop out " + Widget.Title(kind).ToLower() + " (always on top)", null, (s, e) => Open(kind, screenAt));
      if (extra != null) m.Items.Add(extraLabel, null, (s, e) => extra());
      m.Show(screenAt);
    }
  }
}
