using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DeskGlide;

// DeskGlide's decisions and texts, with no side effects (DeskGlide.ps1's pure functions), so the self-test can call them.
// `me` is this PC's name. Names compare in any case, as PowerShell's -eq does.
public static partial class Rules {   // Health.cs: the window's Health list
  public const int Proto = 5;   // 'ver' in the state message; DeskGlide 3 sends none, so new features stay off with it; 5 = DeskGlide Link
  public static readonly Dictionary<string, string> Opp = new(StringComparer.OrdinalIgnoreCase) { ["left"] = "right", ["right"] = "left", ["up"] = "down", ["down"] = "up" };
  static bool Eq(string a, string b) { return Ps.Eq(a, b); }
  static bool Has(string s) { return !string.IsNullOrEmpty(s); }
  const RegexOptions CI = RegexOptions.IgnoreCase;

  // ---------- Synergy ----------
  // Screen name in the last Synergy 'switch from "A" to "B"' line, or null.
  public static string GetTarget(string text) {
    var m = Regex.Matches(text ?? "", "switch from \"[^\"]+\" to \"([^\"]+)\"");
    return m.Count > 0 ? m[m.Count - 1].Groups[1].Value : null;
  }
  // Whole lines from byte `from` to the end of the log; pos = where the next read starts (a partial last line waits).
  public static string ReadLines(string path, long from, out long pos) {
    byte[] b; int n;
    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
      if (fs.Length < from) from = 0;   // log rotated
      fs.Position = from; b = new byte[fs.Length - from]; n = fs.Read(b, 0, b.Length);
    }
    int end = n > 0 ? Array.LastIndexOf(b, (byte)10, n - 1) : -1;
    if (end < 0) { pos = from; return ""; }
    pos = from + end + 1; return Encoding.UTF8.GetString(b, 0, end + 1);
  }
  // 'section: links' of a Synergy server config. Everything else is ignored.
  public static List<LinkDef> ParseLinks(string text) {
    var o = new List<LinkDef>(); bool inside = false; string from = "";
    foreach (string line in Regex.Split(text ?? "", "\r?\n")) {
      string l = line.Trim(); Match m;
      if (Regex.IsMatch(l, @"^section:\s*links$", CI)) { inside = true; continue; }
      if (!inside) continue;
      if (Eq(l, "end")) { inside = false; continue; }
      if ((m = Regex.Match(l, @"^([^\s=:]+):$", CI)).Success) { from = m.Groups[1].Value; continue; }
      if (from != "" && (m = Regex.Match(l, @"^(left|right|up|down)(\([^)]*\))?\s*=\s*([^\s(]+)", CI)).Success) o.Add(new LinkDef { From = from, Dir = m.Groups[1].Value.ToLowerInvariant(), To = m.Groups[3].Value });
    }
    return o;
  }
  // Where the other screen is next to `me`: Dir = the edge of `me` that leads to it. null if no link.
  public static Lay LayoutOf(IEnumerable<LinkDef> links, string me) {
    foreach (var l in links) if (Eq(l.From, me)) return new Lay { Other = l.To, Dir = l.Dir };
    foreach (var l in links) if (Eq(l.To, me) && Opp.TryGetValue(l.Dir, out var d)) return new Lay { Other = l.From, Dir = d };
    return null;
  }
  // DeskGlide's own layout, stored as { "<PC name>": "<side of the other PC it is on>" } and the same on both PCs.
  // "*at" (6.0.0; older versions skip it): how far along that side, for the picture on Home. The whole edge crosses either way.
  public static Lay LayoutStored(Dictionary<string, string> layout, string me, string peer) {
    if (layout == null || !Has(peer)) return null;
    double at = double.TryParse(layout.GetValueOrDefault("*at"), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? Along(v) : 0;
    if (layout.TryGetValue(peer, out var d) && Opp.ContainsKey(d ?? "")) return new Lay { Other = peer, Dir = d, At = at };
    if (layout.TryGetValue(me ?? "", out d) && Opp.TryGetValue(d ?? "", out var o)) return new Lay { Other = peer, Dir = o, At = -at };
    return null;
  }
  // A position along a side: the screens keep touching, and nearly level is level.
  static double Along(double v) { return double.IsNaN(v) || Math.Abs(v) < 0.08 ? 0 : Math.Round(Math.Clamp(v, -0.75, 0.75), 2); }
  // Where the other PC's screen lands when it is let go dx, dy from the middle of this one; both screens are w by h.
  public static Lay Drop(double dx, double dy, double w, double h) {
    dx /= w; dy /= h;
    return Math.Abs(dx) >= Math.Abs(dy) ? new Lay { Dir = dx < 0 ? "left" : "right", At = Along(dy) } : new Lay { Dir = dy < 0 ? "up" : "down", At = Along(dx) };
  }
  // The edges between the keyboard PC (server) and the other one, from DeskGlide's layout, in Synergy's 'links' format.
  public static string EdgeLinks(string server, string client, string dir) {
    return "section: links\n\t" + server + ":\n\t\t" + dir + " = " + client + "\n\t" + client + ":\n\t\t" + Opp[dir] + " = " + server + "\nend\n";
  }

  // ---------- small texts and parsing ----------
  public static string InputName(int v) {
    switch (v) { case 0: return "not learned yet"; case 15: return "DisplayPort"; case 16: return "DisplayPort 2"; case 17: return "HDMI 1"; case 18: return "HDMI 2"; default: return "input " + v; }
  }
  // An address typed by the user: IPv4 or a computer name, trimmed. "" clears it, null = not an address.
  public static string ParseAddress(string text) {
    string t = Regex.Replace(text ?? "", @"\(.*\)", "").Trim();   // "100.101.5.7 (Tailscale)" as copied from the other PC
    if (t == "") return "";
    if (Regex.IsMatch(t, @"^[\d.]+$")) return Regex.IsMatch(t, @"^\d{1,3}(\.\d{1,3}){3}$") && IPAddress.TryParse(t, out _) ? t : null;
    if (t.Length <= 253 && Regex.IsMatch(t, @"^[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*$", CI)) return t;
    return null;
  }
  // Friendly name of a network adapter, or null to leave it out (virtual adapters nobody pairs over)
  public static string AdapterLabel(string name, string desc, string type) {
    string all = name + " " + desc;
    if (Regex.IsMatch(all, "Tailscale", CI)) return "Tailscale";
    if (Regex.IsMatch(all, "ZeroTier", CI)) return "ZeroTier";
    if (Eq(type, "Loopback") || Regex.IsMatch(all, "VirtualBox|Hyper-V|VMware|WSL|vEthernet|Virtual|Loopback|Bluetooth|Npcap", CI)) return null;
    if (Eq(type, "Wireless80211")) return "Wi-Fi";
    if (Regex.IsMatch(type ?? "", "Ethernet", CI)) return "Ethernet";
    return name;
  }
  public static List<string> MyAddresses() {   // "192.168.1.20 (Wi-Fi)" for each usable adapter
    var o = new List<string>();
    foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()) {
      if (ni.OperationalStatus != OperationalStatus.Up) continue;
      string label = AdapterLabel(ni.Name, ni.Description, ni.NetworkInterfaceType.ToString()); if (label == null) continue;
      foreach (var u in ni.GetIPProperties().UnicastAddresses) if (u.Address.AddressFamily == AddressFamily.InterNetwork) o.Add(u.Address + " (" + label + ")");
    }
    return o;
  }
  // Sizes as 5.x showed them, in the user's number format
  public static string SizeText(long b) {
    if (b >= 1L << 30) return string.Format(CultureInfo.CurrentCulture, "{0:0.0} GB", b / (double)(1L << 30));
    if (b >= 1L << 20) return string.Format(CultureInfo.CurrentCulture, "{0:0.0} MB", b / (double)(1L << 20));
    return string.Format(CultureInfo.CurrentCulture, "{0:0} KB", Math.Ceiling(b / 1024.0));
  }
  public static FileOffer FileOffer(string id, string[] paths, long bytes, long newest = 0) {
    return new FileOffer { Id = id, N = paths.Length, B = bytes, W = newest, Names = paths.Take(3).Select(p => Path.GetFileName(p.TrimEnd('\\'))).Select(n => n.Length > 60 ? n.Substring(0, 60) : n).ToArray() };
  }
  // What identifies an offer across restarts and re-offers (its id is new each time): how many, total bytes, newest write
  // time (0 from 5.x: then names and sizes only) and the names it carries. '|' can't be in a file name.
  public static string OfferSig(FileOffer o) { return o.N + "|" + o.B + "|" + o.W + "|" + string.Join("|", o.Names); }
  // The offer was fetched before and what was saved then is all still there, adding up to the same bytes: paste that, don't
  // fetch it again. A file changed on the other PC (another size or write time) is a new signature, so it is fetched.
  public static bool AlreadyFetched(Config c, FileOffer o) {
    if (o == null || c.FetchedSig == "" || c.FetchedSig != OfferSig(o) || c.FetchedPaths.Count == 0) return false;
    if (!c.FetchedPaths.All(p => File.Exists(p) || Directory.Exists(p))) return false;
    try { return Files.Measure(c.FetchedPaths.ToArray(), long.MaxValue) == o.B; } catch { return false; }
  }
  // Dragging files across the edge (DeskGlide 6, 'drag' in cx; App/Drag.cs). Out: this PC catches a file drag at its edge
  // and offers the files with 'dr' = that offer's id: never toward a 5.x PC, nor one whose admin service receives the input
  // (its app can't hold the button). In: a drag from the other PC needs this app's own Link (not the service's).
  public static bool DragOut(Config c, AppState s) { return c.Files && c.Link && s.PeerCx.Contains("drag") && (!c.PeerAdmin || s.PeerCx.Contains("adrag")); }   // to a PC with admin control only if its app can take part
  public static bool DragIn(Config c, AppState s) { return c.Files && c.Link && s.PeerCx.Contains("drag") && (!SvcOn(s.Svc) || s.PeerCx.Contains("adrag")); }
  // Start the drag here: control just came here with the button still held there, 'dr' names the offer, within the limit, once per offer
  public static bool StartDrag(string peerDrag, FileOffer o, string done, bool controlled, bool leftUp, long limit) {
    return controlled && !leftUp && peerDrag != "" && peerDrag != done && o != null && o.Id == peerDrag && o.B <= limit;
  }
  // The button was let go over a drop target here: "drop" the files are here; "wait" they will be within cap seconds at the
  // rate so far (got bytes in secs, left to come; the file list not in yet: a moment); "later" they won't, so no drop and
  // Ctrl+V when they're done; "none" the transfer failed
  public static string DragWait(bool ready, bool failed, long got, long left, double secs, double cap) {
    if (ready) return "drop";
    if (failed) return "none";
    if (got <= 0) return secs < 2 ? "wait" : "later";
    return left / (got / Math.Max(secs, 0.1)) <= cap ? "wait" : "later";
  }
  public static string OfferText(FileOffer o) {   // "report.pdf", "3 items: a, b, c", with the size
    if (o == null) return "";
    string what = o.N == 1 ? o.Names.FirstOrDefault() : o.N + " items: " + string.Join(", ", o.Names) + (o.N > o.Names.Length ? ", ..." : "");
    return what + " (" + SizeText(o.B) + ")";
  }

  // ---------- hotkeys ----------
  // "Ctrl+Alt+Right" -> RegisterHotKey values, or null. At least one modifier; keys: arrows, A-Z, 0-9, F1-F24, Pause, ScrollLock.
  public static Hotkey ParseHotkey(string text) {
    var parts = Regex.Replace(text ?? "", @"\s", "").Split('+').Where(p => p != "").ToArray();
    if (parts.Length < 2) return null;
    uint mods = 0; var names = new List<string>();
    foreach (string p in parts.Take(parts.Length - 1)) {
      uint m; string n;
      if (Regex.IsMatch(p, "^(ctrl|control)$", CI)) { m = 2; n = "Ctrl"; }
      else if (Regex.IsMatch(p, "^alt$", CI)) { m = 1; n = "Alt"; }
      else if (Regex.IsMatch(p, "^shift$", CI)) { m = 4; n = "Shift"; }
      else if (Regex.IsMatch(p, "^win$", CI)) { m = 8; n = "Win"; }
      else return null;
      if ((mods & m) != 0) return null;
      mods |= m; names.Add(n);
    }
    string k = parts[^1]; uint vk; string kn; Match f;
    if (Regex.IsMatch(k, "^(left|right|up|down)$", CI)) { kn = char.ToUpperInvariant(k[0]) + k.Substring(1).ToLowerInvariant(); vk = kn switch { "Left" => 0x25u, "Up" => 0x26u, "Right" => 0x27u, _ => 0x28u }; }
    else if (Regex.IsMatch(k, "^[a-z0-9]$", CI)) { kn = k.ToUpperInvariant(); vk = kn[0]; }
    else if ((f = Regex.Match(k, @"^f([1-9]|1\d|2[0-4])$", CI)).Success) { kn = k.ToUpperInvariant(); vk = 0x6Fu + uint.Parse(f.Groups[1].Value); }
    else if (Regex.IsMatch(k, "^(pause|break)$", CI)) { kn = "Pause"; vk = 0x13; }
    else if (Regex.IsMatch(k, "^scrolllock$", CI)) { kn = "ScrollLock"; vk = 0x91; }
    else return null;
    names.Add(kn);
    return new Hotkey { Text = string.Join("+", names), Mods = mods, Vk = vk };
  }

  // ---------- monitors ----------
  // The other PC's input on monitor `id`: what it learned for that monitor, else its one input (DeskGlide 3, or a monitor it doesn't see)
  public static int PeerInputOf(Dictionary<string, int> peerInputs, int peerInput, string id) {
    return peerInputs != null && peerInputs.TryGetValue(id ?? "", out int v) && v != 0 ? v : peerInput;
  }
  // Keep the other PC's inputs (i, mi of its state) in the config, so after a restart here the monitor can switch to it
  // before its DeskGlide talks again (its sign-in screen sends nothing). An empty report never replaces a known one.
  // True when the config changed.
  public static bool LearnPeerInputs(Config cfg, JsonObject m) {
    int i = Ps.Int(m["i"]); var mi = Ps.IntMap(m["mi"]);
    if (i == 0 && mi.Count == 0) return false;
    if (i == cfg.PeerIn && mi.Count == cfg.PeerInputs.Count && mi.All(kv => cfg.PeerInputs.TryGetValue(kv.Key, out int v) && v == kv.Value)) return false;
    cfg.PeerIn = i; cfg.PeerInputs = mi; return true;
  }
  // The monitors to switch to the other PC, each with the input to switch to; skips unchecked monitors and unknown inputs. Once the
  // other PC named an input for one of these monitors, the ones it didn't name are only this PC's: switched, they would show nothing.
  public static List<PlanItem> SwitchPlan(IEnumerable<MonInfo> mons, IEnumerable<string> off, Dictionary<string, int> peerInputs, int peerInput) {
    var o = new List<PlanItem>(); bool named = mons.Any(m => peerInputs.ContainsKey(m.Id));
    foreach (var m in mons) {
      if (off.Any(x => Eq(x, m.Id)) || (named && !peerInputs.ContainsKey(m.Id))) continue;
      int to = PeerInputOf(peerInputs, peerInput, m.Id);
      if (to != 0) o.Add(new PlanItem { Id = m.Id, To = to, Path = m.Path, Name = m.Name });
    }
    return o;
  }

  public static bool ClockBack(DateTime last, DateTime now) { return now.AddSeconds(2) < last; }   // last: MinValue at first
  // The installer's button: what this version does to the one on the PC (null: none)
  public static string InstallVerb(string installed, string version) {
    if (!Version.TryParse(installed, out var had)) return "Install";
    int c = Version.Parse(version).CompareTo(had); return c > 0 ? "Update" : c == 0 ? "Reinstall" : "Install";
  }

  // ---------- diagnostics ----------
  // The settings, without the pairing keys: for Copy diagnostics and the log sent to the other PC
  // Replay guard for the other PC's state messages: its timestamp must grow, across restarts of DeskGlide too (Config.PeerT). After 30 s of
  // silence, and only if the last one was from the future (that PC's clock was ahead and has been set right), one near this PC's
  // time is fine as well. A recorded message is always older than the last one.
  public static bool Fresh(long t, long last, bool quiet, long now) { return t > last || (quiet && last > now + 60000 && Math.Abs(now - t) < 600000); }
  public static bool PcName(string n) { return System.Text.RegularExpressions.Regex.IsMatch(n ?? "", @"^[\w.-]{1,63}\z"); }
  public static string SafeSettings(Config c) { var o = c.Json(); foreach (string s in new[] { "key", "adminKey", "fetchedPaths", "fetchedSig" }) o.Remove(s); return o.ToJsonString(); }
  // The last max bytes of a text file, from its first whole line; null if it can't be read (missing, or no permission)
  public static string Tail(string path, int max) {
    try {
      using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
      long from = Math.Max(0, fs.Length - max); fs.Position = from;
      var b = new byte[fs.Length - from]; int n = fs.ReadAtLeast(b, b.Length, false);
      string t = Encoding.UTF8.GetString(b, 0, n);
      if (from > 0) { int nl = t.IndexOf('\n'); t = "[the first " + SizeText(from) + " left out]\r\n" + t.Substring(nl + 1); }
      return t;
    } catch { return null; }
  }

  // ---------- the state message (control channel) ----------
  // h is for DeskGlide 2 peers (it had a per-PC headphones flag); ly is DeskGlide's layout; l is Synergy's, from the server
  // DeskGlide 4 adds ver, sn (screen name), kh (the PC the keyboard and mouse are plugged into),
  // mi (this PC's input on each monitor), mo (monitors that don't follow the mouse) and hk/ha (a hotkey press, for 10 s:
  // its time and the PC it showed), fo (files copied here: { id; n = how many; b = bytes; names }), mc (microphone mode) and
  // vc (VB-Cable is installed here). DeskGlide 5 adds lk (DeskGlide Link on), ls (lock both PCs together) and co (text or a
  // picture copied here: { id; k = 'text' or 'png'; b = bytes }). DeskGlide 5.2 adds as (admin control: this PC's service
  // receives the keyboard and mouse) and, in their own messages, adm (pairing that service: offer, answer, done). 5.3 adds,
  // in their own messages, rv (connect out to here for a transfer); 5.3.3 adds oc (VB-Cable is this PC's default speaker).
  // DeskGlide 6 adds cx (what this PC can do beyond 5.3, by name: 'log' = sends its log on the file port, request "log:")
  // and w in fo (the files' newest write time), and mac (this PC's MAC on the adapter toward the other PC, for Wake-on-LAN).
  // With 'drag' in cx, dr: a file drag caught at the edge here, the id of the offer in fo (App/Drag.cs).
  // With 'adrag', for a PC controlled through its admin service: dh, that drag's pointer is on the other PC now, the button held;
  // dw, the drag a PC has its window ready for, so the button can be pressed there.
  // 'share' (sh, shx: Share a window) was in early 6.0 test builds only and is gone; a peer still sending them is ignored.
  // With 'alert' in cx, al: an app here wants attention ({ t; a = the app's name }, for 15 s). With 'media', mk: a media key for
  // the other PC ({ t; c }, for 5 s). sy: the mouse is kept on one PC (from the keyboard PC). All in App/Alerts.cs.
  // With 'now', wp: the control center is open here, so the other PC sends np, what plays there ({ t; a; p; i = the cover's id, to
  // ask for on the file port as "art:<id>" }). App/Media.cs.
  // ui: seconds since this PC was last used. lw: the monitor's brightness and volume before they were first changed here ({ bright; volume }).
  // With 'rich', a clipboard offer (co) can be of kind "rich": text with its formatting (App/Sharing.cs).
  // The other PC uses an ability only if its cx names it.
  public static readonly string[] Caps = { "log", "resume", "opus", "drag", "enc", "alert", "media", "now", "rich", "adrag" };
  public static string StateJson(Config cfg, AppState s, string me) {
    return new JsonObject {
      ["n"] = me, ["t"] = s.T, ["s"] = s.Server, ["sa"] = s.Active == "me", ["i"] = MyInput(cfg), ["h"] = Eq(cfg.Hp, me),
      ["m"] = cfg.Monitor, ["am"] = cfg.Audio, ["p"] = cfg.Paused, ["st"] = cfg.SyncAt, ["hp"] = cfg.Hp, ["v"] = cfg.Vol, ["ly"] = Ps.Obj(cfg.Layout),
      ["l"] = Ps.Arr(s.Server ? s.Links.Select(l => l.From + " " + l.Dir + " " + l.To) : new string[0]),
      ["ver"] = Proto, ["sn"] = s.Screen, ["kh"] = cfg.KmHost, ["mi"] = Ps.Obj(cfg.Inputs), ["mo"] = Ps.Arr(cfg.MonOff),
      ["hk"] = Ps.NowMs - s.Hk < 10000 ? s.Hk : 0, ["ha"] = s.HkTo,
      ["fo"] = cfg.Files ? s.Offer?.Json() : null, ["mc"] = cfg.Mic, ["vc"] = s.Cable >= 0,
      ["lk"] = cfg.Link, ["ls"] = cfg.LockSync, ["co"] = s.ClipOffer?.Json(), ["as"] = SvcOn(s.Svc), ["oc"] = s.OutCable,
      ["cx"] = Ps.Arr(Caps), ["mac"] = s.MyMac, ["dr"] = cfg.Files && s.DragOut != "" ? s.DragOut : null,
      ["al"] = cfg.Alerts && s.AlertOut != null && Ps.NowMs - s.AlertOut.T < 15000 ? s.AlertOut.Json() : null,
      ["mk"] = s.MediaOut != null && Ps.NowMs - s.MediaOut.T < 5000 ? s.MediaOut.Json() : null, ["sy"] = s.Stay,
      ["dh"] = s.DragOut != "" && s.DragHanded, ["dw"] = s.DragReady != "" ? s.DragReady : null, ["ui"] = s.Idle, ["lw"] = cfg.LookWas.Count > 0 ? Ps.Obj(cfg.LookWas) : null, ["wp"] = s.Panel, ["np"] = DateTime.UtcNow < s.PeerWants ? s.MyNow?.Json() : null
    }.ToJsonString();
  }
  public static int MyInput(Config cfg) { return cfg.InputOverride != 0 ? cfg.InputOverride : cfg.Input; }
  // Newest settings win on both PCs. True if the message's settings were taken.
  public static bool MergeSettings(Config cfg, JsonObject m) {
    bool took = false;
    if (Ps.Bool(m["ly"]) && cfg.Layout == null && Ps.StrMap(m["ly"]) is { } first) { cfg.Layout = first; took = true; }   // the first layout either PC sets
    if (Ps.Bool(m["kh"]) && cfg.KmHost == "") { cfg.KmHost = Ps.Str(m["kh"]); took = true; }   // same for the keyboard PC (the Synergy server's guess)
    if (Ps.Long(m["st"]) <= cfg.SyncAt) return took;
    cfg.Monitor = Ps.Bool(m["m"]); cfg.Audio = Ps.Str(m["am"]); cfg.Paused = Ps.Bool(m["p"]); cfg.SyncAt = Ps.Long(m["st"]);
    if (m["hp"] != null) cfg.Hp = Ps.Str(m["hp"]);   // a DeskGlide 2 peer doesn't send it: keep ours, never clear it
    if (m["v"] != null) cfg.Vol = Ps.Int(m["v"]);
    if (Ps.Bool(m["ly"])) cfg.Layout = Ps.StrMap(m["ly"]) ?? cfg.Layout;
    if (Ps.Bool(m["kh"])) cfg.KmHost = Ps.Str(m["kh"]);     // DeskGlide 4 settings: a DeskGlide 3 peer doesn't send them, keep ours
    if (m["mo"] != null) cfg.MonOff = Ps.StrList(m["mo"]);
    if (Ps.Bool(m["mc"])) cfg.Mic = Ps.Str(m["mc"]);
    if (m["lk"] != null) cfg.Link = Ps.Bool(m["lk"]);       // DeskGlide 5: keyboard and mouse sharing, and locking both PCs together
    if (m["ls"] != null) cfg.LockSync = Ps.Bool(m["ls"]);
    return true;
  }

  // ---------- GitHub releases (auto-update) ----------
  // The release asset whose name matches `pattern`, e.g. "DeskGlide-*.zip"
  public static JsonObject PickAsset(JsonNode release, string pattern) {
    return (release?["assets"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(a => Ps.Like(Ps.Str(a["name"]), pattern));
  }
  // GitHub's asset digest 'sha256:<hex>' -> lowercase hex, or null
  public static string ParseDigest(string d) {
    var m = Regex.Match(d ?? "", "^sha256:([0-9a-fA-F]{64})$", CI); return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
  }
  // A release tag ("v4.1") if it is newer than `current`, else null
  public static string NewerVersion(string tag, string current) {
    string t = Regex.Replace(tag ?? "", "^[vV]", "");
    return Version.TryParse(t, out var v) && Version.TryParse(current, out var c) && v > c ? t : null;
  }

  // ---------- sound and microphone ----------
  // VB-Cable as a PC's default speaker (its installer may set that): that PC's sound goes nowhere, and the microphone played
  // into CABLE Input there comes back as its sound. Said before anything else on the Sound page, for this PC or the other.
  public static string OutWarning(bool here, string name, bool there, string peer, string audio) {
    if (Eq(audio, "off")) return "";
    if (here) return "Windows plays this PC's sound into " + name + ", so nobody hears it. Set your real speakers as the default in Sound settings (Win+R, mmsys.cpl, Playback). CABLE Input is only for the microphone.";
    if (there) return peer + " plays its sound into VB-Cable (CABLE Input is its default speaker), so you hear nothing from it. On " + peer + ", set the real speakers as the default in Sound settings (Win+R, mmsys.cpl, Playback).";
    return "";
  }
  // Why sound is or isn't playing, in plain words.
  public static string AudioStatus(string me, Config cfg, bool paired, bool online, string active, int peerVer = 4) {
    string peer = cfg.Peer;
    if (!paired) return "Off: pair with your other PC first.";
    if (cfg.Paused) return "Off while DeskGlide is paused.";
    if (Eq(cfg.Audio, "off")) return "Off. Choose Follow mouse or Hear both to hear the other PC.";
    bool here = Eq(cfg.Hp, me), there = Has(cfg.Hp) && Eq(cfg.Hp, peer);
    if (!here && !there) return "Off: choose which PC your headphones are plugged into.";
    if (!online) return "Off: waiting for " + peer + " to connect.";
    if (peerVer < 4) return "Off: update DeskGlide on " + peer + ". Sound is encrypted now, and DeskGlide 3 can't decrypt it.";
    if (here) {
      if (Eq(cfg.Audio, "both")) return "You hear this PC and " + peer + " together.";
      if (active == "peer") return "You hear " + peer + ". This PC's apps are muted until the mouse comes back.";
      return "You hear this PC. " + peer + " plays when the mouse moves to it.";
    }
    if (Eq(cfg.Audio, "both")) return "This PC's sound plays in the headphones on " + peer + ".";
    return "This PC's sound plays in the headphones on " + peer + " while the mouse is here.";
  }
  // What this PC's audio threads do: Send and Recv are 0, Dg.Sound or Dg.Mic; Dev is the waveOut device to play into (-1 = default).
  // The headphones PC receives the other PC's sound and sends its microphone; the other PC sends sound and plays the mic into VB-Cable.
  public static AudioMode AudioModes(string me, Config cfg, bool online, string active, int peerVer, bool peerCable, int cable) {
    bool here = Eq(cfg.Hp, me), there = Has(cfg.Hp) && Eq(cfg.Hp, cfg.Peer);
    bool sound = online && !Eq(cfg.Audio, "off") && !cfg.Paused && peerVer >= 4;   // sound is encrypted since DeskGlide 4
    bool mic = online && !Eq(cfg.Mic, "off") && !cfg.Paused && peerVer >= 4;
    var o = new AudioMode();
    if (here) {
      if (sound) o.Recv = Dg.Sound;
      if (mic && peerCable && (Eq(cfg.Mic, "always") || active == "peer")) o.Send = Dg.Mic;   // follow: only while the other PC has the mouse
    } else if (there) {
      if (sound) o.Send = Dg.Sound;
      if (mic && cable >= 0) { o.Recv = Dg.Mic; o.Dev = cable; }
    }
    return o;
  }
  // Why the microphone is or isn't shared, in plain words.
  public static string MicStatus(string me, Config cfg, bool paired, bool online, string active, int peerVer, bool peerCable, int cable) {
    string peer = cfg.Peer;
    if (!paired) return "Off: pair with your other PC first.";
    if (Eq(cfg.Mic, "off")) return "Off. Choose Follow mouse or Always to use your headset microphone on both PCs.";
    if (cfg.Paused) return "Off while DeskGlide is paused.";
    bool here = Eq(cfg.Hp, me), there = Has(cfg.Hp) && Eq(cfg.Hp, peer);
    if (!here && !there) return "Off: choose which PC your headphones are plugged into (Sound page). The microphone comes from that PC.";
    if (there && cable < 0) return "Off: install VB-Audio Virtual Cable on this PC to use the microphone of " + peer + " here.";
    if (!online) return "Off: waiting for " + peer + " to connect.";
    if (peerVer < 4) return "Off: update DeskGlide on " + peer + " to share the microphone.";
    if (here && !peerCable) return "Off: install VB-Audio Virtual Cable on " + peer + ". DeskGlide plays your microphone into it there.";
    if (here) return Eq(cfg.Mic, "always") || active == "peer" ? "Your microphone goes to " + peer + ". Apps there use CABLE Output as their microphone." : "Your microphone stays here. It goes to " + peer + " while the mouse is there.";
    return "The microphone of " + peer + " plays into CABLE Input here. In your apps, choose CABLE Output as the microphone" + (Eq(cfg.Mic, "follow") ? ". It is live while the mouse is here" : "") + ".";
  }

  // ---------- keyboard and mouse (DeskGlide Link) and admin control ----------
  // DeskGlide Link's state in plain words. l: the engine (or null), synergy: Synergy runs on this PC.
  public static string LinkStatus(string me, Config cfg, bool paired, bool online, int peerVer, Link l, bool synergy, SvcStatus svc = null) {
    string peer = Has(cfg.Peer) ? cfg.Peer : "the other PC";
    if (!cfg.Link) return "Off. Another app shares the keyboard and mouse, and DeskGlide follows its log.";
    if (!paired) return "Pair with your other PC first.";
    if (!Has(cfg.KmHost)) return "Choose the PC your keyboard and mouse are plugged into.";
    if (synergy) return "Another keyboard and mouse sharing app is running on this PC. Quit it (and its service), so only DeskGlide moves the mouse.";
    if (SvcOn(svc)) {   // admin control: the service receives here, not this app
      if (Eq(cfg.KmHost, me)) return "Admin control is on, so DeskGlide's service holds this PC's keyboard and mouse port. Turn admin control off to share this PC's keyboard and mouse.";
      if (svc["up"] != "1") return "Admin control: on (service). Waiting for " + peer + "...";
      if (svc["controlled"] == "1") return "The keyboard and mouse of " + peer + " are on this PC, admin windows, UAC prompts and the lock screen included.";
      return "Connected. The keyboard and mouse of " + peer + " come here when its pointer crosses the edge, admin windows and the lock screen included.";
    }
    if (online && peerVer < 5) return "Update DeskGlide on " + peer + " to share the keyboard and mouse.";
    if (l == null) return "Starting...";
    if (Has(l.VersionMsg)) return l.VersionMsg;
    if (!l.Up) return "Waiting for " + peer + "...";
    if (l.Controlled && l.Uipi) return "An admin window is in front on this PC. Windows doesn't let " + peer + " type into it: use this PC's own keyboard there, or click another window.";
    if (Has(l.InjectError)) return l.InjectError;
    string panic = Has(cfg.PanicKey) ? ", or press " + cfg.PanicKey : "";
    if (Eq(cfg.KmHost, me)) return l.Active ? "Your keyboard and mouse are on " + peer + ". Move back across the edge" + panic + "." : "Connected. Move the mouse off the screen edge toward " + peer + " to use it.";
    if (l.Controlled) return "The keyboard and mouse of " + peer + " are on this PC.";
    return "Connected. The keyboard and mouse of " + peer + " come here when its pointer crosses the edge.";
  }
  // "ok enabled=1 paired=1 ..." -> its values, or null
  public static SvcStatus SvcState(string line) {
    if (line == null || !line.StartsWith("ok ", StringComparison.OrdinalIgnoreCase)) return null;
    var h = new SvcStatus();
    foreach (string kv in line.Substring(3).Split(' ')) { var p = kv.Split('=', 2); if (p[0] != "") h[p[0]] = p.Length > 1 ? p[1] : null; }
    return h;
  }
  public static bool SvcOn(SvcStatus svc) { return svc != null && svc["enabled"] == "1" && svc["paired"] == "1"; }
  // Admin control (the service) in plain words. busy/want: its elevated setup is open; on the keyboard PC it describes
  // the other PC's service instead.
  public static string AdminStatus(string me, Config cfg, SvcStatus svc, bool installed, bool busy, bool want, bool hasKey) {
    string peer = Has(cfg.Peer) ? cfg.Peer : "the other PC";
    if (busy) return want ? "Finish in the admin window that Windows opened: check that " + peer + " shows the same number." : "Finish in the admin window that Windows opened.";
    if (Eq(cfg.KmHost, me) && !SvcOn(svc)) {
      if (cfg.PeerAdmin && hasKey) return "On at " + peer + ": its admin windows, UAC prompts and lock screen work from here. Ctrl+Alt+End there = Ctrl+Alt+Del.";
      if (cfg.PeerAdmin) return "On at " + peer + ", but not paired with this PC. Turn it off and on again in DeskGlide on " + peer + ".";
      return "Turn this on in DeskGlide on " + peer + ", the PC being controlled.";
    }
    if (SvcOn(svc)) return "On (service). Ctrl+Alt+Del: " + (svc["sas"] == "1" ? "press Ctrl+Alt+End on " + peer : "not allowed") + ".";
    if (svc != null) return "DeskGlide's service runs here but isn't paired. Turn this off and on again.";
    if (installed) return "DeskGlide's service is installed but doesn't answer. Turn this off and on again.";
    return "Off. Turning it on installs a small Windows service; Windows asks for permission once.";
  }
  // The text the admin control switch asks to confirm before Windows' prompt
  public static string AdminSetupText(bool on, string peer) {
    if (on) return "Windows keeps normal apps, DeskGlide included, out of admin windows, UAC prompts, the lock and sign-in screen and Ctrl+Alt+Del. To let " + peer + " control those on this PC, DeskGlide installs a small Windows service in C:\\Program Files\\DeskGlide that receives the keyboard and mouse here.\n\nThe service has its own key, which programs running on this PC can't read, so they can't use it to click Yes on an admin prompt.\n\nWindows asks for permission next. In the admin window that opens, check that " + peer + " shows the same number, then type y.";
    return "Turn admin control off? " + peer + " then can't use this PC's admin windows, UAC prompts and lock screen. The service and its key are removed; Windows asks for permission.";
  }
  // The connection in one word: round trip and its jitter (ms), packet loss (%)
  public static string LinkQuality(double rtt, double jitter, double loss) {
    if (rtt >= 80 || jitter >= 30 || loss >= 5) return "Poor";
    if (rtt >= 20 || jitter >= 10 || loss >= 1) return "Fair";
    return "Good";
  }
  // Wi-Fi power saving from 'powercfg /q' (no admin): the current AC and DC values, in that order; 0 = Maximum Performance
  public static bool PowerSaveOn(string text, bool onAC) {
    var v = Regex.Matches(text ?? "", "0x([0-9a-fA-F]{8})").Select(m => Convert.ToInt32(m.Groups[1].Value, 16)).ToArray();
    return v.Length >= 2 && v[onAC ? 0 : 1] > 0;
  }
}
