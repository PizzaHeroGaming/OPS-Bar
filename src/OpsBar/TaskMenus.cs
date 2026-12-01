using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ops {
// ------------------------------------------------------------------ right-click menus of the bar: an app on the taskbar, and the OPS (start) button
public class OpsMenuRenderer : ToolStripProfessionalRenderer {
  public OpsMenuRenderer() : base(new OpsMenuColors()) { RoundedEdges = false; }
  protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Th.Text; base.OnRenderArrow(e); }   // the default arrow is black on our dark menus
}
public class OpsMenuColors : ProfessionalColorTable {
  public override Color MenuItemSelected { get { return Color.FromArgb(40, 40, 40); } }
  public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(40, 40, 40); } }
  public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(40, 40, 40); } }
  public override Color MenuItemBorder { get { return Th.AmberDim; } }
  public override Color MenuBorder { get { return Th.Line; } }
  public override Color ToolStripDropDownBackground { get { return Th.Panel; } }
  public override Color SeparatorDark { get { return Th.Line; } }
  public override Color SeparatorLight { get { return Th.Line; } }
}
[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITmStore {
  [PreserveSig] int GetCount(out uint n);
  [PreserveSig] int GetAt(uint i, out TM_KEY key);
  [PreserveSig] int GetValue(ref TM_KEY key, ref TM_VAR v);
}
[StructLayout(LayoutKind.Sequential, Pack = 4)] struct TM_KEY { public Guid fmt; public uint id; }
[StructLayout(LayoutKind.Sequential)] struct TM_VAR { public ushort vt, r1, r2, r3; public IntPtr p, p2; }

// which app a window belongs to: "app:<id>" for Store apps, else the .exe path
public static class WinApp {
  delegate bool EnumChild(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumChild f, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid riid, out IntPtr ppv);
  [DllImport("ole32.dll")] static extern int PropVariantClear(ref TM_VAR v);
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, System.Text.StringBuilder s, ref int n);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr h, ref int n, System.Text.StringBuilder s);

  static int PidOf(IntPtr h) { int pid; GetWindowThreadProcessId(h, out pid); return pid; }
  static string NameOf(int pid) { try { return System.Diagnostics.Process.GetProcessById(pid).ProcessName.ToLowerInvariant(); } catch { return ""; } }
  // Store apps can live inside ApplicationFrameHost's window: the app's own process is the owner of a child window
  public static int AppPid(IntPtr h) {
    int pid = PidOf(h); if (NameOf(pid) != "applicationframehost") return pid;
    int found = 0; EnumChildWindows(h, (c, l) => { int p = PidOf(c); if (p != pid) { found = p; return false; } return true; }, IntPtr.Zero); return found;
  }
  public static string WindowId(IntPtr h) {   // explicit AppUserModelID of the window
    IntPtr pp = IntPtr.Zero;
    try {
      var iid = typeof(ITmStore).GUID; if (SHGetPropertyStoreForWindow(h, ref iid, out pp) != 0 || pp == IntPtr.Zero) return null;
      var st = (ITmStore)Marshal.GetObjectForIUnknown(pp); var k = new TM_KEY { fmt = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), id = 5 }; var v = new TM_VAR();
      if (st.GetValue(ref k, ref v) != 0) return null;
      string s = v.vt == 31 ? Marshal.PtrToStringUni(v.p) : null; PropVariantClear(ref v); return string.IsNullOrEmpty(s) ? null : s;
    } catch { return null; } finally { if (pp != IntPtr.Zero) Marshal.Release(pp); }
  }
  public static string Target(IntPtr hwnd) {
    var wid = WindowId(hwnd); if (wid != null && wid.IndexOf('!') > 0) return "app:" + wid;
    int pid = AppPid(hwnd); if (pid == 0) return null;
    IntPtr p = OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return null;   // PROCESS_QUERY_LIMITED_INFORMATION
    try {
      int n = 512; var sb = new System.Text.StringBuilder(n); if (GetApplicationUserModelId(p, ref n, sb) == 0 && sb.Length > 0) return "app:" + sb;
      n = 1024; sb = new System.Text.StringBuilder(n); return QueryFullProcessImageNameW(p, 0, sb, ref n) ? sb.ToString() : null;
    } finally { CloseHandle(p); }
  }
  public static string AppName(IntPtr hwnd, string target) {
    if (target != null && !target.StartsWith("app:")) try { var d = System.Diagnostics.FileVersionInfo.GetVersionInfo(target).FileDescription; return string.IsNullOrWhiteSpace(d) ? Path.GetFileNameWithoutExtension(target) : d.Trim(); } catch { return Path.GetFileNameWithoutExtension(target); }
    foreach (var a in ShellX.Known) if (a[1] == target) return a[0];
    var t = Tasks.Title(hwnd); int i = t.LastIndexOf(" - "); return i >= 0 && i < t.Length - 3 ? t.Substring(i + 3) : t.Length == 0 ? "app" : t;
  }
}

