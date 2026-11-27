// Discord voice panel: favourite voice channels, who's in them, join / leave, mute / deafen.
// Talks to the Discord desktop app on this PC over its local RPC pipe (\\.\pipe\discord-ipc-N) - nothing goes
// through any server but Discord's own token endpoint. Needs the user's own Discord application (Client ID + Secret,
// redirect http://localhost) because Discord only lets an app's owner / testers use the voice RPC scopes.
// Files (in the data folder): discord.json = client id + favourite channels; discord-auth.bin = secret + tokens,
// encrypted for this Windows user (DPAPI).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Ops {
  public class DcMember { public string Id, Name; public bool Mute, Deaf, Speaking; }
  public class DcChannel { public string Id, Name, GuildId, GuildName; public List<DcMember> Members = new List<DcMember>(); public bool Known; }

  public static class DiscordRpc {
    // ---- state the panel reads (copy-on-write lists, safe to read from the UI thread)
    public static string Status = "OFF";        // OFF (not set up) | CLOSED (Discord not running) | AUTH (approve in Discord) | CONNECTING | READY | ERROR
    public static string Detail = "";
    public static bool Mute, Deaf;
    public static string Current, CurrentName;   // voice channel we're in (null = none)
    public static List<DcChannel> Channels = new List<DcChannel>();   // favourites, plus the current channel first if it isn't one
    public static HashSet<string> Speaking = new HashSet<string>();
    public static event Action Changed;
    public static bool Fast;                     // hub open: poll members every 2.5 s instead of 15 s
    public static bool Configured { get { return !string.IsNullOrEmpty(clientId); } }

    static string dir, clientId, secret, access, refresh; static DateTime expires;
    static List<string[]> favs = new List<string[]>();   // id, name, guildId, guildName
    static readonly JavaScriptSerializer js = new JavaScriptSerializer();
    static Thread worker; static readonly AutoResetEvent wake = new AutoResetEvent(false);
    static readonly Queue<Action> jobs = new Queue<Action>();
    static Stream pipe; static readonly object writeLock = new object();
    static readonly Dictionary<string, Pending> pending = new Dictionary<string, Pending>();
    class Pending { public ManualResetEvent Done = new ManualResetEvent(false); public Dictionary<string, object> Data; public string Error; }
    static ManualResetEvent ready = new ManualResetEvent(false);
    static volatile bool connected; static string speakSub;

    static string CfgFile { get { return Path.Combine(dir, "discord.json"); } }
    static string AuthFile { get { return Path.Combine(dir, "discord-auth.bin"); } }

    // ---------------------------------------------------------------- start / config
    public static void Start(string dataDir) {
      dir = dataDir; Load();
      if (worker != null) return;
      worker = new Thread(Loop) { IsBackground = true, Name = "DiscordRpc" }; worker.Start();
    }

    static void Load() {
      try {
        if (File.Exists(CfgFile)) {
          var d = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(CfgFile));
          clientId = S(d, "clientId"); var plain = S(d, "clientSecret");
          favs.Clear(); var l = d.ContainsKey("channels") ? d["channels"] as System.Collections.ArrayList : null;
          if (l != null) foreach (Dictionary<string, object> c in l) favs.Add(new[] { S(c, "id"), S(c, "name"), S(c, "guildId"), S(c, "guildName") });
          LoadAuth();
          if (!string.IsNullOrEmpty(plain)) { secret = plain; SaveAuth(); Save(); }   // a secret written by hand is moved into the encrypted file
        }
      } catch (Exception e) { App.Diag("discord config: " + e.Message); }
      RebuildChannels();
    }
    static void Save() {
      try {
        var l = new List<object>(); foreach (var f in favs) l.Add(new Dictionary<string, object> { { "id", f[0] }, { "name", f[1] }, { "guildId", f[2] }, { "guildName", f[3] } });
        var d = new Dictionary<string, object> { { "clientId", clientId ?? "" }, { "channels", l } };
        File.WriteAllText(CfgFile, js.Serialize(d));
      } catch (Exception e) { App.Diag("discord save: " + e.Message); }
    }
    static void LoadAuth() {
      try {
        if (!File.Exists(AuthFile)) return;
        var d = js.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(Dpapi(File.ReadAllBytes(AuthFile), false)));
        secret = S(d, "secret"); access = S(d, "access"); refresh = S(d, "refresh");
        long ex; if (long.TryParse(S(d, "expires"), out ex)) expires = new DateTime(ex, DateTimeKind.Utc);
      } catch (Exception e) { App.Diag("discord auth file: " + e.Message); }
    }
    static void SaveAuth() {
      try {
        var d = new Dictionary<string, object> { { "secret", secret ?? "" }, { "access", access ?? "" }, { "refresh", refresh ?? "" }, { "expires", expires.Ticks.ToString() } };
        File.WriteAllBytes(AuthFile, Dpapi(Encoding.UTF8.GetBytes(js.Serialize(d)), true));
      } catch (Exception e) { App.Diag("discord auth save: " + e.Message); }
    }

    // from the setup window
    public static string ClientId { get { return clientId ?? ""; } }
    public static bool HasSecret { get { return !string.IsNullOrEmpty(secret); } }
    public static void SetCredentials(string id, string sec) {
      id = (id ?? "").Trim(); bool changed = id != (clientId ?? "");
      clientId = id; if (!string.IsNullOrWhiteSpace(sec)) secret = sec.Trim();
      if (changed) { access = refresh = null; expires = DateTime.MinValue; }
      Save(); SaveAuth(); Reconnect();
    }
    // OPS Bar's own Discord app ("OPS Console", Public Client: no secret needed). Only its owner + invited testers can use the
    // voice scopes until Discord approves the app.
    public const string BuiltInClientId = "1575728581412266105";
    public static bool UsingBuiltIn { get { return clientId == BuiltInClientId; } }
    public static void ConnectBuiltIn() { if (clientId != BuiltInClientId) { clientId = BuiltInClientId; secret = null; access = refresh = null; expires = DateTime.MinValue; } Save(); SaveAuth(); Reconnect(); }
    public static void Forget() { clientId = null; secret = access = refresh = null; favs.Clear(); try { File.Delete(AuthFile); } catch { } Save(); Reconnect(); RebuildChannels(); }
    public static void Reconnect() { Disconnect(); wake.Set(); }

    // ---------------------------------------------------------------- favourites
    public static bool IsFav(string id) { lock (favs) foreach (var f in favs) if (f[0] == id) return true; return false; }
    public static void ToggleFav(DcChannel c) {
      lock (favs) { int i = favs.FindIndex(f => f[0] == c.Id); if (i >= 0) favs.RemoveAt(i); else favs.Add(new[] { c.Id, c.Name, c.GuildId, c.GuildName }); }
      Save(); RebuildChannels(); Queue(PollAll);
    }
    static void RebuildChannels() {
      var old = new Dictionary<string, DcChannel>(); foreach (var c in Channels) old[c.Id] = c;
      var l = new List<DcChannel>();
      if (Current != null && !IsFav(Current)) l.Add(old.ContainsKey(Current) ? old[Current] : new DcChannel { Id = Current, Name = CurrentName ?? "voice" });
      lock (favs) foreach (var f in favs) l.Add(old.ContainsKey(f[0]) ? old[f[0]] : new DcChannel { Id = f[0], Name = f[1], GuildId = f[2], GuildName = f[3] });
      Channels = l; Raise();
    }
    static void Raise() { var h = Changed; if (h != null) try { h(); } catch { } }

    // ---------------------------------------------------------------- actions (from the UI; run on the worker)
    public static void ToggleMute() { Queue(() => Cmd("SET_VOICE_SETTINGS", new Dictionary<string, object> { { "mute", !Mute } })); }
    public static void ToggleDeaf() { Queue(() => Cmd("SET_VOICE_SETTINGS", new Dictionary<string, object> { { "deaf", !Deaf } })); }
    public static void Join(string channelId) { Queue(() => Cmd("SELECT_VOICE_CHANNEL", new Dictionary<string, object> { { "channel_id", channelId }, { "force", true } }, 8000)); }
    public static void Leave() { Queue(() => Cmd("SELECT_VOICE_CHANNEL", new Dictionary<string, object> { { "channel_id", null } })); }
    // every voice channel in every server (for the favourites picker); done() runs on the worker thread
    public static void FetchAll(Action<List<DcChannel>> done) {
      Queue(() => {
        var all = new List<DcChannel>();
        var g = Cmd("GET_GUILDS", new Dictionary<string, object>());
        if (g != null) foreach (Dictionary<string, object> gu in L(g, "guilds")) {
          var ch = Cmd("GET_CHANNELS", new Dictionary<string, object> { { "guild_id", S(gu, "id") } });
          if (ch == null) continue;
          foreach (Dictionary<string, object> c in L(ch, "channels")) { int t = I(c, "type"); if (t == 2 || t == 13) all.Add(new DcChannel { Id = S(c, "id"), Name = S(c, "name"), GuildId = S(gu, "id"), GuildName = S(gu, "name") }); }
        }
        done(all);
      });
    }
    static void Queue(Action a) { lock (jobs) jobs.Enqueue(a); wake.Set(); }

    // ---------------------------------------------------------------- worker
    static void Loop() {
      while (true) {
        try {
          if (!Configured) { Set("OFF", "not set up"); wake.WaitOne(3000); continue; }
          if (!Connect()) { Set("CLOSED", "Discord isn't running"); wake.WaitOne(8000); continue; }
          if (!Auth()) { Disconnect(); wake.WaitOne(15000); continue; }
          Cmd("SUBSCRIBE", new Dictionary<string, object>(), 5000, "VOICE_SETTINGS_UPDATE");
          Cmd("SUBSCRIBE", new Dictionary<string, object>(), 5000, "VOICE_CHANNEL_SELECT");
          var vs = Cmd("GET_VOICE_SETTINGS", new Dictionary<string, object>()); if (vs != null) { Mute = B(vs, "mute"); Deaf = B(vs, "deaf"); }
          var sel = Cmd("GET_SELECTED_VOICE_CHANNEL", new Dictionary<string, object>());
          SetCurrent(sel != null ? S(sel, "id") : null, sel != null ? S(sel, "name") : null);
          Set("READY", ""); PollAll();
          DateTime nextPoll = DateTime.Now.AddMilliseconds(Fast ? 2500 : 15000);
          while (connected) {
            Action job = null; lock (jobs) if (jobs.Count > 0) job = jobs.Dequeue();
            if (job != null) { try { job(); } catch (Exception e) { App.Diag("discord job: " + e.Message); } continue; }
            if (DateTime.Now >= nextPoll) { PollAll(); nextPoll = DateTime.Now.AddMilliseconds(Fast ? 2500 : 15000); }
            wake.WaitOne(Fast ? 500 : 2000);
          }
        } catch (Exception e) { App.Diag("discord loop: " + e.Message); Set("ERROR", e.Message); Disconnect(); Thread.Sleep(5000); }
      }
    }

    static void Set(string st, string detail) { if (st == Status && detail == Detail) return; Status = st; Detail = detail; if (st != "READY") { Current = null; } Raise(); }

    static bool Connect() {
      if (connected) return true;
      for (int i = 0; i < 10; i++) {
        try {
          var p = new System.IO.Pipes.NamedPipeClientStream(".", "discord-ipc-" + i, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
          p.Connect(300); pipe = p; break;
        } catch { }
      }
      if (pipe == null) return false;
      Set("CONNECTING", "talking to Discord"); ready.Reset(); connected = true; speakSub = null;
      new Thread(Reader) { IsBackground = true, Name = "DiscordRpcReader" }.Start();
      Write(0, new Dictionary<string, object> { { "v", 1 }, { "client_id", clientId } });
      if (!ready.WaitOne(6000)) { App.Diag("discord: no READY (wrong Client ID?)"); Set("ERROR", "Discord didn't accept the Client ID"); Disconnect(); return false; }
      return true;
    }
    static void Disconnect() {
      connected = false; var p = pipe; pipe = null; try { if (p != null) p.Dispose(); } catch { }
      lock (pending) { foreach (var x in pending.Values) { x.Error = "disconnected"; x.Done.Set(); } pending.Clear(); }
    }

    static bool Auth() {
      if (!string.IsNullOrEmpty(access) && DateTime.UtcNow < expires.AddMinutes(-5) && Authenticate()) return true;
      if (!string.IsNullOrEmpty(refresh) && Token("refresh_token", refresh) && Authenticate()) return true;
      Set("AUTH", "click Authorize in Discord");
      Pending pd;
      var r = Cmd("AUTHORIZE", new Dictionary<string, object> { { "client_id", clientId }, { "scopes", new[] { "rpc", "rpc.voice.read", "rpc.voice.write", "identify", "guilds" } } }, 180000, null, out pd);
      if (r == null) { var why = pd != null && pd.Error != null ? pd.Error : "not authorized"; App.Diag("discord authorize: " + why); Set("ERROR", UsingBuiltIn && pd != null && pd.Error != null && pd.Error != "timeout" ? "Discord said no - ask the OPS Bar owner to add you as a tester" : Short(why)); return false; }
      if (!Token("authorization_code", S(r, "code"))) return false;
      return Authenticate();
    }
    static bool Authenticate() {
      Pending pd; var r = Cmd("AUTHENTICATE", new Dictionary<string, object> { { "access_token", access } }, 8000, null, out pd);
      if (r == null) { App.Diag("discord authenticate: " + (pd != null ? pd.Error : "?")); return false; }
      return true;
    }
    // OAuth token exchange / refresh (Discord's token endpoint; the secret is optional if the app is a Public Client)
    // Test: can this app log in WITHOUT the secret (Discord app set to "Public Client")? Uses the saved refresh token.
    public static void TestPublic() {
      Queue(() => {
        if (string.IsNullOrEmpty(refresh)) { App.Diag("discord public test: no refresh token"); return; }
        var keep = secret; secret = null; noClear = true;
        bool ok = Token("refresh_token", refresh);
        secret = keep; noClear = false; SaveAuth();
        App.Diag("discord public test: " + (ok ? "OK - token refreshed WITHOUT the secret" : "FAILED without the secret"));
      });
    }
    static bool noClear;
    static bool Token(string grant, string value) {
      try {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var body = "client_id=" + Uri.EscapeDataString(clientId) + "&grant_type=" + grant + (grant == "refresh_token" ? "&refresh_token=" : "&code=") + Uri.EscapeDataString(value ?? "")
          + "&redirect_uri=" + Uri.EscapeDataString("http://localhost") + (string.IsNullOrEmpty(secret) ? "" : "&client_secret=" + Uri.EscapeDataString(secret));
        var req = (HttpWebRequest)WebRequest.Create("https://discord.com/api/oauth2/token");
        req.Method = "POST"; req.ContentType = "application/x-www-form-urlencoded"; req.UserAgent = "OPSBar"; req.Timeout = 15000;
        var b = Encoding.UTF8.GetBytes(body); using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length);
        string resp; using (var r = req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream())) resp = sr.ReadToEnd();
        var d = js.Deserialize<Dictionary<string, object>>(resp);
        access = S(d, "access_token"); refresh = S(d, "refresh_token") ?? refresh; expires = DateTime.UtcNow.AddSeconds(I(d, "expires_in") > 0 ? I(d, "expires_in") : 3600);
        SaveAuth(); return !string.IsNullOrEmpty(access);
      } catch (WebException we) {
        string msg = we.Message; try { using (var sr = new StreamReader(we.Response.GetResponseStream())) msg = sr.ReadToEnd(); } catch { }
        App.Diag("discord token (" + grant + "): " + msg);
        if (grant == "refresh_token") { if (!noClear) { refresh = null; SaveAuth(); } }
        else Set("ERROR", msg.Contains("invalid_client") ? "Client Secret missing or wrong" : msg.Contains("redirect_uri") ? "add http://localhost as a Redirect in the Discord app" : "token exchange failed");
        return false;
      } catch (Exception e) { App.Diag("discord token: " + e.Message); return false; }
    }

    static void SetCurrent(string id, string name) {
      Current = id; CurrentName = name;
      if (speakSub != id) {
        var args = new Dictionary<string, object>();
        if (speakSub != null) foreach (var ev in new[] { "SPEAKING_START", "SPEAKING_STOP", "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE" }) Cmd("UNSUBSCRIBE", new Dictionary<string, object> { { "channel_id", speakSub } }, 3000, ev);
        lock (Speaking) Speaking.Clear();
        speakSub = id;
        if (id != null) foreach (var ev in new[] { "SPEAKING_START", "SPEAKING_STOP", "VOICE_STATE_CREATE", "VOICE_STATE_UPDATE", "VOICE_STATE_DELETE" }) Cmd("SUBSCRIBE", new Dictionary<string, object> { { "channel_id", id } }, 3000, ev);
      }
      RebuildChannels();
    }

    static void PollAll() { foreach (var c in Channels) Poll(c.Id); }
    static void Poll(string id) {
      var d = Cmd("GET_CHANNEL", new Dictionary<string, object> { { "channel_id", id } }, 5000);
      if (d == null) return;
      var c = Channels.Find(x => x.Id == id); if (c == null) return;
      var mem = new List<DcMember>();
      foreach (Dictionary<string, object> v in L(d, "voice_states")) {
        var u = D(v, "user"); var st = D(v, "voice_state");
        string name = S(v, "nick"); if (string.IsNullOrEmpty(name)) name = S(u, "global_name"); if (string.IsNullOrEmpty(name)) name = S(u, "username");
        mem.Add(new DcMember { Id = S(u, "id"), Name = name ?? "?", Mute = B(st, "self_mute") || B(st, "mute") || B(st, "suppress"), Deaf = B(st, "self_deaf") || B(st, "deaf") });
      }
      c.Name = S(d, "name") ?? c.Name; c.Members = mem; c.Known = true;
      if (c.GuildId == null) c.GuildId = S(d, "guild_id");
      Raise();
    }

    // ---------------------------------------------------------------- pipe protocol (opcode int32, length int32, JSON)
    static Dictionary<string, object> Cmd(string cmd, Dictionary<string, object> args, int timeout = 5000, string evt = null) { Pending pd; return Cmd(cmd, args, timeout, evt, out pd); }
    static Dictionary<string, object> Cmd(string cmd, Dictionary<string, object> args, int timeout, string evt, out Pending pd) {
      pd = null; if (!connected) return null;
      var nonce = Guid.NewGuid().ToString(); var p = new Pending(); pd = p;
      lock (pending) pending[nonce] = p;
      var m = new Dictionary<string, object> { { "cmd", cmd }, { "args", args }, { "nonce", nonce } }; if (evt != null) m["evt"] = evt;
      try { Write(1, m); } catch (Exception e) { App.Diag("discord write: " + e.Message); Disconnect(); return null; }
      bool ok = p.Done.WaitOne(timeout);
      lock (pending) pending.Remove(nonce);
      if (!ok) { p.Error = "timeout"; return null; }
      if (p.Error != null) { if (cmd != "UNSUBSCRIBE") App.Diag("discord " + cmd + ": " + p.Error); return null; }
      return p.Data ?? new Dictionary<string, object>();
    }
    static void Write(int op, object payload) {
      var s = pipe; if (s == null) throw new IOException("no pipe");
      var body = Encoding.UTF8.GetBytes(js.Serialize(payload)); var buf = new byte[8 + body.Length];
      BitConverter.GetBytes(op).CopyTo(buf, 0); BitConverter.GetBytes(body.Length).CopyTo(buf, 4); body.CopyTo(buf, 8);
      lock (writeLock) { s.Write(buf, 0, buf.Length); s.Flush(); }
    }
    static void Reader() {
      var s = pipe; var hdr = new byte[8];
      try {
        while (connected && s == pipe) {
          if (!ReadFull(s, hdr, 8)) break;
          int op = BitConverter.ToInt32(hdr, 0), len = BitConverter.ToInt32(hdr, 4);
          if (len < 0 || len > 8 * 1024 * 1024) break;
          var body = new byte[len]; if (!ReadFull(s, body, len)) break;
          var json = Encoding.UTF8.GetString(body);
          if (op == 2) { App.Diag("discord closed the connection: " + json); break; }
          if (op == 3) { try { var pb = new byte[8 + len]; BitConverter.GetBytes(4).CopyTo(pb, 0); BitConverter.GetBytes(len).CopyTo(pb, 4); body.CopyTo(pb, 8); lock (writeLock) { s.Write(pb, 0, pb.Length); s.Flush(); } } catch { } continue; }
          if (op != 1) continue;
          Dispatch(js.Deserialize<Dictionary<string, object>>(json));
        }
      } catch (Exception e) { if (connected) App.Diag("discord read: " + e.Message); }
      if (s == pipe) { Disconnect(); Set("CLOSED", "Discord closed"); wake.Set(); }
    }
    static bool ReadFull(Stream s, byte[] b, int n) { int got = 0; while (got < n) { int r = s.Read(b, got, n - got); if (r <= 0) return false; got += r; } return true; }

    static void Dispatch(Dictionary<string, object> m) {
      string cmd = S(m, "cmd"), evt = S(m, "evt"), nonce = S(m, "nonce"); var data = D(m, "data");
      if (cmd == "DISPATCH") {
        switch (evt) {
          case "READY": ready.Set(); break;
          case "VOICE_SETTINGS_UPDATE": if (data.ContainsKey("mute")) Mute = B(data, "mute"); if (data.ContainsKey("deaf")) Deaf = B(data, "deaf"); Raise(); break;
          case "VOICE_CHANNEL_SELECT": { var id = S(data, "channel_id"); Queue(() => { string nm = null; if (id != null) { var c = Cmd("GET_CHANNEL", new Dictionary<string, object> { { "channel_id", id } }); if (c != null) nm = S(c, "name"); } SetCurrent(id, nm); if (id != null) Poll(id); }); break; }
          case "SPEAKING_START": lock (Speaking) Speaking.Add(S(data, "user_id")); Raise(); break;
          case "SPEAKING_STOP": lock (Speaking) Speaking.Remove(S(data, "user_id")); Raise(); break;
          case "VOICE_STATE_CREATE": case "VOICE_STATE_UPDATE": case "VOICE_STATE_DELETE": { var id = Current; if (id != null) Queue(() => Poll(id)); break; }
        }
        return;
      }
      if (nonce == null) return;
      Pending p; lock (pending) pending.TryGetValue(nonce, out p);
      if (p == null) return;
      if (evt == "ERROR") p.Error = S(data, "message") ?? "error"; else p.Data = data;
      p.Done.Set();
    }

    // ---------------------------------------------------------------- helpers
    static string Short(string s) { return s.Length > 60 ? s.Substring(0, 60) : s; }
    static Dictionary<string, object> D(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v is Dictionary<string, object> ? (Dictionary<string, object>)v : new Dictionary<string, object>(); }
    static System.Collections.ArrayList L(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v is System.Collections.ArrayList ? (System.Collections.ArrayList)v : new System.Collections.ArrayList(); }
    static string S(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : null; }
    static int I(Dictionary<string, object> d, string k) { object v; int i; return d != null && d.TryGetValue(k, out v) && v != null && int.TryParse(Convert.ToString(v), out i) ? i : 0; }
    static bool B(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v is bool && (bool)v; }

    [StructLayout(LayoutKind.Sequential)] struct BLOB { public int cb; public IntPtr pb; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptProtectData(ref BLOB i, string desc, IntPtr ent, IntPtr res, IntPtr prompt, int flags, ref BLOB o);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptUnprotectData(ref BLOB i, IntPtr desc, IntPtr ent, IntPtr res, IntPtr prompt, int flags, ref BLOB o);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    static byte[] Dpapi(byte[] data, bool protect) {   // encrypt/decrypt for the current Windows user
      var i = new BLOB { cb = data.Length, pb = Marshal.AllocHGlobal(data.Length) }; var o = new BLOB();
      try {
        Marshal.Copy(data, 0, i.pb, data.Length);
        bool ok = protect ? CryptProtectData(ref i, "OPS Discord", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref o) : CryptUnprotectData(ref i, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, ref o);
        if (!ok) throw new InvalidOperationException("DPAPI error " + Marshal.GetLastWin32Error());
        var r = new byte[o.cb]; Marshal.Copy(o.pb, r, 0, o.cb); return r;
      } finally { Marshal.FreeHGlobal(i.pb); if (o.pb != IntPtr.Zero) LocalFree(o.pb); }
    }
  }

  // ---------------------------------------------------------------- the pane (drawn inside the right deck)
  public static class DiscordPane {
    // draws "05 // DISCORD" at y; adds clickable rects (deck coordinates) to hits; returns the bottom
    public static int Paint(Graphics g, int L, int y, int W, List<KeyValuePair<Rectangle, Action>> hits, int maxH) {
      var st = DiscordRpc.Status; var chans = DiscordRpc.Channels;
      string right = st == "READY" ? (DiscordRpc.Current != null ? "● LIVE" : "IDLE") : st == "OFF" ? "SETUP" : st;
      // height: header + controls + channels with their members (members capped so it never runs off the deck)
      int lines = 0; foreach (var c in chans) lines += 1 + Math.Min(c.Members.Count, 6) + (c.Members.Count > 6 ? 1 : 0);
      int h = st == "READY" ? Math.Min(maxH, 52 + Math.Max(1, lines) * 16 + 6) : 64;
      var box = new Rectangle(L, y, W, h);
      Term.Box(g, box, "05", "DISCORD", right);
      int x = L + 14, ty = y + 16, rx = L + W - 12;
      if (st != "READY") {
        string msg = st == "OFF" ? "> not set up - click to connect" : st == "CLOSED" ? "> Discord isn't running" : st == "AUTH" ? "> click AUTHORIZE in Discord" : st == "CONNECTING" ? "> connecting ..." : "> " + Term.Cut(DiscordRpc.Detail, 40);
        Term.Text(g, msg, Term.Small, st == "ERROR" ? Th.Bad : Th.Text, x, ty);
        if (st == "ERROR" || st == "OFF") Term.Text(g, "  click here to open the Discord setup", Term.Tiny, Th.Muted, x, ty + 18);
        hits.Add(new KeyValuePair<Rectangle, Action>(box, () => { if (OpenSetup != null) OpenSetup(); }));
        return box.Bottom;
      }
      // controls
      int bx = x;
      bx = Btn(g, hits, bx, ty, DiscordRpc.Mute ? "MUTED" : "MUTE", DiscordRpc.Mute, DiscordRpc.ToggleMute);
      bx = Btn(g, hits, bx, ty, DiscordRpc.Deaf ? "DEAFENED" : "DEAFEN", DiscordRpc.Deaf, DiscordRpc.ToggleDeaf);
      if (DiscordRpc.Current != null) bx = Btn(g, hits, bx, ty, "LEAVE", false, DiscordRpc.Leave);
      var addW = (int)g.MeasureString("+ CHANNELS", Term.Tiny).Width + 10; var ar = new Rectangle(rx - addW, ty, addW, 17);
      using (var p = new Pen(Th.Line)) g.DrawRectangle(p, ar); Term.Text(g, "+ CHANNELS", Term.Tiny, Th.AmberDim, ar.Left + 5, ty + 2);
      hits.Add(new KeyValuePair<Rectangle, Action>(ar, () => { if (PickChannels != null) PickChannels(); }));
      ty += 28;
      if (chans.Count == 0) { Term.Text(g, "> pick voice channels with + CHANNELS", Term.Small, Th.Muted, x, ty); return box.Bottom; }
      HashSet<string> speaking; lock (DiscordRpc.Speaking) speaking = new HashSet<string>(DiscordRpc.Speaking);
      foreach (var c in chans) {
        if (ty > box.Bottom - 18) break;
        bool here = c.Id == DiscordRpc.Current;
        Term.Text(g, (here ? "◉ " : "○ ") + Term.Cut(c.Name, 18) + (c.GuildName != null ? "  · " + Term.Cut(c.GuildName, 12) : ""), Term.Small, here ? Th.Amber : Th.Text, x, ty);
        if (!here) {
          var jw = (int)g.MeasureString("JOIN", Term.Tiny).Width + 10; var jr = new Rectangle(rx - jw, ty, jw, 15); var id = c.Id;
          using (var p = new Pen(Th.AmberDim)) g.DrawRectangle(p, jr); Term.Text(g, "JOIN", Term.Tiny, Th.Amber, jr.Left + 5, ty + 1);
          hits.Add(new KeyValuePair<Rectangle, Action>(jr, () => DiscordRpc.Join(id)));
          if (c.Members.Count > 0) Term.RText(g, c.Members.Count + "", Term.Tiny, Th.Muted, jr.Left - 6, ty + 1);
        } else Term.RText(g, "YOU'RE HERE", Term.Tiny, Th.Amber, rx, ty + 1);
        ty += 16;
        int shown = 0;
        foreach (var m in c.Members) {
          if (shown == 6 || ty > box.Bottom - 18) { Term.Text(g, "    + " + (c.Members.Count - shown) + " more", Term.Tiny, Th.Muted, x, ty); ty += 16; break; }
          bool talk = here && speaking.Contains(m.Id);
          Term.Text(g, (talk ? "    ● " : "    › ") + Term.Cut(m.Name, 22), Term.Small, talk ? Th.Amber : Th.Text, x, ty);
          string flags = (m.Deaf ? "DEAF" : m.Mute ? "MUTE" : ""); if (flags != "") Term.RText(g, flags, Term.Tiny, Th.Muted, rx, ty + 1);
          ty += 16; shown++;
        }
      }
      return box.Bottom;
    }
    static int Btn(Graphics g, List<KeyValuePair<Rectangle, Action>> hits, int x, int y, string text, bool on, Action a) {
      int w = (int)g.MeasureString(text, Term.Tiny).Width + 12; var r = new Rectangle(x, y, w, 17);
      if (on) using (var b = new SolidBrush(Color.FromArgb(70, Th.Bad))) g.FillRectangle(b, r);
      using (var p = new Pen(on ? Th.Bad : Th.Line)) g.DrawRectangle(p, r);
      Term.Text(g, text, Term.Tiny, on ? Th.Bad : Th.Text, x + 6, y + 2);
      hits.Add(new KeyValuePair<Rectangle, Action>(r, a)); return x + w + 6;
    }
    public static Action OpenSetup, PickChannels;   // wired by the hub

    // favourites picker: a menu of servers -> voice channels (tick = shown in the pane)
    public static void ShowPicker(Control owner) {
      var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
      try { MenuColors(menu); } catch { }
      menu.Items.Add(new ToolStripMenuItem("loading voice channels ...") { Enabled = false });
      menu.Items.Add(new ToolStripSeparator());
      menu.Items.Add("Discord setup ...", null, (s, e) => { if (OpenSetup != null) OpenSetup(); });
      foreach (ToolStripItem x in menu.Items) x.ForeColor = Th.Text;
      var at = Cursor.Position; menu.Show(at);
      DiscordRpc.FetchAll(all => {
        try {
          owner.BeginInvoke((Action)(() => {
            menu.Items.RemoveAt(0);
            if (all.Count == 0) { menu.Items.Insert(0, new ToolStripMenuItem("no voice channels found") { Enabled = false, ForeColor = Th.Muted }); return; }
            var byGuild = new SortedDictionary<string, List<DcChannel>>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in all) { var k = c.GuildName ?? "?"; if (!byGuild.ContainsKey(k)) byGuild[k] = new List<DcChannel>(); byGuild[k].Add(c); }
            int i = 0;
            foreach (var kv in byGuild) {
              var gi = new ToolStripMenuItem(kv.Key) { ForeColor = Th.Text };
              gi.DropDown.BackColor = Th.Panel; gi.DropDown.ForeColor = Th.Text; gi.DropDown.Renderer = menu.Renderer;   // submenus don't inherit the dark colours
              foreach (var c in kv.Value) { var cc = c; var it = new ToolStripMenuItem("🔊 " + c.Name) { Checked = DiscordRpc.IsFav(c.Id), ForeColor = Th.Text, BackColor = Th.Panel }; it.Click += (s, e) => DiscordRpc.ToggleFav(cc); gi.DropDownItems.Add(it); if (it.Checked) gi.Text = "● " + kv.Key; }
              menu.Items.Insert(i++, gi);
            }
          }));
        } catch { }
      });
    }
    static void MenuColors(ContextMenuStrip m) { m.BackColor = Th.Panel; m.ForeColor = Th.Text; m.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors()); }
    class DarkMenuColors : ProfessionalColorTable {
      public override Color MenuItemSelected { get { return Color.FromArgb(40, 40, 40); } }
      public override Color MenuItemBorder { get { return Th.Line; } }
      public override Color MenuBorder { get { return Th.Line; } }
      public override Color ToolStripDropDownBackground { get { return Th.Panel; } }
      public override Color ImageMarginGradientBegin { get { return Th.Panel; } }
      public override Color ImageMarginGradientMiddle { get { return Th.Panel; } }
      public override Color ImageMarginGradientEnd { get { return Th.Panel; } }
      public override Color CheckBackground { get { return Color.FromArgb(50, 50, 50); } }
      public override Color CheckSelectedBackground { get { return Color.FromArgb(60, 60, 60); } }
    }
  }

  // ---------------------------------------------------------------- setup window (Client ID + Secret are typed here, never sent anywhere but Discord)
  public class DiscordSetupForm : Form {
    public DiscordSetupForm() {
      Text = "OPS — Discord voice panel"; StartPosition = FormStartPosition.CenterScreen; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; TopMost = true;
      BackColor = Th.Bg; ForeColor = Th.Text; Font = Th.F(9.5f); ClientSize = new Size(600, 330); AutoScaleMode = AutoScaleMode.Dpi;
      int y = 16;
      Add(new Label { Text = "DISCORD VOICE PANEL", Font = Th.F(13f, true), ForeColor = Th.Amber, AutoSize = true, Left = 18, Top = y }); y += 34;
      Add(new Label { Text = "See who's in your favourite voice channels, join / leave, mute and deafen - right from the OPS hub.\n\n" +
        "Press Connect: Discord asks you to Authorize \"OPS Console\" once. OPS talks only to the Discord app on this PC; your login is stored encrypted for your Windows account.",
        AutoSize = true, UseMnemonic = false, MaximumSize = new Size(560, 0), Left = 18, Top = y }); y += 100;
      Add(new Label { Text = "While OPS Bar is in testing, Discord only allows accounts the OPS Bar owner has added as testers - if Discord says no, send them your Discord username.", AutoSize = true, MaximumSize = new Size(560, 0), Left = 18, Top = y, ForeColor = Th.Muted }); y += 62;
      var go = new Button { Text = DiscordRpc.UsingBuiltIn && DiscordRpc.Configured ? "Reconnect" : "Connect with Discord", Left = 18, Top = y, Width = 230, Height = 34, FlatStyle = FlatStyle.Flat, ForeColor = Th.Amber, BackColor = Th.Panel };
      go.Click += (s, e) => { DiscordRpc.ConnectBuiltIn(); Close(); }; Add(go); AcceptButton = go;
      var adv = new LinkLabel { Text = "Advanced: use my own Discord app", AutoSize = true, Left = 270, Top = y + 9, LinkColor = Th.AmberDim, ActiveLinkColor = Th.Amber }; Add(adv);
      if (DiscordRpc.Configured) { var off = new Button { Text = "Disconnect && forget", Left = 18, Top = y + 44, Width = 230, Height = 30, FlatStyle = FlatStyle.Flat, ForeColor = Th.Muted, BackColor = Th.Panel }; off.Click += (s, e) => { DiscordRpc.Forget(); Close(); }; Add(off); }
      int advTop = y + 90;
      adv.Click += (s, e) => { adv.Enabled = false; ClientSize = new Size(600, advTop + 300); BuildAdvanced(advTop); };
      if (DiscordRpc.Configured && !DiscordRpc.UsingBuiltIn) { adv.Enabled = false; ClientSize = new Size(600, advTop + 300); BuildAdvanced(advTop); }
    }
    void BuildAdvanced(int y) {
      Add(new Label { Text = "OWN DISCORD APP", Font = Th.F(10f, true), ForeColor = Th.AmberDim, AutoSize = true, Left = 18, Top = y }); y += 26;
      Add(new Label { Text = "Developer Portal → New Application → OAuth2: add Redirect  http://localhost , turn on Public Client, Save. Copy the Client ID below (a secret is only needed if Public Client is off).",
        AutoSize = true, UseMnemonic = false, MaximumSize = new Size(560, 0), Left = 18, Top = y }); y += 56;
      var portal = new Button { Text = "Open Developer Portal", Left = 18, Top = y, Width = 200, Height = 28, FlatStyle = FlatStyle.Flat, ForeColor = Th.Amber, BackColor = Th.Panel };
      portal.Click += (s, e) => { try { System.Diagnostics.Process.Start("https://discord.com/developers/applications"); } catch { } }; Add(portal); y += 42;
      Add(new Label { Text = "CLIENT ID", ForeColor = Th.AmberDim, AutoSize = true, Left = 18, Top = y + 4 });
      var id = new TextBox { Left = 160, Top = y, Width = 410, Text = DiscordRpc.UsingBuiltIn ? "" : DiscordRpc.ClientId, BackColor = Th.Panel, ForeColor = Th.Text, BorderStyle = BorderStyle.FixedSingle }; Add(id); y += 34;
      Add(new Label { Text = "SECRET (optional)", ForeColor = Th.AmberDim, AutoSize = true, Left = 18, Top = y + 4 });
      var sec = new TextBox { Left = 160, Top = y, Width = 410, UseSystemPasswordChar = true, BackColor = Th.Panel, ForeColor = Th.Text, BorderStyle = BorderStyle.FixedSingle }; Add(sec); y += 26;
      Add(new Label { Text = DiscordRpc.HasSecret ? "(a secret is saved - leave empty to keep it)" : "", ForeColor = Th.Muted, AutoSize = true, Left = 160, Top = y }); y += 28;
      var save = new Button { Text = "Use my app", Left = 370, Top = y, Width = 200, Height = 30, FlatStyle = FlatStyle.Flat, ForeColor = Th.Amber, BackColor = Th.Panel };
      save.Click += (s, e) => {
        var v = id.Text.Trim(); long n;
        if (!long.TryParse(v, out n)) { MessageBox.Show(this, "The Client ID is a long number (Developer Portal → OAuth2 → Client ID).", "OPS"); return; }
        DiscordRpc.SetCredentials(v, sec.Text); Close();
      };
      Add(save);
    }
    void Add(Control c) { Controls.Add(c); }
  }
}
