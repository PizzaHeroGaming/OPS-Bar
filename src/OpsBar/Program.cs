using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Ops {
  static class Program {
    public static bool RestartRequested;

    [STAThread]
    static void Main(string[] args) {
      // must come before ANY window is created (setup / first-run windows open before App.Run)
      Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
      var argl = new System.Collections.Generic.List<string>(args);
      int ai = argl.IndexOf("--apply-update");   // the new version finishing an in-app update (see Updater.Apply)
      if (ai >= 0 && argl.Count > ai + 3) { int pid; int.TryParse(argl[ai + 3], out pid); Application.EnableVisualStyles(); Updater.Apply(argl[ai + 1], argl[ai + 2], pid); return; }
      if (argl.Contains("--uninstall")) { Uninstall(argl.Contains("--quiet")); return; }
      // Run from a download / zip: offer to install (or just run). The installed copy, a restart and portable builds skip this.
      if (!argl.Contains("--restarted") && !argl.Contains("--portable") && !Installer.RunningInstalled && !Installer.Portable) {
        Application.EnableVisualStyles();
        using (var f = new SetupForm()) { Application.Run(f); if (!f.RunPortable) return; }
      }
      // One copy per user. A restart (settings saved) waits briefly for the old copy to let go.
      bool owned = false;
      using (var mutex = new Mutex(false, @"Local\OPSBar")) {
        try { owned = mutex.WaitOne(args.Length > 0 && args[0] == "--restarted" ? 15000 : 0); }
        catch (AbandonedMutexException) { owned = true; }
        if (!owned) return;   // already running

        // Per-user data folder. Kept separate from the original PowerShell build (%LOCALAPPDATA%\OpsConsole).
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OPSBar");
        Directory.CreateDirectory(dir);
        Installer.CleanOld(Application.StartupPath);   // files an update had to move aside while they were in use
        try { App.Run(dir, null); }
        catch (Exception ex) { App.Diag("FATAL: " + ex); Crash.Write(ex, true); }
        finally { mutex.ReleaseMutex(); }
      }
      if (RestartRequested) Process.Start(Application.ExecutablePath, "--restarted");
    }

    static void Uninstall(bool quiet) {
      Application.EnableVisualStyles();
      bool keep = true;
      if (!quiet) {
        if (MessageBox.Show("Uninstall OPS Bar?\n\nYour taskbar settings will be put back the way they were before OPS Bar.", "OPS Bar", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        keep = MessageBox.Show("Keep your OPS Bar settings, pins and notes (in case you reinstall)?", "OPS Bar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
      }
      Installer.Uninstall(keep);
      if (!quiet) MessageBox.Show("OPS Bar has been removed." + (keep ? "\nYour settings are kept in " + Installer.DataDir + "." : ""), "OPS Bar");
    }
  }
}
