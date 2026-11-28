// User settings, stored as %LOCALAPPDATA%\OPSBar\settings.json.
// Defaults are safe for a brand-new user: no network feed, no Win-key takeover, no Wave Link auto-start.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Ops {
  public class QuickLink { public string Name { get; set; } public string Url { get; set; } }

  public class Settings {
    // ---- look
    public string Theme { get; set; } = "mono";          // mono | amber | cyan | custom
    public string Accent { get; set; } = "";             // "#RRGGBB" accent for the custom theme (or to tint a preset)
    public int HubScale { get; set; } = 100;             // hub size in %, 50-150 in steps of 25 (100 = fitted to the screen)

    // ---- keys
    public string Hotkey { get; set; } = "Ctrl+Alt+O";   // opens/closes the hub
    public string ClockFormat { get; set; } = "auto";     // auto (follow Windows) | 12 | 24
    public bool WinKeyOpens { get; set; } = false;
    public bool ClickMinimizes { get; set; } = true;     // clicking the app that's already in front minimises it (like Windows)       // a lone Win key press opens OPS instead of the Start menu
    public bool BarAllMonitors { get; set; } = false;    // an OPS bar on every monitor (not just the main one)
    public bool BarOwnApps { get; set; } = true;         // ...and each bar shows only the apps on its own monitor
    public Dictionary<string, string> BarAlign { get; set; } = new Dictionary<string, string>();   // per extra monitor (device name): auto | left | center | right

    // ---- hub
    public string HomeUrl { get; set; } = "";            // web page shown in the HOME tab (empty = no HOME tab)
    public List<QuickLink> Links { get; set; } = new List<QuickLink>();   // quick-link tabs next to HOME/APPS/FILES
    public bool ShowLeftDeck { get; set; } = true;       // hub side panels: left = system status + activity log
    public bool ShowRightDeck { get; set; } = true;      // right = Minecraft/routine (if fed), Discord voice, notes
    public bool ShowMixer { get; set; } = true;          // audio mixer under the viewport (off = the viewport takes the height)
    public List<string> HiddenPanels { get; set; } = new List<string>();   // single side-panel boxes switched off: sys log mc routine discord local notes

    // ---- optional status feed (a JSON endpoint in the OPS feed format, e.g. a home server)
    public string FeedUrl { get; set; } = "";            // empty = show this PC's own stats
    public string FeedLabel { get; set; } = "SERVER";

    // ---- optional extras
    public string LocalStateFile { get; set; } = "";     // JSON written by a companion helper (headset battery, mic, output)
    public bool WaveLinkMixer { get; set; } = true;      // use Elgato Wave Link's mixer when Wave Link is installed
    public bool WaveLinkAutoStart { get; set; } = false; // launch Wave Link at sign-in if it isn't running
    public bool Greeting { get; set; } = true;           // welcome screen once per PC start
    public string GreetingName { get; set; } = "";       // empty = Windows user name

    // ---- updates (GitHub "owner/repo" whose latest release is checked; empty = no check)
    public bool UpdateCheck { get; set; } = true;
    public string UpdateRepo { get; set; } = "PizzaHeroGaming/OPS-Bar";
    public bool FirstRunDone { get; set; } = false;      // the first-run welcome has been shown

    // ---- taskbar (used by the installer, phase 4)
    public string TaskbarMode { get; set; } = "overlay"; // overlay | full

    [ScriptIgnore] public string Path_ { get; private set; }

    public static Settings Load(string dir) {
      var path = Path.Combine(dir, "settings.json"); Settings s = null;
      try { if (File.Exists(path)) s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path)); }
      catch (Exception e) { App.Diag("settings.json unreadable, using defaults: " + e.Message); }
      if (s == null) s = new Settings();
      if (s.Links == null) s.Links = new List<QuickLink>();
      if (s.HiddenPanels == null) s.HiddenPanels = new List<string>();
      if (s.BarAlign == null) s.BarAlign = new Dictionary<string, string>();
      s.Path_ = path;
      if (!File.Exists(path)) s.Save();   // first run: write the defaults so the user can see/edit them
      return s;
    }

    public void Save() {
      try { File.WriteAllText(Path_, Pretty(new JavaScriptSerializer().Serialize(this)), new UTF8Encoding(false)); }
      catch (Exception e) { App.Diag("could not save settings: " + e.Message); }
    }

    // First run: a starter pins.json (launcher pins + Files places) so the APPS/FILES tabs aren't empty.
    public static void EnsureDefaultPins(string dir) {
      var path = Path.Combine(dir, "pins.json"); if (File.Exists(path)) return;
      const string json = @"{
  ""note"": ""OPS Bar launcher pins. target = .lnk/.exe path (env vars ok) or app:<AppUserModelId>. A folder is an entry with folder + items."",
  ""items"": [
    { ""name"": ""File Explorer"", ""target"": ""app:Microsoft.Windows.Explorer"" },
    { ""name"": ""Settings"", ""target"": ""app:windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel"" },
    { ""name"": ""Microsoft Edge"", ""target"": ""app:MSEdge"" },
    { ""name"": ""Terminal"", ""target"": ""app:Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"" },
    { ""name"": ""Notepad"", ""target"": ""app:Microsoft.WindowsNotepad_8wekyb3d8bbwe!App"" },
    { ""name"": ""Task Manager"", ""target"": ""%windir%\\System32\\Taskmgr.exe"" }
  ],
  ""places"": [
    { ""name"": ""Desktop"", ""path"": ""shell:Desktop"" },
    { ""name"": ""Downloads"", ""path"": ""shell:Downloads"" },
    { ""name"": ""Documents"", ""path"": ""shell:Personal"" },
    { ""name"": ""Pictures"", ""path"": ""shell:My Pictures"" },
    { ""name"": ""This PC"", ""path"": ""shell:MyComputerFolder"" }
  ]
}";
      try { File.WriteAllText(path, json, new UTF8Encoding(false)); } catch (Exception e) { App.Diag("could not write default pins.json: " + e.Message); }
    }

    [ScriptIgnore] public string GreetingNameOrUser { get { return string.IsNullOrWhiteSpace(GreetingName) ? Environment.UserName : GreetingName.Trim(); } }
    [ScriptIgnore] public string LocalStatePath { get { return string.IsNullOrWhiteSpace(LocalStateFile) ? null : Environment.ExpandEnvironmentVariables(LocalStateFile); } }
    [ScriptIgnore] public bool HasFeed { get { return !string.IsNullOrWhiteSpace(FeedUrl); } }

    // JavaScriptSerializer writes one long line; indent it so the file is readable by hand.
    internal static string Pretty(string json) {
      var sb = new StringBuilder(); int ind = 0; bool q = false;
      for (int i = 0; i < json.Length; i++) {
        char c = json[i];
        if (c == '"' && (i == 0 || json[i - 1] != '\\')) q = !q;
        if (q) { sb.Append(c); continue; }
        switch (c) {
          case '{': case '[': sb.Append(c); sb.Append("\r\n"); ind++; sb.Append(new string(' ', ind * 2)); break;
          case '}': case ']': sb.Append("\r\n"); ind--; sb.Append(new string(' ', ind * 2)); sb.Append(c); break;
          case ',': sb.Append(c); sb.Append("\r\n"); sb.Append(new string(' ', ind * 2)); break;
          case ':': sb.Append(": "); break;
          default: sb.Append(c); break;
        }
      }
      return sb.ToString().Replace("\\u003c", "<").Replace("\\u003e", ">").Replace("\\u0026", "&").Replace("\\u0027", "'");   // the serializer escapes these; plain JSON doesn't need it
    }
  }
}
