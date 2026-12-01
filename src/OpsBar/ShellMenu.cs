using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Ops {
// ------------------------------------------------------------------ Windows' own right-click commands for an app, shown in OPS style
// Asks the shell for the item's real context menu (IContextMenu), copies it into an OPS-drawn menu and runs the chosen
// command through the shell, so every app offers exactly what Windows offers for it.
[ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISmFolder {
  [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eaten, out IntPtr pidl, IntPtr attrs);
  [PreserveSig] int EnumObjects(IntPtr hwnd, int flags, out IntPtr e);
  [PreserveSig] int BindToObject(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
  [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);
  [PreserveSig] int CompareIDs(IntPtr l, IntPtr a, IntPtr b);
  [PreserveSig] int CreateViewObject(IntPtr hwnd, ref Guid riid, out IntPtr ppv);
  [PreserveSig] int GetAttributesOf(uint n, [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls, ref uint flags);
  [PreserveSig] int GetUIObjectOf(IntPtr hwnd, uint n, [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls, ref Guid riid, IntPtr rgf, out IntPtr ppv);
}
[StructLayout(LayoutKind.Sequential)] struct SM_INVOKE {
  public int cbSize, fMask; public IntPtr hwnd, verb; [MarshalAs(UnmanagedType.LPStr)] public string parameters; [MarshalAs(UnmanagedType.LPStr)] public string directory; public int show, hotKey; public IntPtr icon;
  [MarshalAs(UnmanagedType.LPStr)] public string title; public IntPtr verbW; [MarshalAs(UnmanagedType.LPWStr)] public string parametersW; [MarshalAs(UnmanagedType.LPWStr)] public string directoryW; [MarshalAs(UnmanagedType.LPWStr)] public string titleW; public int px, py;
}
[ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISmMenu {
  [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint first, uint last, uint flags);
  [PreserveSig] int InvokeCommand(ref SM_INVOKE info);
  [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr res, IntPtr buf, uint cch);
}
[ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISmMenu2 {
  [PreserveSig] int QueryContextMenu(IntPtr hmenu, uint index, uint first, uint last, uint flags);
  [PreserveSig] int InvokeCommand(ref SM_INVOKE info);
  [PreserveSig] int GetCommandString(UIntPtr id, uint type, IntPtr res, IntPtr buf, uint cch);
  [PreserveSig] int HandleMenuMsg(uint msg, IntPtr w, IntPtr l);
}
public class ShellMenu : IDisposable {
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MII { public int cbSize, fMask, fType, fState, wID; public IntPtr hSub, hOn, hOff, data, text; public int cch; public IntPtr hbmp; }
  [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr pbc, out IntPtr pidl, uint sfgao, out uint attrs);
  [DllImport("shell32.dll")] static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr ppv, out IntPtr child);
  [DllImport("ole32.dll")] static extern void CoTaskMemFree(IntPtr p);
  [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
  [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr h);
  [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMenuItemInfoW(IntPtr h, uint i, bool byPos, ref MII mii);

  public class Entry { public string Text, Verb = ""; public int Id; public bool Enabled, Sep; public List<Entry> Kids; }
  public List<Entry> Items = new List<Entry>();
  ISmMenu cm; ISmMenu2 cm2; IntPtr hmenu; const int First = 1;

  // null when the shell has no menu for it (missing shortcut, removed app ...). extended = Shift held, like Windows.
  public static ShellMenu For(string parsing, IntPtr owner, bool extended) {
    IntPtr pidl = IntPtr.Zero, pf = IntPtr.Zero, pm = IntPtr.Zero;
    try {
      uint a; if (SHParseDisplayName(parsing, IntPtr.Zero, out pidl, 0, out a) != 0 || pidl == IntPtr.Zero) return null;
      IntPtr child; var iidF = typeof(ISmFolder).GUID; if (SHBindToParent(pidl, ref iidF, out pf, out child) != 0) return null;
      var folder = (ISmFolder)Marshal.GetObjectForIUnknown(pf); var iidM = typeof(ISmMenu).GUID;
      if (folder.GetUIObjectOf(owner, 1, new[] { child }, ref iidM, IntPtr.Zero, out pm) != 0 || pm == IntPtr.Zero) return null;
      var sm = new ShellMenu(); sm.cm = (ISmMenu)Marshal.GetObjectForIUnknown(pm); sm.cm2 = sm.cm as ISmMenu2;
      sm.hmenu = CreatePopupMenu();
      if (sm.cm.QueryContextMenu(sm.hmenu, 0, First, 0x7FFF, extended ? 0x100u : 0u) < 0) { sm.Dispose(); return null; }
      sm.Items = sm.Read(sm.hmenu, 0); return sm;
    } catch (Exception e) { App.Diag("shell menu: " + e.Message); return null; }
    finally { if (pm != IntPtr.Zero) Marshal.Release(pm); if (pf != IntPtr.Zero) Marshal.Release(pf); if (pidl != IntPtr.Zero) CoTaskMemFree(pidl); }
  }
  List<Entry> Read(IntPtr h, int depth) {
    var res = new List<Entry>(); int n = GetMenuItemCount(h); IntPtr buf = Marshal.AllocHGlobal(1040);
    try {
      for (int i = 0; i < n; i++) {
        Marshal.WriteInt16(buf, 0, 0);
        var m = new MII { cbSize = Marshal.SizeOf(typeof(MII)), fMask = 0x100 | 0x40 | 0x2 | 0x4 | 0x1, text = buf, cch = 500 };
        if (!GetMenuItemInfoW(h, (uint)i, true, ref m)) continue;
        if ((m.fType & 0x800) != 0) { res.Add(new Entry { Sep = true }); continue; }
        var t = Marshal.PtrToStringUni(buf) ?? ""; int tab = t.IndexOf('\t'); if (tab >= 0) t = t.Substring(0, tab);
        if (t.Trim().Length == 0) continue;   // owner-drawn entry without text
        var e = new Entry { Text = t, Id = m.wID, Enabled = (m.fState & 3) == 0 };
        if (m.hSub != IntPtr.Zero) {
          if (depth >= 2) continue;
          if (cm2 != null) try { cm2.HandleMenuMsg(0x117, m.hSub, (IntPtr)i); } catch { }   // WM_INITMENUPOPUP: submenus like Send to fill themselves on demand
          e.Kids = Read(m.hSub, depth + 1); if (e.Kids.Count == 0) continue;
        } else if (m.wID >= First && m.wID <= 0x7FFF) e.Verb = VerbOf(m.wID - First);
        else continue;
        res.Add(e);
      }
    } finally { Marshal.FreeHGlobal(buf); }
    return res;
  }
  string VerbOf(int offset) {
    IntPtr b = Marshal.AllocHGlobal(520);
    try { Marshal.WriteInt16(b, 0, 0); return cm.GetCommandString((UIntPtr)offset, 4, IntPtr.Zero, b, 256) == 0 ? (Marshal.PtrToStringUni(b) ?? "").ToLowerInvariant() : ""; }
    catch { return ""; } finally { Marshal.FreeHGlobal(b); }
  }
  public Entry Find(string verb) { foreach (var e in Items) if (e.Verb == verb && e.Enabled) return e; return null; }
  public void Invoke(Entry e, IntPtr owner) {
    try {
      var v = (IntPtr)(e.Id - First);
      var ci = new SM_INVOKE { cbSize = Marshal.SizeOf(typeof(SM_INVOKE)), fMask = 0x4000 | 0x100000, hwnd = owner, verb = v, verbW = v, show = 1 };   // UNICODE | ASYNCOK
      int hr = cm.InvokeCommand(ref ci); if (hr < 0 && hr != unchecked((int)0x800704C7)) App.Diag("shell verb " + e.Verb + " -> 0x" + hr.ToString("x8"));   // 4C7 = cancelled
    } catch (Exception x) { Feed.Add(DateTime.Now, "ERR", "shell command: " + x.Message, true); }
  }
  // Left out: what OPS replaces (Windows' own Start/taskbar pins, and Open / Run as administrator, which OPS adds itself) and
  // file editing that Start doesn't offer either, so a right-click here can't delete or move the shortcut itself.
  static readonly HashSet<string> Skip = new HashSet<string> { "open", "runas", "taskbarpin", "taskbarunpin", "pintostartscreen", "unpinfromstartscreen", "startpin", "startunpin", "pintostart", "unpinfromstart", "delete", "cut", "copy", "paste", "rename" };
  // Adds the commands to an OPS menu (tidy separators). ran = called just before a command runs, so the hub can get out of the way.
  public void AddTo(ToolStripItemCollection into, IntPtr owner, Action ran) { Add(into, Items, owner, ran, true); }
  void Add(ToolStripItemCollection into, List<Entry> list, IntPtr owner, Action ran, bool top) {
    bool sep = false, any = false;
    foreach (var e in list) {
      if (e.Sep) { sep = any; continue; }
      if (top && Skip.Contains(e.Verb)) continue;
      if (sep) { into.Add(new ToolStripSeparator()); sep = false; }
      var en = e; var it = new ToolStripMenuItem(e.Text) { ForeColor = Th.Text, Enabled = e.Enabled };
      if (e.Kids != null) { Add(it.DropDownItems, e.Kids, owner, ran, false); if (it.DropDownItems.Count == 0) continue; ((ToolStripDropDownMenu)it.DropDown).ShowImageMargin = false; it.DropDown.BackColor = Th.Panel; }
      else it.Click += (s, a) => { if (ran != null) ran(); App.Bar.BeginInvoke((Action)(() => Invoke(en, owner))); };
      into.Add(it); any = true;
    }
  }
  public void Dispose() { if (hmenu != IntPtr.Zero) { DestroyMenu(hmenu); hmenu = IntPtr.Zero; } cm = null; cm2 = null; }
}
}
