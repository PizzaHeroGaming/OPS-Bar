// This PC's own stats, in the same shape as the OPS feed's "host" block, so every panel works with no server.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace Ops {
  public static class LocalStats {
    [StructLayout(LayoutKind.Sequential)] struct FILETIME { public uint Low, High; public ulong V { get { return ((ulong)High << 32) | Low; } } }
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
    [StructLayout(LayoutKind.Sequential)] class MEMSTAT { public uint Length = 64, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirt, AvailVirt, AvailExt; }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx([In, Out] MEMSTAT m);
    [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

    static ulong lastIdle, lastTotal;

    // CPU % since the previous call (first call returns -1 = no sample yet).
    static int Cpu() {
      FILETIME i, k, u; if (!GetSystemTimes(out i, out k, out u)) return -1;
      ulong idle = i.V, total = k.V + u.V;   // kernel time includes idle time
      int r = -1;
      if (lastTotal != 0 && total > lastTotal) r = (int)Math.Round(100.0 * (1 - (double)(idle - lastIdle) / (total - lastTotal)));
      lastIdle = idle; lastTotal = total;
      return Math.Max(-1, Math.Min(100, r));
    }

    public static Dictionary<string, object> Snapshot() {
      var host = new Dictionary<string, object>();
      host["cpu"] = Cpu();
      var m = new MEMSTAT(); if (GlobalMemoryStatusEx(m)) host["mem"] = (int)m.Load;
      try {
        var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
        host["disk"] = (int)Math.Round(100.0 * (d.TotalSize - d.TotalFreeSpace) / d.TotalSize);
      } catch { }
      host["uptime_h"] = (int)(GetTickCount64() / 3600000UL);
      host["name"] = Environment.MachineName;
      return new Dictionary<string, object> { { "host", host }, { "local", true } };
    }
  }
}
