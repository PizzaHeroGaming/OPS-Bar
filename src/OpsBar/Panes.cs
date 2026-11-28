// Hub panels as standalone painters (2026-11-27): the hub decks and the pop-out widgets draw the same thing.
// Each takes the top-left (L, y) and width W in logical pixels and returns the bottom edge it drew to.
using System;
using System.Collections.Generic;
using System.Drawing;

namespace Ops {
  public static class Panes {
    // ---- 01 SYS_STATUS
    public static int Sys(Graphics g, int L, int y, int W) {
      var o = App.St.Ops;
      var h = State.D(o, "host"); var box = new Rectangle(L, y, W, 128);
      Term.Box(g, box, "01", "SYS_STATUS", o == null ? "NO LINK" : App.S.HasFeed ? App.S.FeedLabel.ToUpperInvariant() : Environment.MachineName.ToUpperInvariant());
      int ty = y + 16;
      foreach (var row in new[] { new object[] { "CPU ", State.I(h, "cpu") }, new object[] { "MEM ", State.I(h, "mem") }, new object[] { "DISK", State.I(h, "disk") } }) {
        int v = (int)row[1]; Term.Text(g, (string)row[0], Term.Body, Th.Muted, L + 14, ty);
        Term.Text(g, Term.Bar(v, Math.Max(8, Math.Min(26, (W - 130) / 11))), Term.Body, v > 85 ? Th.Bad : Th.Text, L + 64, ty); Term.RText(g, v < 0 ? "--" : v + "%", Term.Body, Th.Amber, L + W - 12, ty); ty += 20;
      }
      var k = State.D(o, "kuma"); int up = State.I(k, "up"), tot = State.I(k, "total"); var mcd = State.D(o, "mc");
      bool relay = State.V(mcd, "relay") is bool && (bool)State.V(mcd, "relay"); var age = State.V(State.D(o, "backup"), "age_h");
      Term.Text(g, "LOAD " + (State.S(h, "load") ?? "--") + "   UP " + State.I(h, "uptime_h") + "h", Term.Small, Th.Muted, L + 14, ty + 4);
      if (App.Has("kuma") || App.Has("mc") || App.Has("backup"))
        Term.Text(g, "SVC " + up + "/" + tot + "   RELAY " + (relay ? "OK" : "DOWN") + "   BKP " + (age == null ? "--" : Convert.ToDouble(age).ToString("0") + "h"), Term.Small, (up == tot && relay && age != null && Convert.ToDouble(age) <= 30) ? Th.Text : Th.Bad, L + 14, ty + 22);
      return box.Bottom;
    }
    // ---- 02 ACTIVITY_LOG (as many rows as fit in H)
    public static int Log(Graphics g, int L, int y, int W, int H) {
      var lb = new Rectangle(L, y, W, H); Term.Box(g, lb, "02", "ACTIVITY_LOG", "LIVE");
      Term.Text(g, "TIME      TYPE  MESSAGE", Term.Tiny, Th.Muted, L + 14, y + 12);
      int rows = (lb.Height - 34) / 17; var rs = Feed.Rows; int start = Math.Max(0, rs.Count - rows), ry = y + 28, cut = W <= 470 ? 40 : Math.Max(12, (W - 140) / 7);
      for (int i = start; i < rs.Count; i++) {
        var r = rs[i]; var c = r.Bad ? Th.Bad : i == rs.Count - 1 ? Th.Amber : Th.Text;
        Term.Text(g, r.T.ToString("HH:mm:ss"), Term.Small, Th.Muted, L + 14, ry); Term.Text(g, r.Type, Term.Small, Th.AmberDim, L + 82, ry);
        Term.Text(g, Term.Cut(r.Msg, cut), Term.Small, c, L + 124, ry); ry += 17;
      }
      Term.Text(g, "_", Term.Small, Th.Amber, L + 14, Math.Min(ry, lb.Bottom - 18));
      return lb.Bottom;
    }
    // ---- 03 MINECRAFT
    public static int Mc(Graphics g, int L, int y, int W) {
      var o = App.St.Ops; int ry; var servers = State.L(State.D(o, "mc"), "servers");
      int mh = 22 + Math.Max(1, servers.Count) * 17; var mb = new Rectangle(L, y, W, mh);
      int playing = 0; foreach (var s in servers) playing += State.I(s, "online", 0);
      Term.Box(g, mb, "03", "MINECRAFT", playing > 0 ? playing + " PLAYING" : servers.Count + " NODES"); ry = y + 14;
      foreach (var s in servers) {
        string st = (State.S(s, "state") ?? "?").ToUpper(); int on = State.I(s, "online", 0);
        Term.Text(g, (on > 0 ? "● " : st == "ONLINE" ? "○ " : "· ") + Term.Cut(State.S(s, "title"), 26), Term.Small, on > 0 ? Th.Amber : st == "ONLINE" ? Th.Text : Th.Muted, L + 14, ry);
        Term.RText(g, on > 0 ? on + " ON" : st, Term.Small, on > 0 ? Th.Amber : Th.Muted, L + W - 12, ry); ry += 17;
        foreach (var pl in State.L(s, "players")) { Term.Text(g, "    › " + pl, Term.Small, Th.Text, L + 14, ry); ry += 17; }
      }
      return Math.Max(mb.Bottom, ry);
    }
    // ---- 04 ROUTINE
    public static int Routine(Graphics g, int L, int y, int W) {
      var o = App.St.Ops; int ry;
      var rt = State.D(o, "routine"); var left = State.L(rt, "left"); int rh = 22 + Math.Max(1, left.Count) * 17; var rb = new Rectangle(L, y, W, rh);
      Term.Box(g, rb, "04", "ROUTINE", State.I(rt, "done", 0) + "/" + State.I(rt, "total", 0) + " DONE"); ry = y + 14;
      if (left.Count == 0) Term.Text(g, "> all tasks complete", Term.Small, Th.Text, L + 14, ry);
      foreach (var t in left) { bool od = State.V(t, "overdue") is bool && (bool)State.V(t, "overdue");
        Term.Text(g, "> " + Term.Cut((State.S(t, "name") ?? "").ToLower(), 30), Term.Small, od ? Th.Bad : Th.Text, L + 14, ry);
        Term.RText(g, od ? "OVERDUE" : State.S(t, "at"), Term.Small, od ? Th.Bad : Th.Muted, L + W - 12, ry); ry += 17; }
      return rb.Bottom;
    }
    // ---- 07 LOCAL_NODE (companion helper state)
    public static int Local(Graphics g, int L, int y, int W) {
      var loc = App.St.Local; var lb = new Rectangle(L, y, W, 84); Term.Box(g, lb, "07", "LOCAL_NODE", Environment.MachineName.ToUpper());
      if (loc != null) { int bat = State.I(loc, "battery"); int ly = y + 16;
        Term.Text(g, "HEADSET", Term.Small, Th.Muted, L + 14, ly); Term.RText(g, bat >= 0 ? Term.Bar(bat, 10) + " " + bat + "%" : "OFFLINE", Term.Small, bat >= 0 && bat < 20 ? Th.Bad : Th.Text, L + W - 12, ly);
        Term.Text(g, "MIC", Term.Small, Th.Muted, L + 14, ly + 18); Term.RText(g, State.S(loc, "mic") == "headset" ? "BOOM" : "DESK WAVE:3", Term.Small, Th.Text, L + W - 12, ly + 18);
        Term.Text(g, "SOUND", Term.Small, Th.Muted, L + 14, ly + 36); Term.RText(g, State.S(loc, "audio") == "speakers" ? "MONITOR SPK" : "HEADSET", Term.Small, Th.Text, L + W - 12, ly + 36); }
      return lb.Bottom;
    }
  }
}
