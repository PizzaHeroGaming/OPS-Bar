// Full mode: OPS's own notification area (system tray), so tray apps work without ever showing Windows' taskbar.
// Uses ManagedShell (Apache-2.0, github.com/cairoshell/ManagedShell, the library behind RetroBar): it becomes the
// window tray apps talk to, collects their icons, and forwards our clicks to the owning app exactly like Explorer does
// (left / right / double click, context menus, NIN_ messages). On exit it hands every icon back to Explorer.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Windows.Media.Imaging;
using ManagedShell.WindowsTray;
using MsIcon = ManagedShell.WindowsTray.NotifyIcon;
using WpfButton = System.Windows.Input.MouseButton;

namespace Ops {
  public static class OpsTray {
    static NotificationArea area;
    public static bool Running { get { return area != null && !area.IsFailed; } }
    public static event Action Changed;
    static readonly Dictionary<object, Bitmap> iconCache = new Dictionary<object, Bitmap>();

    public static void Start() {
      if (area != null) return;
      try {
        area = new NotificationArea(NotificationArea.DEFAULT_PINNED, new TrayService(), new ExplorerTrayService());
        area.Initialize();
        if (area.IsFailed) { App.Diag("tray: ManagedShell failed to start"); return; }
        area.TrayIcons.CollectionChanged += (s, e) => {
          if (e.NewItems != null) foreach (MsIcon n in e.NewItems) n.PropertyChanged += (s2, e2) => Raise();
          Raise();
        };
        foreach (var n in area.TrayIcons) n.PropertyChanged += (s2, e2) => Raise();
        App.Diag("tray: started, " + area.TrayIcons.Count + " icons");
      } catch (Exception e) { App.Diag("tray start: " + e); area = null; }
    }

    public static void Stop() { try { if (area != null) area.Dispose(); } catch { } area = null; }   // apps re-register with Explorer

    static void Raise() { if (Changed != null) try { Changed(); } catch { } }

    // icons to show: everything an app hasn't hidden, in arrival order (system ones like volume live in Quick Settings on Win11)
    public static List<MsIcon> Icons() {
      var l = new List<MsIcon>(); if (!Running) return l;
      foreach (var n in area.TrayIcons) if (!n.IsHidden && n.Icon != null) l.Add(n);
      return l;
    }

    public static Bitmap Image(MsIcon n) {
      var src = n.Icon as BitmapSource; if (src == null) return null;
      Bitmap b; if (iconCache.TryGetValue(src, out b)) return b;
      try {
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(src));
        using (var ms = new MemoryStream()) { enc.Save(ms); b = new Bitmap(new MemoryStream(ms.ToArray())); }
        if (iconCache.Count > 200) iconCache.Clear();
        iconCache[src] = b; return b;
      } catch { return null; }
    }

    static uint MouseParam() { var p = Cursor.Position; return (uint)((p.Y << 16) | (p.X & 0xFFFF)); }
    static WpfButton Btn(MouseButtons b) { return b == MouseButtons.Right ? WpfButton.Right : b == MouseButtons.Middle ? WpfButton.Middle : WpfButton.Left; }
    static void Place(MsIcon n, Rectangle screen) { n.Placement = new ManagedShell.Interop.NativeMethods.Rect { Left = screen.Left, Top = screen.Top, Right = screen.Width, Bottom = screen.Height }; }

    // the bar forwards its mouse events for an icon's rectangle (screen coordinates) here
    public static void Down(MsIcon n, MouseButtons b, Rectangle screen) { try { Place(n, screen); n.IconMouseDown(Btn(b), MouseParam(), SystemInformation.DoubleClickTime); } catch (Exception e) { App.Diag("tray down: " + e.Message); } }
    public static void Up(MsIcon n, MouseButtons b, Rectangle screen) { try { Place(n, screen); n.IconMouseUp(Btn(b), MouseParam(), SystemInformation.DoubleClickTime); } catch (Exception e) { App.Diag("tray up: " + e.Message); } }
    public static void Enter(MsIcon n, Rectangle screen) { try { Place(n, screen); n.IconMouseEnter(MouseParam()); } catch { } }
    public static void Leave(MsIcon n) { try { n.IconMouseLeave(MouseParam()); } catch { } }
    public static void Move(MsIcon n) { try { n.IconMouseMove(MouseParam()); } catch { } }
  }
}
