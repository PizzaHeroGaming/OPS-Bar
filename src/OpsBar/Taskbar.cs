// Full taskbar mode: Windows' own taskbar is hidden and OPS takes over the bottom of the screen.
//  - Windows' taskbar goes auto-hide (so it gives up its screen space) and its window is hidden.
//  - The OPS bar registers as an app bar, so maximised windows stop above it like they do for the real taskbar.
//  - Peek(): shows Windows' taskbar for a moment (tray icons, Wi-Fi, volume...) and hides it again once it's left.
//  - Everything is undone on exit, on a switch to Overlay and on uninstall. The original auto-hide state is kept in
//    taskbar-state.txt so a crash or a killed process is repaired on the next start (or by the uninstaller).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ops {
  public static class TaskbarCtl {
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam; }
    [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
    const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3, ABM_GETSTATE = 4, ABM_SETSTATE = 10, ABE_BOTTOM = 3;
    const int ABS_AUTOHIDE = 1, ABS_ALWAYSONTOP = 2;

    public static bool Active { get; private set; }
    public static bool Peeking { get; private set; }
    static IntPtr bar; static bool barRegistered; static DateTime peekAt, outsideSince = DateTime.MaxValue;
    static string StateFile { get { return Path.Combine(App.Dir ?? Installer.DataDir, "taskbar-state.txt"); } }

    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    // Explorer's taskbar — NOT the Shell_TrayWnd that OPS's own tray (ManagedShell) creates in this process
    public static IntPtr ExplorerTray() {
      int me = System.Diagnostics.Process.GetCurrentProcess().Id; IntPtr h = IntPtr.Zero;
      while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_TrayWnd", null)) != IntPtr.Zero) { int pid; GetWindowThreadProcessId(h, out pid); if (pid != me) return h; }
      return IntPtr.Zero;
    }
    static List<IntPtr> TrayWindows() {
      var l = new List<IntPtr>(); var main = ExplorerTray(); if (main != IntPtr.Zero) l.Add(main);
      IntPtr h = IntPtr.Zero; while ((h = FindWindowEx(IntPtr.Zero, h, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) l.Add(h);
      return l;
    }
    static int GetState() { var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = ExplorerTray() }; return (int)SHAppBarMessage(ABM_GETSTATE, ref d); }
    static void SetState(int st) { var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = ExplorerTray(), lParam = new IntPtr(st) }; SHAppBarMessage(ABM_SETSTATE, ref d); }

    // ---- enter / leave
    public static void Enter(Form opsBar) {
      bar = opsBar.Handle;
      try {
        if (!File.Exists(StateFile)) File.WriteAllText(StateFile, GetState().ToString());   // remember the user's own auto-hide choice once
        SetState(ABS_AUTOHIDE | ABS_ALWAYSONTOP);
        foreach (var h in TrayWindows()) ShowWindow(h, 0);
        Active = true; App.Diag("full taskbar mode on");
      } catch (Exception e) { App.Diag("full mode: " + e.Message); }
    }

    public static void Leave() {
      try {
        if (barRegistered) { var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = bar }; SHAppBarMessage(ABM_REMOVE, ref d); barRegistered = false; reserved = Rectangle.Empty; }
        RestoreWindows();
        Active = false; Peeking = false;
      } catch (Exception e) { App.Diag("leave full mode: " + e.Message); }
    }

    // Undo everything we may have done (also safe to call when we did nothing): used at start in Overlay mode and by uninstall.
    public static void RestoreWindows() {
      foreach (var h in TrayWindows()) ShowWindow(h, 5);   // SW_SHOW
      try {
        if (File.Exists(StateFile)) { int st; if (int.TryParse(File.ReadAllText(StateFile).Trim(), out st)) SetState(st); File.Delete(StateFile); App.Diag("taskbar auto-hide restored"); }
      } catch { }
    }

    // ---- the OPS bar's reserved strip at the bottom of the main screen
    static Rectangle reserved = Rectangle.Empty;
    public static Rectangle ReserveBottom(int height) {
      var b = Screen.PrimaryScreen.Bounds;
      var want = new Rectangle(b.Left, b.Bottom - height, b.Width, height);
      if (barRegistered && reserved == want) return reserved;   // only talk to Windows when the screen actually changed
      var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = bar, uEdge = ABE_BOTTOM };
      if (!barRegistered) { d.uCallbackMessage = RegisterWindowMessage("OPSBarAppBarMsg"); SHAppBarMessage(ABM_NEW, ref d); barRegistered = true; }
      d.rc = new RECT { L = b.Left, R = b.Right, T = b.Bottom - height, B = b.Bottom };
      SHAppBarMessage(ABM_QUERYPOS, ref d); d.rc.T = d.rc.B - height;
      SHAppBarMessage(ABM_SETPOS, ref d);
      reserved = want; return want;
    }

    // ---- tray peek
    public static void Peek() {
      if (!Active) return;
      Peeking = true; peekAt = DateTime.Now; outsideSince = DateTime.MaxValue;
      var main = ExplorerTray();
      foreach (var h in TrayWindows()) ShowWindow(h, 5);
      SetForegroundWindow(main);
      // Win+B = Windows' own "focus the notification area" shortcut: it slides an auto-hide taskbar up and keeps it up while focused.
      // Tagged 0x0F5C so OPS's own Win-key hook lets it through.
      var tag = new UIntPtr(0x0F5C);
      keybd_event(0x5B, 0, 0, tag); keybd_event(0x42, 0, 0, tag); keybd_event(0x42, 0, 2, tag); keybd_event(0x5B, 0, 2, tag);
    }
    [DllImport("user32.dll")] static extern void keybd_event(byte v, byte s, uint f, UIntPtr e);
    // Win+<key> tagged so OPS's own Win-key hook lets it through: A = Quick Settings (Wi-Fi, volume, battery), N = notifications + calendar
    public static void WinKey(byte vk) { var tag = new UIntPtr(0x0F5C); keybd_event(0x5B, 0, 0, tag); keybd_event(vk, 0, 0, tag); keybd_event(vk, 0, 2, tag); keybd_event(0x5B, 0, 2, tag); }

    // called by the bar's timer: keeps Windows' taskbar hidden (Explorer re-shows it now and then) and ends a peek
    public static void Tick() {
      if (!Active) return;
      if (Peeking) {
        var main = ExplorerTray(); RECT r; GetWindowRect(main, out r);
        var fg = GetForegroundWindow(); var root = GetAncestor(fg, 2); var c = Cursor.Position;
        bool over = c.X >= r.L && c.X < r.R && c.Y >= r.T - 2 && c.Y <= r.B;
        bool trayish = root == main || IsShellPopup(fg);
        if (over || trayish || (DateTime.Now - peekAt).TotalSeconds < 2) { outsideSince = DateTime.MaxValue; return; }
        if (outsideSince == DateTime.MaxValue) { outsideSince = DateTime.Now; return; }
        if ((DateTime.Now - outsideSince).TotalMilliseconds < 1200) return;
        Peeking = false;
      }
      foreach (var h in TrayWindows()) if (IsWindowVisible(h)) ShowWindow(h, 0);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
    static bool IsShellPopup(IntPtr h) {   // tray overflow, quick settings, calendar, notification flyouts
      var sb = new System.Text.StringBuilder(64); GetClassName(h, sb, 64); var c = sb.ToString();
      return c == "TopLevelWindowForOverflowXamlIsland" || c == "Windows.UI.Core.CoreWindow" || c == "NotifyIconOverflowWindow" || c == "Xaml_WindowedPopupClass" || c.StartsWith("ControlCenter");
    }
  }
}