public static class TaskMenus {
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  public static Action<string, string> PinToLauncher;   // set by the launcher when it can edit pins
  static ShellMenu shell;

  public static ContextMenuStrip New() { return new ContextMenuStrip { BackColor = Th.Panel, ForeColor = Th.Text, ShowImageMargin = false, Font = Th.F(9.5f), Renderer = new OpsMenuRenderer() }; }
  static ToolStripMenuItem It(string t, Action a) { var i = new ToolStripMenuItem(t) { ForeColor = Th.Text, BackColor = Th.Panel }; if (a != null) i.Click += (s, e) => a(); return i; }
  static ToolStripMenuItem Sub(string t) { var i = It(t, null); ((ToolStripDropDownMenu)i.DropDown).ShowImageMargin = false; i.DropDown.BackColor = Th.Panel; i.DropDown.Renderer = new OpsMenuRenderer(); return i; }
  static void Line(ToolStripItemCollection c) { if (c.Count > 0 && !(c[c.Count - 1] is ToolStripSeparator)) c.Add(new ToolStripSeparator()); }
  static void Sys(IntPtr h, int cmd) { PostMessage(h, 0x0112, (IntPtr)cmd, IntPtr.Zero); }
  static void Go(string exe, string args) { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { Arguments = args ?? "", UseShellExecute = true }); } catch (Exception e) { Feed.Add(DateTime.Now, "ERR", exe + ": " + e.Message, true); } }
  static string Amp(string s) { return s.Replace("&", "&&"); }

  // ---- an app on the taskbar
  public static void ForWindow(IntPtr h, Control at, Point where) {
    if (shell != null) { shell.Dispose(); shell = null; }
    var m = New(); bool ext = (Control.ModifierKeys & Keys.Shift) != 0;
    string target = WinApp.Target(h), name = WinApp.AppName(h, target);
    int pid = WinApp.AppPid(h); var same = new List<IntPtr>(); foreach (var t in Tasks.List) if (t.Hwnd == h || WinApp.Target(t.Hwnd) == target) same.Add(t.Hwnd);
    if (target != null) {
      var nw = It("Open new " + Amp(name), () => ShellX.Launch(target)); nw.Font = new Font(m.Font, FontStyle.Bold); m.Items.Add(nw);
      m.Items.Add(It("Run new as administrator", () => ShellX.LaunchAdmin(name, target)));
      if (!target.StartsWith("app:")) m.Items.Add(It("Open file location", () => Go("explorer.exe", "/select,\"" + target + "\"")));
      var more = Sub("More Windows options"); more.DropDownItems.Add("…");   // filled when opened: asking every shell extension takes a moment
      more.DropDownOpening += (s, e) => {
        if (shell != null) return;
        more.DropDownItems.Clear(); shell = ShellMenu.For(ShellX.Parsing(target), App.Bar.Handle, ext);
        if (shell != null) shell.AddTo(more.DropDownItems, App.Bar.Handle, null);
        int bang = target.IndexOf('!'); if (target.StartsWith("app:") && bang > 4) more.DropDownItems.Add(It("App settings", () => Go("ms-settings:appsfeatures-app?" + target.Substring(4, bang - 4), null)));
        if (more.DropDownItems.Count == 0) more.DropDownItems.Add(new ToolStripMenuItem("(nothing more)") { Enabled = false });
      };
      m.Items.Add(more); Line(m.Items);
    }
    // the window itself (what Windows' own window menu has)
    bool min = IsIconic(h), max = IsZoomed(h); int st = GetWindowLong(h, -16);
    m.Items.Add(It("Switch to", () => Tasks.Activate(h, false)));
    var re = It("Restore", () => { if (min) Tasks.Activate(h, false); else Sys(h, 0xF120); }); re.Enabled = min || max; m.Items.Add(re);
    var mv = It("Move", () => { Tasks.Activate(h, false); Sys(h, 0xF010); }); mv.Enabled = !min && !max; 
    var sz = It("Size", () => { Tasks.Activate(h, false); Sys(h, 0xF000); }); sz.Enabled = !min && !max && (st & 0x40000) != 0;
    m.Items.Add(mv); m.Items.Add(sz);
    var mi = It("Minimise", () => Tasks.Minimise(h)); mi.Enabled = !min && (st & 0x20000) != 0; m.Items.Add(mi);
    var ma = It("Maximise", () => { Tasks.Activate(h, false); Sys(h, 0xF030); }); ma.Enabled = !max && (st & 0x10000) != 0; m.Items.Add(ma);
    Line(m.Items);
    // OPS
    m.Items.Add(It("Pin into OPS", () => Docker.Pin(h, true)));
    if (target != null && PinToLauncher != null) m.Items.Add(It("Pin app to launcher", () => PinToLauncher(name, target)));
    Line(m.Items);
    string proc = ""; try { proc = System.Diagnostics.Process.GetProcessById(pid).ProcessName.ToLowerInvariant(); } catch { }
    if (proc != "" && proc != "explorer" && pid != System.Diagnostics.Process.GetCurrentProcess().Id) {   // never the shell or OPS itself
      var kill = It("End task", () => { try { System.Diagnostics.Process.GetProcessById(pid).Kill(); Feed.Add(DateTime.Now, "APP", "ended " + name.ToLower()); } catch (Exception e) { Feed.Add(DateTime.Now, "ERR", "end task: " + e.Message, true); } });
      kill.ForeColor = Th.Bad; m.Items.Add(kill);
    }
    m.Items.Add(It("Close window", () => Tasks.Close(h)));
    if (same.Count > 1) m.Items.Add(It("Close all " + same.Count + " windows", () => { foreach (var x in same) Tasks.Close(x); }));
    m.Show(at, where, ToolStripDropDownDirection.AboveRight);
  }

  // ---- the OPS button: what Windows has on Start's right-click (Win+X); the bar adds its own entries after it
  static string Wt() { var p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\wt.exe"); return File.Exists(p) ? p : "powershell.exe"; }
  static void ShellCall(string method) { try { var t = Type.GetTypeFromProgID("Shell.Application"); t.InvokeMember(method, System.Reflection.BindingFlags.InvokeMethod, null, Activator.CreateInstance(t), null); } catch (Exception e) { Feed.Add(DateTime.Now, "ERR", method + ": " + e.Message, true); } }
  public static void AddStart(ToolStripItemCollection c) {
    c.Add(It("Installed apps", () => Go("ms-settings:appsfeatures", null)));
    c.Add(It("Power Options", () => Go("ms-settings:powersleep", null)));
    c.Add(It("Event Viewer", () => Go("eventvwr.msc", null)));
    c.Add(It("System", () => Go("ms-settings:about", null)));
    c.Add(It("Device Manager", () => Go("devmgmt.msc", null)));
    c.Add(It("Network Connections", () => Go("ms-settings:network", null)));
    c.Add(It("Disk Management", () => Go("diskmgmt.msc", null)));
    c.Add(It("Computer Management", () => Go("compmgmt.msc", null)));
    Line(c);
    c.Add(It("Terminal", () => Go(Wt(), null)));
    c.Add(It("Terminal (Admin)", () => ShellX.LaunchAdmin("Terminal", Wt())));
    Line(c);
    c.Add(It("Task Manager", () => Go("taskmgr.exe", null)));
    c.Add(It("Settings", () => Go("ms-settings:", null)));
    c.Add(It("File Explorer", () => Go("explorer.exe", null)));
    c.Add(It("Search", () => App.HubForm.OpenStart()));
    c.Add(It("Run…", () => ShellCall("FileRun")));
    Line(c);
    var off = Sub("Shut down or sign out");
    off.DropDownItems.Add(It("Sign out", () => Go("shutdown.exe", "/l")));
    off.DropDownItems.Add(It("Lock", () => Go("rundll32.exe", "user32.dll,LockWorkStation")));
    off.DropDownItems.Add(It("Sleep", () => Application.SetSuspendState(PowerState.Suspend, false, false)));
    off.DropDownItems.Add(It("Shut down", () => Go("shutdown.exe", "/s /t 0")));
    off.DropDownItems.Add(It("Restart", () => Go("shutdown.exe", "/r /t 0")));
    c.Add(off);
    c.Add(It("Show desktop", () => ShellCall("ToggleDesktop")));
    c.Add(It("Taskbar settings", () => Go("ms-settings:taskbar", null)));
  }
}
}
