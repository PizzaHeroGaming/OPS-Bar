// Per-user install / uninstall (no admin): files in %LOCALAPPDATA%\Programs\OPSBar, Start-menu shortcut,
// start at sign-in (HKCU Run), an Apps & Features entry, and the taskbar mode.
// Every taskbar value OPS Bar may change is saved to taskbar-backup.json BEFORE the first change; uninstall puts it back.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Ops {
  public static class Installer {
    public const string AppName = "OPS Bar";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", UninstKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OPSBar";
    const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", Search = @"Software\Microsoft\Windows\CurrentVersion\Search";

    public static string InstallDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\OPSBar"); } }
    public static string InstalledExe { get { return Path.Combine(InstallDir, "OPSBar.exe"); } }
    public static string DataDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OPSBar"); } }
    static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "OPS Bar.lnk"); } }
    static string BackupPath { get { return Path.Combine(DataDir, "taskbar-backup.json"); } }
    static string ExeDir { get { return Path.GetDirectoryName(Application.ExecutablePath); } }

    public static bool RunningInstalled { get { return string.Equals(Path.GetFullPath(ExeDir).TrimEnd('\\'), Path.GetFullPath(InstallDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); } }
    public static bool IsInstalled { get { using (var k = Registry.CurrentUser.OpenSubKey(UninstKey)) return k != null && File.Exists(InstalledExe); } }
    // a "portable" file next to the exe = never offer setup (dev builds, test VM, USB-stick use)
    public static bool Portable { get { return File.Exists(Path.Combine(ExeDir, "portable")) || File.Exists(Path.Combine(ExeDir, "portable.txt")); } }

    // ---- taskbar values OPS Bar may touch: (hive path, value name, value used in Full mode)
    static readonly string[][] Touched = {
      new[] { Search, "SearchboxTaskbarMode", "0" },   // search box/icon
      new[] { Adv, "ShowTaskViewButton", "0" },        // Task View
      new[] { Adv, "TaskbarDa", "0" },                 // Widgets (some Windows builds lock this; skipped if so)
      new[] { Adv, "TaskbarMn", "0" },                 // Chat / Teams
      new[] { Adv, "ShowCopilotButton", "0" },         // Copilot
    };

    public static void SnapshotTaskbar() {
      if (File.Exists(BackupPath)) return;   // keep the ORIGINAL state; a second snapshot would capture our own changes
      var d = new Dictionary<string, object>();
      foreach (var t in Touched) using (var k = Registry.CurrentUser.OpenSubKey(t[0])) { var v = k == null ? null : k.GetValue(t[1]); d[t[0] + "|" + t[1]] = v == null ? null : (object)Convert.ToInt32(v); }
      Directory.CreateDirectory(DataDir);
      File.WriteAllText(BackupPath, Settings.Pretty(new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "saved", DateTime.Now.ToString("s") }, { "values", d } })));
      App_Diag("taskbar snapshot saved");
    }

    public static void ApplyTaskbarMode(string mode) {
      SnapshotTaskbar();
      if (mode == "full") { foreach (var t in Touched) SetDword(t[0], t[1], int.Parse(t[2])); }   // cleaner tray peek; the taskbar itself is hidden by TaskbarCtl while OPS runs
      else RestoreTaskbar(false);   // overlay = Windows' own taskbar exactly as it was
      Broadcast();
    }

    public static void RestoreTaskbar(bool deleteBackup) {
      if (!File.Exists(BackupPath)) return;
      try {
        var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(BackupPath));
        var vals = root["values"] as Dictionary<string, object>;
        foreach (var kv in vals) {
          int bar = kv.Key.LastIndexOf('|'); string path = kv.Key.Substring(0, bar), name = kv.Key.Substring(bar + 1);
          if (kv.Value == null) { try { using (var k = Registry.CurrentUser.OpenSubKey(path, true)) if (k != null) k.DeleteValue(name, false); } catch (Exception e) { App_Diag("restore " + name + ": " + e.Message); } }
          else SetDword(path, name, Convert.ToInt32(kv.Value));
        }
        if (deleteBackup) File.Delete(BackupPath);
        Broadcast(); App_Diag("taskbar restored from snapshot");
      } catch (Exception e) { App_Diag("taskbar restore failed: " + e.Message); }
    }

    static void SetDword(string path, string name, int v) {
      try { using (var k = Registry.CurrentUser.CreateSubKey(path)) k.SetValue(name, v, RegistryValueKind.DWord); }
      catch (Exception e) { App_Diag("taskbar " + name + " not changed: " + e.Message); }   // e.g. TaskbarDa is ACL-locked on newer builds
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
    static void Broadcast() { IntPtr r; SendMessageTimeout(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, "TraySettings", 2, 3000, out r); }   // WM_SETTINGCHANGE: Explorer re-reads taskbar settings

    // ---- install
    public static void Install(string mode, bool startAtLogin) {
      StopRunningCopy();
      Directory.CreateDirectory(InstallDir);
      CopyDir(ExeDir, InstallDir);
      using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) { if (startAtLogin) k.SetValue(AppName, "\"" + InstalledExe + "\""); else k.DeleteValue(AppName, false); }
      MakeShortcut(Shortcut, InstalledExe);
      using (var k = Registry.CurrentUser.CreateSubKey(UninstKey)) {
        k.SetValue("DisplayName", AppName); k.SetValue("DisplayVersion", Application.ProductVersion); k.SetValue("Publisher", Application.CompanyName);
        k.SetValue("DisplayIcon", InstalledExe); k.SetValue("InstallLocation", InstallDir);
        k.SetValue("UninstallString", "\"" + InstalledExe + "\" --uninstall"); k.SetValue("QuietUninstallString", "\"" + InstalledExe + "\" --uninstall --quiet");
        k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        k.SetValue("EstimatedSize", (int)(DirSize(InstallDir) / 1024), RegistryValueKind.DWord);
        k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
      }
      Directory.CreateDirectory(DataDir);
      var s = Settings.Load(DataDir); s.TaskbarMode = mode; s.Save();
      ApplyTaskbarMode(mode);
      App_Diag("installed to " + InstallDir + " (mode " + mode + ", start at login " + startAtLogin + ")");
    }

    public static bool StartsAtLogin { get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(AppName) != null; } }

    // ---- uninstall (run from Apps & Features as "OPSBar.exe --uninstall")
    public static void Uninstall(bool keepData) {
      StopRunningCopy();
      TaskbarCtl.RestoreWindows();   // Full mode: show Windows' taskbar again + its original auto-hide setting
      RestoreTaskbar(true);
      try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null) k.DeleteValue(AppName, false); } catch { }
      try { File.Delete(Shortcut); } catch { }
      try { Registry.CurrentUser.DeleteSubKeyTree(UninstKey, false); } catch { }
      if (!keepData) TryDeleteLater(DataDir);
      TryDeleteLater(InstallDir);   // we may be running from it, so a hidden cmd removes it once we've exited
    }

    static void TryDeleteLater(string dir) {
      if (!Directory.Exists(dir)) return;
      Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"" + dir + "\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
    }

    // ask a running OPS Bar to quit (same mechanism as updates) and wait for it
    public static void StopRunningCopy() {
      var me = Process.GetCurrentProcess().Id; bool any = false;
      foreach (var p in Process.GetProcessesByName("OPSBar")) if (p.Id != me) any = true;
      if (!any) return;
      try { Directory.CreateDirectory(DataDir); File.WriteAllText(Path.Combine(DataDir, "quit.flag"), "setup"); } catch { }
      var t0 = DateTime.Now;
      while ((DateTime.Now - t0).TotalSeconds < 15) { bool still = false; foreach (var p in Process.GetProcessesByName("OPSBar")) if (p.Id != me) still = true; if (!still) break; Thread.Sleep(250); }
      foreach (var p in Process.GetProcessesByName("OPSBar")) if (p.Id != me) try { p.Kill(); p.WaitForExit(5000); } catch (Exception e) { App_Diag("could not stop OPS Bar (pid " + p.Id + "): " + e.Message); }   // e.g. it runs as administrator
      try { File.Delete(Path.Combine(DataDir, "quit.flag")); } catch { }   // never leave it for the next copy to obey
    }

    static void CopyDir(string from, string to) {
      if (string.Equals(Path.GetFullPath(from).TrimEnd('\\'), Path.GetFullPath(to).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
      foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) {
        var name = Path.GetFileName(f); if (name == "portable" || name == "portable.txt" || f.EndsWith(".pdb")) continue;
        var dest = Path.Combine(to, f.Substring(from.TrimEnd('\\').Length + 1)); Directory.CreateDirectory(Path.GetDirectoryName(dest));
        SafeCopy(f, dest);
      }
    }
    // Overwrite one file even if it's busy: a still-running OPS Bar (or a web view helper) keeps its exe/dlls open, and Windows
    // answers "Access to the path is denied". A file that's in use can still be RENAMED, so it's moved aside (OPSBar.exe.old-<n>,
    // deleted on the next start) and the new one is copied in. Read-only flags are cleared. Retries for ~10 s before giving up.
    public static void SafeCopy(string src, string dst) {
      Exception last = null;
      for (int attempt = 0; attempt < 20; attempt++) {
        try {
          if (File.Exists(dst)) { var a = File.GetAttributes(dst); if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(dst, a & ~FileAttributes.ReadOnly); }
          File.Copy(src, dst, true); return;
        } catch (Exception e) {
          if (!(e is UnauthorizedAccessException || e is IOException)) throw;
          last = e;
          try { if (File.Exists(dst)) { File.Move(dst, dst + ".old-" + DateTime.Now.Ticks); File.Copy(src, dst, true); App_Diag("replaced busy file " + dst); return; } } catch (Exception e2) { last = e2; }
          Thread.Sleep(500);
        }
      }
      App_Diag("could not replace " + dst + ": " + last.Message);
      throw new IOException("Couldn't replace " + dst + " (" + last.Message + "). OPS Bar is probably still running: right-click the OPS button → Exit OPS Bar (or end OPSBar.exe in Task Manager → Details), then try again. If it keeps happening, restart the PC and run the update before anything else.", last);
    }
    // leftovers of SafeCopy (only deletable once nothing uses them, i.e. on the next start)
    public static void CleanOld(string dir) {
      try { foreach (var f in Directory.GetFiles(dir, "*.old-*", SearchOption.AllDirectories)) try { File.Delete(f); } catch { } } catch { }
    }
    static long DirSize(string d) { long n = 0; foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories)) n += new FileInfo(f).Length; return n; }

    static void MakeShortcut(string lnk, string target) {
      try {
        var t = Type.GetTypeFromProgID("WScript.Shell"); var sh = Activator.CreateInstance(t);
        var sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
        var st = sc.GetType();
        st.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { target });
        st.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(target) });
        st.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "Sci-fi taskbar, launcher and command hub" });
        st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
      } catch (Exception e) { App_Diag("shortcut: " + e.Message); }
    }

    static void App_Diag(string m) { try { Directory.CreateDirectory(DataDir); File.AppendAllText(Path.Combine(DataDir, "setup.log"), DateTime.Now.ToString("s") + " " + m + "\r\n"); } catch { } }
  }

  // ------------------------------------------------------------------ setup window (shown when OPSBar.exe runs from anywhere but its install folder)
  public class SetupForm : Form {
    public bool RunPortable;   // "just run it" chosen
    RadioButton overlay, full; CheckBox startup; Label status;

    public SetupForm() {
      Text = "OPS Bar — Setup"; StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
      BackColor = Th.Bg; ForeColor = Th.Text; Font = Th.F(9.5f); ClientSize = new Size(560, 440); AutoScaleMode = AutoScaleMode.Dpi;
      try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
      bool upd = Installer.IsInstalled;
      var y = 18;
      Add(new Label { Text = "OPS BAR // SETUP", Font = Th.F(14f, true), ForeColor = Th.Amber, AutoSize = true, Left = 20, Top = y }); y += 34;
      Add(new Label { Text = (upd ? "Update the installed copy for " : "Install for ") + Environment.UserName + " only — no admin rights needed.\nFiles go to " + Installer.InstallDir + ".", ForeColor = Th.Muted, AutoSize = true, MaximumSize = new Size(520, 0), Left = 20, Top = y }); y += 48;
      Add(new Label { Text = "TASKBAR", Font = Th.F(10f, true), ForeColor = Th.AmberDim, AutoSize = true, Left = 20, Top = y }); y += 24;
      var mode = (Settings.Load(Installer.DataDir).TaskbarMode ?? "overlay").ToLowerInvariant();
      overlay = Radio("Overlay  (safest)", y, mode != "full"); y += 22;
      y += Hint2("OPS sits on top of the Windows taskbar. Nothing in Windows is changed.", y) + 10;
      full = Radio("Full", y, mode == "full"); y += 22;
      y += Hint2("OPS replaces the Windows taskbar: Windows' taskbar is hidden and OPS runs the full width with its own clock. The ▲ TRAY button brings Windows' tray icons back for a moment.", y) + 14;
      Add(new Label { Text = "Your current taskbar settings are saved first; uninstalling puts them back exactly.", ForeColor = Th.AmberDim, AutoSize = true, MaximumSize = new Size(510, 0), Left = 26, Top = y }); y += 38;
      startup = new CheckBox { Text = "Start OPS Bar when I sign in", Checked = !upd || Installer.StartsAtLogin, AutoSize = true, Left = 20, Top = y, ForeColor = Th.Text }; Add(startup); y += 34;
      status = new Label { Text = "", ForeColor = Th.AmberDim, AutoSize = true, MaximumSize = new Size(520, 0), Left = 20, Top = y }; Add(status);

      var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 54, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 11, 12, 10), BackColor = Th.Panel };
      var go = Btn(upd ? "Update" : "Install", DoInstall); go.ForeColor = Th.Amber; AcceptButton = go;
      bar.Controls.Add(go);
      bar.Controls.Add(Btn("Just run it", () => { RunPortable = true; Close(); }));
      bar.Controls.Add(Btn("Cancel", Close));
      Controls.Add(bar);
    }
    void Add(Control c) { Controls.Add(c); }
    int Hint2(string t, int y) { var l = new Label { Text = t, ForeColor = Th.Muted, AutoSize = true, MaximumSize = new Size(490, 0), Left = 46, Top = y }; Add(l); return l.PreferredHeight; }
    RadioButton Radio(string t, int y, bool on) { var r = new RadioButton { Text = t, Checked = on, AutoSize = true, Left = 26, Top = y, ForeColor = Th.Text }; Add(r); return r; }
    static Button Btn(string t, Action a) {
      var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Th.Panel, ForeColor = Th.Text, Margin = new Padding(6, 2, 0, 2), Padding = new Padding(8, 2, 8, 2) };
      b.FlatAppearance.BorderColor = Th.Line; b.Click += (o, e) => a(); return b;
    }
    void DoInstall() {
      status.Text = "> installing…"; Refresh(); UseWaitCursor = true;
      try {
        Installer.Install(full.Checked ? "full" : "overlay", startup.Checked);
        Process.Start(Installer.InstalledExe);
        status.Text = "> done"; Close();
      } catch (Exception e) { UseWaitCursor = false; status.ForeColor = Th.Bad; status.Text = "Install failed: " + e.Message; }
    }
  }
}
