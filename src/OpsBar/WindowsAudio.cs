// Windows Core Audio: master volume/mute/meter of the default output, per-app sessions (volume/mute/meter),
// output device list and default-device switching. Works on any Windows 10/11 PC, no extra software.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Ops {
  // ---------------------------------------------------------------- COM interfaces (vtable order matters)
  [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }
  [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMMDeviceEnumerator {
    void EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
    void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
  }
  [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMMDeviceCollection { void GetCount(out int count); void Item(int index, out IMMDevice device); }
  [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMMDevice {
    void Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    void OpenPropertyStore(int access, out IPropertyStore store);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetState(out int state);
  }
  [StructLayout(LayoutKind.Sequential)] struct PROPERTYKEY { public Guid fmtid; public int pid; }
  [StructLayout(LayoutKind.Sequential)] struct PROPVARIANT { public ushort vt; ushort r1, r2, r3; public IntPtr p; public IntPtr p2; }
  [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IPropertyStore { void GetCount(out int c); void GetAt(int i, out PROPERTYKEY k); void GetValue(ref PROPERTYKEY k, out PROPVARIANT v); }
  [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioEndpointVolume {
    void RegisterControlChangeNotify(IntPtr n); void UnregisterControlChangeNotify(IntPtr n); void GetChannelCount(out int c);
    void SetMasterVolumeLevel(float db, ref Guid ctx); void SetMasterVolumeLevelScalar(float level, ref Guid ctx);
    void GetMasterVolumeLevel(out float db); void GetMasterVolumeLevelScalar(out float level);
    void SetChannelVolumeLevel(int ch, float db, ref Guid ctx); void SetChannelVolumeLevelScalar(int ch, float level, ref Guid ctx);
    void GetChannelVolumeLevel(int ch, out float db); void GetChannelVolumeLevelScalar(int ch, out float level);
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx); void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
  }
  [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioMeterInformation {
    void GetPeakValue(out float peak); void GetMeteringChannelCount(out int count);
    void GetChannelsPeakValues(int count, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] [Out] float[] peaks);
  }
  [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionManager2 {
    void GetAudioSessionControl(IntPtr guid, int flags, out IntPtr ctl); void GetSimpleAudioVolume(IntPtr guid, int flags, out IntPtr vol);
    void GetSessionEnumerator(out IAudioSessionEnumerator e);
  }
  [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionEnumerator { void GetCount(out int c); void GetSession(int i, out IAudioSessionControl2 s); }
  [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionControl2 {
    void GetState(out int state); void GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name); void SetDisplayName(string n, ref Guid ctx);
    void GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path); void SetIconPath(string p, ref Guid ctx);
    void GetGroupingParam(out Guid g); void SetGroupingParam(ref Guid g, ref Guid ctx);
    void RegisterAudioSessionNotification(IntPtr n); void UnregisterAudioSessionNotification(IntPtr n);
    void GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id); void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetProcessId(out int pid); [PreserveSig] int IsSystemSoundsSession();
  }
  [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface ISimpleAudioVolume {
    void SetMasterVolume(float level, ref Guid ctx); void GetMasterVolume(out float level);
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx); void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
  }
  [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IPolicyConfig {   // undocumented but stable since Windows 7; what the Windows sound settings use
    int GetMixFormat(); int GetDeviceFormat(); int ResetDeviceFormat(); int SetDeviceFormat(); int GetProcessingPeriod(); int SetProcessingPeriod();
    int GetShareMode(); int SetShareMode(); int GetPropertyValue(); int SetPropertyValue();
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
  }
  [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClientCo { }

  // ---------------------------------------------------------------- simple model for the mixer UI
  public class AudioDevice { public string Id, Name; public bool IsDefault; }

  public class AudioApp {   // all sessions of one process (or system sounds) as one fader
    public string Key, Name; public int Pid; public bool IsSystem, Active; public Bitmap Icon;
    internal List<ISimpleAudioVolume> Vols = new List<ISimpleAudioVolume>();
    internal List<IAudioMeterInformation> Meters = new List<IAudioMeterInformation>();
    public float Volume { get { try { float v; Vols[0].GetMasterVolume(out v); return v; } catch { return 0; } } }
    public bool Muted { get { try { bool m; Vols[0].GetMute(out m); return m; } catch { return false; } } }
    public void SetVolume(float v) { var g = Guid.Empty; foreach (var x in Vols) try { x.SetMasterVolume(Math.Max(0, Math.Min(1, v)), ref g); } catch { } }
    public void SetMute(bool m) { var g = Guid.Empty; foreach (var x in Vols) try { x.SetMute(m, ref g); } catch { } }
    public void Peaks(out float l, out float r) { l = r = 0; foreach (var m in Meters) { float a, b; WindowsAudio.ReadPeaks(m, out a, out b); l = Math.Max(l, a); r = Math.Max(r, b); } }
  }

  public static class WindowsAudio {
    const int eRender = 0, eCapture = 1, eMultimedia = 1, DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23;
    static readonly Guid IID_EndpointVolume = typeof(IAudioEndpointVolume).GUID, IID_Meter = typeof(IAudioMeterInformation).GUID, IID_SessionMgr2 = typeof(IAudioSessionManager2).GUID;
    static IMMDeviceEnumerator en;
    static IAudioEndpointVolume masterVol; static IAudioMeterInformation masterMeter; static string masterId;
    static IAudioEndpointVolume micVol; static IAudioMeterInformation micMeter; static string micId;
    public static bool NoMic;      // no active input device (no microphone)
    static readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>();
    public static string Error;
    public static bool NoDevice;   // no active output device at all (nothing plugged in / no sound card)
    static string Msg(Exception e) {
      if ((uint)e.HResult == 0x80070490) { NoDevice = true; return "no audio output device"; }   // E_NOTFOUND from GetDefaultAudioEndpoint
      return e.Message;
    }

    static IMMDeviceEnumerator En { get { if (en == null) en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo(); return en; } }

    static T Activate<T>(IMMDevice d, Guid iid) { object o; d.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o); return (T)o; }

    // re-binds to the current default output if it changed (headset plugged in, user switched device, ...)
    static void EnsureMaster() {
      IMMDevice d; En.GetDefaultAudioEndpoint(eRender, eMultimedia, out d); string id; d.GetId(out id); NoDevice = false;
      if (id == masterId && masterVol != null) return;
      masterVol = Activate<IAudioEndpointVolume>(d, IID_EndpointVolume); masterMeter = Activate<IAudioMeterInformation>(d, IID_Meter); masterId = id;
    }

    public static float MasterVolume {
      get { try { EnsureMaster(); float v; masterVol.GetMasterVolumeLevelScalar(out v); Error = null; return v; } catch (Exception e) { Error = Msg(e); return 0; } }
      set { try { EnsureMaster(); var g = Guid.Empty; masterVol.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(1, value)), ref g); } catch (Exception e) { Error = Msg(e); } }
    }
    public static bool MasterMuted {
      get { try { EnsureMaster(); bool m; masterVol.GetMute(out m); return m; } catch { return false; } }
      set { try { EnsureMaster(); var g = Guid.Empty; masterVol.SetMute(value, ref g); } catch (Exception e) { Error = Msg(e); } }
    }
    public static void MasterPeaks(out float l, out float r) { l = r = 0; try { EnsureMaster(); ReadPeaks(masterMeter, out l, out r); } catch { } }

    internal static void ReadPeaks(IAudioMeterInformation m, out float l, out float r) {
      l = r = 0; if (m == null) return;
      try {
        int n; m.GetMeteringChannelCount(out n);
        if (n >= 2) { var p = new float[n]; m.GetChannelsPeakValues(n, p); l = p[0]; r = p[1]; }
        else { float v; m.GetPeakValue(out v); l = r = v; }
      } catch { }
    }

    static string FriendlyName(IMMDevice d) {
      try {
        IPropertyStore ps; d.OpenPropertyStore(0, out ps);
        var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };   // PKEY_Device_FriendlyName
        PROPVARIANT v; ps.GetValue(ref key, out v);
        return v.vt == 31 ? Marshal.PtrToStringUni(v.p) : null;   // VT_LPWSTR
      } catch { return null; }
    }

    public static List<AudioDevice> Outputs() { return Devices(eRender); }
    public static List<AudioDevice> Inputs() { return Devices(eCapture); }

    static List<AudioDevice> Devices(int flow) {
      var list = new List<AudioDevice>();
      try {
        string def = null;
        try { IMMDevice dd; En.GetDefaultAudioEndpoint(flow, eMultimedia, out dd); dd.GetId(out def); } catch { }   // no default = none of this kind
        IMMDeviceCollection col; En.EnumAudioEndpoints(flow, DEVICE_STATE_ACTIVE, out col); int n; col.GetCount(out n);
        for (int i = 0; i < n; i++) { IMMDevice d; col.Item(i, out d); string id; d.GetId(out id); list.Add(new AudioDevice { Id = id, Name = FriendlyName(d) ?? id, IsDefault = id == def }); }
        list.Sort((x, y) => x.IsDefault == y.IsDefault ? 0 : x.IsDefault ? -1 : 1);   // current default first, so it's never hidden under '+N more'
        if (flow == eCapture) NoMic = list.Count == 0;
      } catch (Exception e) { Error = Msg(e); }
      return list;
    }

    // all three roles, like choosing it in Windows sound settings (works for outputs and inputs alike)
    public static bool SetDefaultDevice(string id) {
      try { var pc = (IPolicyConfig)new PolicyConfigClientCo(); int ok = 0; for (int role = 0; role < 3; role++) if (pc.SetDefaultEndpoint(id, role) == 0) ok++; masterId = null; micId = null; return ok > 0; }
      catch (Exception e) { Error = Msg(e); return false; }
    }
    public static bool SetDefaultOutput(string id) { return SetDefaultDevice(id); }

    // ---- default microphone: level, mute, and the meter (only moves while some app is recording)
    static bool EnsureMic() {
      IMMDevice d;
      try { En.GetDefaultAudioEndpoint(eCapture, eMultimedia, out d); } catch { NoMic = true; micVol = null; micMeter = null; micId = null; return false; }
      string id; d.GetId(out id); NoMic = false;
      if (id == micId && micVol != null) return true;
      micVol = Activate<IAudioEndpointVolume>(d, IID_EndpointVolume); micMeter = Activate<IAudioMeterInformation>(d, IID_Meter); micId = id; return true;
    }
    public static float MicVolume {
      get { try { if (!EnsureMic()) return 0; float v; micVol.GetMasterVolumeLevelScalar(out v); return v; } catch { return 0; } }
      set { try { if (!EnsureMic()) return; var g = Guid.Empty; micVol.SetMasterVolumeLevelScalar(Math.Max(0, Math.Min(1, value)), ref g); } catch (Exception e) { Error = Msg(e); } }
    }
    public static bool MicMuted {
      get { try { if (!EnsureMic()) return false; bool m; micVol.GetMute(out m); return m; } catch { return false; } }
      set { try { if (!EnsureMic()) return; var g = Guid.Empty; micVol.SetMute(value, ref g); } catch (Exception e) { Error = Msg(e); } }
    }
    public static void MicPeaks(out float l, out float r) { l = r = 0; try { if (EnsureMic()) ReadPeaks(micMeter, out l, out r); } catch { } }

    public static List<AudioApp> Apps() {
      var byKey = new Dictionary<string, AudioApp>(); var order = new List<AudioApp>();
      try {
        IMMDevice d; En.GetDefaultAudioEndpoint(eRender, eMultimedia, out d);
        var mgr = Activate<IAudioSessionManager2>(d, IID_SessionMgr2);
        IAudioSessionEnumerator se; mgr.GetSessionEnumerator(out se); int n; se.GetCount(out n);
        int self = Process.GetCurrentProcess().Id;
        for (int i = 0; i < n; i++) {
          IAudioSessionControl2 s; se.GetSession(i, out s);
          int state; s.GetState(out state); if (state == 2) continue;   // expired
          int pid; s.GetProcessId(out pid); if (pid == self) continue;
          bool sys = s.IsSystemSoundsSession() == 0;
          string key = sys ? "system" : "pid:" + pid; AudioApp a;
          if (!byKey.TryGetValue(key, out a)) {
            a = new AudioApp { Key = key, Pid = pid, IsSystem = sys, Name = sys ? "System sounds" : AppName(pid, s) };
            if (!sys) a.Icon = AppIcon(pid); byKey[key] = a; order.Add(a);
          }
          if (state == 1) a.Active = true;
          a.Vols.Add((ISimpleAudioVolume)s); a.Meters.Add((IAudioMeterInformation)s);
        }
      } catch (Exception e) { Error = Msg(e); }
      order.Sort((x, y) => x.IsSystem != y.IsSystem ? (x.IsSystem ? 1 : -1) : x.Active != y.Active ? (x.Active ? -1 : 1) : string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase));
      return order;
    }

    static string AppName(int pid, IAudioSessionControl2 s) {
      try { string dn; s.GetDisplayName(out dn); if (!string.IsNullOrWhiteSpace(dn) && !dn.StartsWith("@")) return dn; } catch { }
      try {
        var p = Process.GetProcessById(pid);
        try { var d = p.MainModule.FileVersionInfo.FileDescription; if (!string.IsNullOrWhiteSpace(d)) return d.Trim(); } catch { }
        return p.ProcessName;
      } catch { return "pid " + pid; }
    }

    static Bitmap AppIcon(int pid) {
      try {
        var exe = Process.GetProcessById(pid).MainModule.FileName; Bitmap b;
        if (icons.TryGetValue(exe, out b)) return b;
        var ic = Icon.ExtractAssociatedIcon(exe); b = ic != null ? ic.ToBitmap() : null; icons[exe] = b; return b;
      } catch { return null; }
    }
  }
}
