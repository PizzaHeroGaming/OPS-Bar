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
        if (barRegistered) { var none = Rectangle.Empty; ExplorerAppBar.Send(ABM_REMOVE, bar, 0, ABE_BOTTOM, ref none); barRegistered = false; reserved = Rectangle.Empty; }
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
      uint cb = RegisterWindowMessage("OPSBarAppBarMsg"); var none = Rectangle.Empty;   // straight to Explorer, see ExplorerAppBar
      if (!barRegistered) { ExplorerAppBar.Send(ABM_NEW, bar, cb, ABE_BOTTOM, ref none); barRegistered = true; }
      var q = want; ExplorerAppBar.Send(ABM_QUERYPOS, bar, cb, ABE_BOTTOM, ref q);
      var sp = new Rectangle(q.Left, q.Bottom - height, q.Width, height); ExplorerAppBar.Send(ABM_SETPOS, bar, cb, ABE_BOTTOM, ref sp);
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

namespace Ops {
  // App-bar requests sent straight to EXPLORER's taskbar (2026-11-28). SHAppBarMessage delivers them to whichever window of class
  // Shell_TrayWnd it finds first - in Full mode that's OPS's own tray (ManagedShell), and the position never reaches Explorer. So the extra-monitor
  // bars' strips were never reserved (maximised windows went under them). This builds the same WM_COPYDATA message shell32
  // builds (APPBARMSGDATAV3, layout as in ManagedShell.Interop) and sends it to Explorer's Shell_TrayWnd; position replies come
  // back through shared memory like shell32 does it. Falls back to SHAppBarMessage when Explorer's taskbar isn't found.
  public static class ExplorerAppBar {
    [StructLayout(LayoutKind.Sequential)] struct RC { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct ABD3264 { public int cbSize; public uint hWnd; public uint uCallbackMessage; public uint uEdge; public RC rc; public long lParam; }   // 40 bytes
    [StructLayout(LayoutKind.Sequential)] struct MSG3 { public ABD3264 abd; public int dwMessage; public int pad1; public long hSharedMemory; public int dwSourceProcessId; public int pad3; }   // 64 bytes
    [StructLayout(LayoutKind.Sequential)] struct COPYDATA { public IntPtr dwData; public int cbData; public IntPtr lpData; }
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, ref COPYDATA l, uint flags, uint timeout, out IntPtr result);
    [DllImport("shlwapi.dll", EntryPoint = "#7")] static extern IntPtr SHAllocShared(IntPtr pv, uint cb, uint pid);
    [DllImport("shlwapi.dll", EntryPoint = "#8")] static extern IntPtr SHLockShared(IntPtr h, uint pid);
    [DllImport("shlwapi.dll", EntryPoint = "#9")] static extern bool SHUnlockShared(IntPtr p);
    [DllImport("shlwapi.dll", EntryPoint = "#10")] static extern bool SHFreeShared(IntPtr h, uint pid);
    [StructLayout(LayoutKind.Sequential)] struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RC rc; public IntPtr lParam; }
    [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] static extern uint GetWindowThreadProcessIdX(IntPtr h, out int pid);

    // msg: 0 NEW, 1 REMOVE, 2 QUERYPOS, 3 SETPOS. rc is updated with Explorer's answer for QUERYPOS / SETPOS.
    public static IntPtr Send(uint msg, IntPtr hwnd, uint callback, uint edge, ref Rectangle rc) {
      var tray = TaskbarCtl.ExplorerTray();
      if (tray == IntPtr.Zero) {   // no Explorer taskbar: the normal route
        var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = hwnd, uCallbackMessage = callback, uEdge = edge, rc = new RC { L = rc.Left, T = rc.Top, R = rc.Right, B = rc.Bottom } };
        var r0 = SHAppBarMessage(msg, ref d); rc = Rectangle.FromLTRB(d.rc.L, d.rc.T, d.rc.R, d.rc.B); return r0;
      }
      // the shared block must be made FOR EXPLORER: a handle made for our own process means nothing over there, and Explorer then
      // silently drops the position (that is what SHAppBarMessage does when it finds OPS's own tray first)
      int tpid; GetWindowThreadProcessIdX(tray, out tpid); uint target = (uint)tpid, me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
      var abd = new ABD3264 { cbSize = Marshal.SizeOf(typeof(ABD3264)), hWnd = (uint)hwnd.ToInt64(), uCallbackMessage = callback, uEdge = edge, rc = new RC { L = rc.Left, T = rc.Top, R = rc.Right, B = rc.Bottom } };
      bool wantsRect = msg == 2 || msg == 3;
      IntPtr shared = IntPtr.Zero, abdPtr = IntPtr.Zero, msgPtr = IntPtr.Zero;
      try {
        if (wantsRect) {
          abdPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(ABD3264))); Marshal.StructureToPtr(abd, abdPtr, false);
          shared = SHAllocShared(abdPtr, (uint)Marshal.SizeOf(typeof(ABD3264)), target);
        }
        var m = new MSG3 { abd = abd, dwMessage = (int)msg, hSharedMemory = shared.ToInt64(), dwSourceProcessId = (int)me };
        msgPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(MSG3))); Marshal.StructureToPtr(m, msgPtr, false);
        var cds = new COPYDATA { dwData = IntPtr.Zero, cbData = Marshal.SizeOf(typeof(MSG3)), lpData = msgPtr };
        IntPtr result; var sent = SendMessageTimeout(tray, 0x004A, hwnd, ref cds, 0x2, 3000, out result);   // WM_COPYDATA, SMTO_ABORTIFHUNG
        if (sent == IntPtr.Zero) App.Diag("app bar message " + msg + ": Explorer did not answer");
        if (wantsRect && shared != IntPtr.Zero) {
          var p = SHLockShared(shared, target);
          if (p != IntPtr.Zero) { var back = (ABD3264)Marshal.PtrToStructure(p, typeof(ABD3264)); rc = Rectangle.FromLTRB(back.rc.L, back.rc.T, back.rc.R, back.rc.B); SHUnlockShared(p); }
        }
        return result;
      } finally {
        if (shared != IntPtr.Zero) SHFreeShared(shared, target);
        if (abdPtr != IntPtr.Zero) Marshal.FreeHGlobal(abdPtr);
        if (msgPtr != IntPtr.Zero) Marshal.FreeHGlobal(msgPtr);
      }
    }
  }
}
