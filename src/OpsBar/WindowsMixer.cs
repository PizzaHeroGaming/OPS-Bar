// 07 // AUDIO for any PC: master + one fader per app that has audio (Windows Core Audio), live stereo meters,
// mute buttons, a MIC strip for the default microphone, and output/input device lists (click = make it the default).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace Ops {
  // What the hub needs from a mixer panel (Windows or Wave Link).
  public abstract class MixerBase {
    public bool MetersOn, Dirty = true, Dragging;
    public abstract void Attach(Layer l);
    public abstract void Refresh();
    public abstract void Draw(Graphics g, int W, int H);
    public virtual void Opened() { }
    public virtual void Closed() { }

    static string WaveLinkInfo { get { return Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", @"Packages\Elgato.WaveLink_g54w8ztgkx496\LocalState\ws-info.json"); } }
    public static bool UseWaveLink { get { return App.S.WaveLinkMixer && File.Exists(WaveLinkInfo); } }
    public static MixerBase Create() { return UseWaveLink ? (MixerBase)new WaveLinkMixer() : new WindowsMixer(); }
  }

  public class WindowsMixer : MixerBase {
    Layer L; List<AudioApp> apps = new List<AudioApp>(); List<AudioDevice> outs = new List<AudioDevice>(), ins = new List<AudioDevice>();
    List<KeyValuePair<Rectangle, Action<MouseEventArgs>>> hits = new List<KeyValuePair<Rectangle, Action<MouseEventArgs>>>();
    string dragKey; Rectangle dragTrack; Point mouse; DateTime lastFrame = DateTime.Now;
    Dictionary<string, double[]> shown = new Dictionary<string, double[]>();
    System.Windows.Forms.Timer poll;

    public override void Attach(Layer l) {
      L = l;
      l.MouseDown += (s, e) => { foreach (var h in hits) if (h.Key.Contains(e.Location)) { h.Value(e); break; } };
      l.MouseMove += (s, e) => { mouse = e.Location; if (Dragging) Drag(e.Y); };
      l.MouseUp += (s, e) => { if (Dragging) { Drag(e.Y); Dragging = false; } };
      l.MouseWheel += (s, e) => Wheel(e);
      poll = new System.Windows.Forms.Timer { Interval = 2000 }; poll.Tick += (s, e) => { if (L.Visible && !Dragging) Refresh(); }; poll.Start();
      Refresh();
    }

    // COM objects live on the UI thread, so refresh there (enumeration takes a few ms)
    public override void Refresh() { if (Dragging) return; apps = WindowsAudio.Apps(); outs = WindowsAudio.Outputs(); ins = WindowsAudio.Inputs(); Dirty = true; }

    double Ballistic(string key, int ch, double target, double dt) {   // jump up instantly, fall ~1.6 full-scale per second
      double[] v; if (!shown.TryGetValue(key, out v)) { v = new double[2]; shown[key] = v; }
      v[ch] = target >= v[ch] ? target : Math.Max(target, v[ch] - 1.6 * dt); return v[ch];
    }

    void SetLevel(string key, double v) {
      if (key == "master") WindowsAudio.MasterVolume = (float)v;
      else if (key == "mic") WindowsAudio.MicVolume = (float)v;
      else foreach (var a in apps) if (a.Key == key) a.SetVolume((float)v);
      Dirty = true;
    }
    void Drag(int y) { SetLevel(dragKey, Math.Max(0, Math.Min(1, 1 - (y - dragTrack.Top) / (double)dragTrack.Height))); }
    void Wheel(MouseEventArgs e) {   // scroll over a fader = +/- 2%
      foreach (var h in hits) if (h.Key.Contains(e.Location) && h.Key.Height > 60) {
        // fader hit boxes are the tall ones; find which by re-running its press without dragging
        var before = dragKey; h.Value(new MouseEventArgs(MouseButtons.None, 0, -1, -1, 0)); var key = dragKey; Dragging = false; dragKey = before;
        double cur = key == "master" ? WindowsAudio.MasterVolume : key == "mic" ? WindowsAudio.MicVolume : Find(key) != null ? Find(key).Volume : 0;
        SetLevel(key, Math.Max(0, Math.Min(1, cur + (e.Delta > 0 ? 0.02 : -0.02)))); return;
      }
    }
    AudioApp Find(string key) { foreach (var a in apps) if (a.Key == key) return a; return null; }

    public override void Draw(Graphics g, int W, int H) {
      hits.Clear(); var now = DateTime.Now; double dt = Math.Min(0.1, (now - lastFrame).TotalSeconds); lastFrame = now;
      var box = new Rectangle(1, 10, W - 3, H - 13);
      Term.Box(g, box, "07", "AUDIO // MIXER", WindowsAudio.NoDevice ? "NO DEVICE" : WindowsAudio.Error == null ? "LIVE" : "ERROR", true);
      if (WindowsAudio.NoDevice) {   // nothing to control: say so plainly instead of drawing empty faders
        Term.Text(g, "> NO AUDIO OUTPUT DEVICE", Term.Head, Th.Bad, 18, 40);
        Term.Text(g, "  plug in speakers or headphones (or enable a sound device in Windows settings)", Term.Small, Th.Muted, 18, 62);
        return;
      }
      int top = 34, sw = 92, x0 = 16;
      int outW = Math.Min(260, Math.Max(180, W / 4));                    // output list on the right
      int maxFaders = Math.Max(1, (W - x0 - outW - 30) / sw);
      var faders = new List<KeyValuePair<string, AudioApp>> { new KeyValuePair<string, AudioApp>("master", null) };
      bool hasMic = ins.Count > 0 && !WindowsAudio.NoMic;
      if (hasMic && maxFaders > 1) faders.Add(new KeyValuePair<string, AudioApp>("mic", null));
      int fixedN = faders.Count;
      foreach (var a in apps) { if (faders.Count >= maxFaders) break; faders.Add(new KeyValuePair<string, AudioApp>(a.Key, a)); }

      for (int i = 0; i < faders.Count; i++) {
        var key = faders[i].Key; var a = faders[i].Value; bool isM = a == null, isMic = key == "mic"; int sx = x0 + i * sw;
        string name = isMic ? "MIC" : isM ? "MASTER" : Term.Cut(a.Name.ToUpper(), a.Icon != null ? 7 : 10);   // icon takes ~3 characters of room
        double lv = isMic ? WindowsAudio.MicVolume : isM ? WindowsAudio.MasterVolume : a.Volume;
        bool mu = isMic ? WindowsAudio.MicMuted : isM ? WindowsAudio.MasterMuted : a.Muted;
        if (!isM && a.Icon != null) g.DrawImage(a.Icon, new Rectangle(sx + 4, top - 1, 16, 16));
        Term.Text(g, name, Term.Small, isM ? Th.Amber : (a.Active ? Th.Text : Th.Muted), sx + (isM || a.Icon == null ? 4 : 24), top + 1);
        var tr = new Rectangle(sx + 30, top + 26, 14, H - top - 96);
        using (var b = new SolidBrush(Color.FromArgb(150, 20, 20, 20))) g.FillRectangle(b, tr); using (var p = new Pen(Th.Line)) g.DrawRectangle(p, tr);
        int fh = (int)(tr.Height * lv); using (var b = new SolidBrush(mu ? Color.FromArgb(120, Th.Bad) : Color.FromArgb(200, Th.Amber))) g.FillRectangle(b, tr.Left + 3, tr.Bottom - fh, tr.Width - 5, fh);
        for (int q = 1; q < 10; q++) using (var p = new Pen(Th.Line)) g.DrawLine(p, tr.Left - 6, tr.Top + tr.Height * q / 10, tr.Left - 2, tr.Top + tr.Height * q / 10);
        using (var b = new SolidBrush(Th.Amber)) g.FillRectangle(b, tr.Left - 10, tr.Bottom - fh - 4, tr.Width + 20, 8);
        // live stereo meter with ballistics
        float pl, pr; if (isMic) WindowsAudio.MicPeaks(out pl, out pr); else if (isM) WindowsAudio.MasterPeaks(out pl, out pr); else a.Peaks(out pl, out pr);
        for (int ch = 0; ch < 2; ch++) {
          var mr = new Rectangle(tr.Right + 12 + ch * 7, tr.Top, 5, tr.Height); using (var b = new SolidBrush(Color.FromArgb(120, 22, 22, 22))) g.FillRectangle(b, mr);
          if (!MetersOn) continue;
          double v = Ballistic(key, ch, ch == 0 ? pl : pr, dt); int hv = (int)(mr.Height * v);
          if (hv > 0) using (var b = new LinearGradientBrush(mr, Th.Bad, Th.Amber, 90f)) {
            var cb = new ColorBlend(3); cb.Colors = new[] { Th.Bad, Color.FromArgb(230, Th.Amber), Color.FromArgb(150, Th.Amber) }; cb.Positions = new[] { 0f, 0.15f, 1f }; b.InterpolationColors = cb;
            g.FillRectangle(b, mr.Left, mr.Bottom - hv, mr.Width, hv);
          }
        }
        string k2 = key; var t2 = tr;
        hits.Add(new KeyValuePair<Rectangle, Action<MouseEventArgs>>(new Rectangle(tr.Left - 14, tr.Top - 6, tr.Width + 46, tr.Height + 12), e => { Dragging = true; dragKey = k2; dragTrack = t2; if (e.Y >= 0) Drag(e.Y); }));
        Term.Text(g, ((int)Math.Round(lv * 100)) + "%", Term.Small, Th.Text, sx + 22, tr.Bottom + 6);
        var mb = new Rectangle(sx + 8, tr.Bottom + 26, 58, 20);
        using (var b = new SolidBrush(mu ? Color.FromArgb(200, Th.Bad) : Color.FromArgb(160, 12, 12, 12))) g.FillRectangle(b, mb); using (var p = new Pen(mu ? Th.Bad : Th.Line)) g.DrawRectangle(p, mb);
        Term.Text(g, mu ? "MUTED" : "MUTE", Term.Tiny, mu ? Color.White : Th.Text, mb.Left + (mu ? 10 : 13), mb.Top + 4);
        bool nm = !mu; var aa = a; bool micStrip = isMic;
        hits.Add(new KeyValuePair<Rectangle, Action<MouseEventArgs>>(mb, e => {
          if (micStrip) { WindowsAudio.MicMuted = nm; Feed.Add(DateTime.Now, "SND", nm ? "mic muted" : "mic live"); }
          else if (aa == null) WindowsAudio.MasterMuted = nm; else aa.SetMute(nm);
          Dirty = true; }));
      }
      if (apps.Count > faders.Count - fixedN) Term.Text(g, "+" + (apps.Count - (faders.Count - fixedN)) + " more apps", Term.Tiny, Th.Muted, x0, H - 18);
      if (apps.Count == 0) Term.Text(g, "> apps appear here when they play sound", Term.Small, Th.Muted, x0 + fixedN * sw + 10, top + 40);

      // output + input devices (click = make default)
      int ox = W - outW - 14; using (var p = new Pen(Th.Line)) g.DrawLine(p, ox - 10, top, ox - 10, H - 18);
      int avail = (H - 30 - top - 24 - 30) / 22;                          // rows that fit under both headers
      int outRows = ins.Count == 0 ? avail : Math.Max(1, Math.Min(outs.Count, avail - Math.Min(ins.Count, Math.Max(1, avail / 2))));
      int oy = DeviceList(g, "OUTPUT  →  CLICK TO SWITCH", outs, ox, top, outW, outRows, "output");
      if (ins.Count > 0) DeviceList(g, "INPUT  →  CLICK TO SWITCH", ins, ox, oy + 8, outW, avail - outRows, "mic");
      if (WindowsAudio.Error != null && !WindowsAudio.NoDevice) Term.Text(g, Term.Cut("audio: " + WindowsAudio.Error, 70), Term.Tiny, Th.Bad, x0, H - 18);
    }

    int DeviceList(Graphics g, string title, List<AudioDevice> list, int ox, int y, int w, int maxRows, string what) {
      Term.Text(g, title, Term.Head, Th.AmberDim, ox, y);
      int oy = y + 24, shownN = 0;
      foreach (var d in list) {
        if (shownN >= maxRows) { Term.Text(g, "+" + (list.Count - shownN) + " more", Term.Tiny, Th.Muted, ox, oy); oy += 16; break; }
        var r = new Rectangle(ox - 4, oy - 2, w, 20); bool hov = r.Contains(mouse);
        if (hov || d.IsDefault) using (var b = new SolidBrush(Color.FromArgb(d.IsDefault ? 46 : 26, 255, 255, 255))) g.FillRectangle(b, r);
        Term.Text(g, (d.IsDefault ? "■ " : "› ") + Term.Cut(d.Name, (w - 20) / 7), Term.Small, d.IsDefault ? Th.Amber : Th.Text, ox, oy);
        if (!d.IsDefault) { string id = d.Id, nm2 = d.Name; hits.Add(new KeyValuePair<Rectangle, Action<MouseEventArgs>>(r, e => {
          if (WindowsAudio.SetDefaultDevice(id)) Feed.Add(DateTime.Now, "SND", what + " -> " + nm2.ToLower()); Refresh(); })); }
        oy += 22; shownN++;
      }
      return oy;
    }
  }
}
