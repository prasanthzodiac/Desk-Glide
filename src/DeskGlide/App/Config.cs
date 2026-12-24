using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DeskGlide;

// The settings in %APPDATA%\DeskGlide\config.json, exactly as DeskGlide 5.x keeps them: same property names (a field's name
// with its first letter lowercased), same value shapes and defaults, the pairing keys DPAPI-protected. Properties this
// version doesn't know are written back untouched (5.x loaded every property and wrote them all back).
public class Config {
  public string Peer = "", Key = "", PeerAddress = "";
  public int Input, InputOverride;
  public bool Monitor = true;
  public string Audio = "follow", Hp = "";
  public int Vol = 100;
  public bool Paused;
  public long SyncAt;
  public string SynergyLog = "", ScreenName = "", OnSwitch = "";
  public Dictionary<string, string> Layout;   // { "<PC name>": "<side of the other PC it is on>", "*at": "<how far along it>" }, the same on both PCs; null = none
  public string KmHost = "";
  public Dictionary<string, int> Inputs = Ps.Map();   // this PC's input on each monitor
  public List<string> MonOff = new();                 // monitors that don't follow the mouse
  public bool Detach;
  public string HotkeyPeer = "Ctrl+Alt+Right", HotkeyMe = "Ctrl+Alt+Left";
  public bool Files = true;
  public int FileLimitMB = 2048;
  public string Mic = "off";
  public long UpdateAt;
  public bool Link;   // Load: on for new installs
  public int LinkSpeed = 100;
  public bool Game, LockSync;
  public string PanicKey = "Ctrl+Alt+Pause";
  public bool DualPath = true;   // Ethernet + Wi-Fi both
  public string AdminKey = "";   // the other PC's admin control service, when this PC controls it
  public bool PeerAdmin;
  public int PeerIn;
  public Dictionary<string, int> PeerInputs = Ps.Map();
  public string FetchedSig = "";                      // DeskGlide 6: the last file offer fetched (Rules.OfferSig) and where it was saved, so
  public List<string> FetchedPaths = new();           // a restart or the same offer again pastes those instead of fetching them again
  public bool HpAuto = true;                          // DeskGlide 6: headphones plugged in here take "Headphones are plugged into" (this PC only, not synced)
  public string PeerMac = "";                        // DeskGlide 6: the other PC's MAC address, for Wake-on-LAN
  public bool Wake = true;                            // wake the other PC when the user reaches for it while it sleeps
  public bool Alerts = true;                          // DeskGlide 6: an app on the PC you can't see wants attention (this PC only, not synced)
  public string HotkeyStay = "Ctrl+Alt+Down", HotkeyMedia = "Ctrl+Alt+Up", HotkeyPanel = "Ctrl+Alt+D";   // keep the mouse on one PC; play or pause the other PC; the control center
  public bool KeepAwake = true;                       // DeskGlide 6: this PC stays awake while the other one is used (this PC only, not synced)
  public Dictionary<string, int> Look = Ps.Map(), LookWas = Ps.Map();   // the monitor's "bright" and "volume" (percent) while this PC is on it, empty = left alone; how they were before the first change here
  public long PeerT;                                  // DeskGlide 6: the newest timestamp seen from the other PC (Rules.Fresh)
  public bool PeerEnc;                                // the other PC reads encrypted state messages ('enc' in cx)
  public int Agreed;                                  // the AppCore.Policy this user agreed to (this PC only)
  public bool SetupDone;                              // the setup guide was finished or skipped here
  public bool WasBad { get; private set; }            // Load couldn't read the file: it is now config.json.bad, these are the defaults (a property: not saved)
  public JsonObject Extra = new();   // unknown properties, kept as they were

  static readonly FieldInfo[] Props = Array.FindAll(typeof(Config).GetFields(), f => f.Name != nameof(Extra));
  static string JsonName(FieldInfo f) { return char.ToLowerInvariant(f.Name[0]) + f.Name.Substring(1); }
  static FieldInfo Find(string json) { return Array.Find(Props, f => JsonName(f).Equals(json, StringComparison.OrdinalIgnoreCase)); }   // PowerShell's hashtable: any case

  public static Config Load(string path, string name) {
    var c = new Config { Link = !File.Exists(path) };
    JsonNode headphones = null; bool hadHeadphones = false;
    if (File.Exists(path)) {
      JsonObject o = null; try { o = JsonNode.Parse(File.ReadAllText(path)) as JsonObject; _ = o?.Count; } catch (Exception e) when (e is JsonException or ArgumentException) { o = null; }   // Count: the same name twice shows only now
      if (o == null) { File.Move(path, path + ".bad", true); return new Config { Link = true, WasBad = true }; }   // damaged (a power cut, an edit): start, don't crash at every start
      foreach (var kv in o) {
        var f = Find(kv.Key);
        if (f != null) f.SetValue(c, f.Name == nameof(DualPath) && kv.Value == null ? true : From(f.FieldType, kv.Value));   // dualPath: null counts as on ($C.dualPath -ne $false)
        else if (kv.Key.Equals("headphones", StringComparison.OrdinalIgnoreCase)) { hadHeadphones = true; headphones = kv.Value; }
        else c.Extra[kv.Key] = kv.Value?.DeepClone();
      }
    }
    if (hadHeadphones && Ps.Bool(headphones) && c.Hp == "") { c.Hp = name; c.SyncAt = Ps.NowMs; }   // DeskGlide 2 had a per-PC flag; now it's one shared value: the name of the PC with the headphones (newest, so the other PC takes it instead of clearing it)
    c.Key = Unprotect(c.Key);              // DeskGlide 3 stored it in plain text: the next Save protects it
    c.AdminKey = Unprotect(c.AdminKey);
    if (c.Key == "") c.Peer = "";          // no readable key (copied from another user or PC): pair again
    return c;
  }
  static object From(Type t, JsonNode n) {
    if (t == typeof(string)) return Ps.Str(n);
    if (t == typeof(int)) return Ps.Int(n);
    if (t == typeof(long)) return Ps.Long(n);
    if (t == typeof(bool)) return Ps.Bool(n);
    if (t == typeof(Dictionary<string, int>)) return Ps.IntMap(n);
    if (t == typeof(Dictionary<string, string>)) return Ps.StrMap(n);
    if (t == typeof(List<string>)) return Ps.StrList(n);
    throw new NotSupportedException(t.Name);
  }

  // The known properties as config.json has them, the keys still in plain text (Save protects them; Rules.SafeSettings drops them)
  public JsonObject Json() {
    var o = new JsonObject();
    foreach (var f in Props) o[JsonName(f)] = f.GetValue(this) switch {
      null => null,
      string s => JsonValue.Create(s), int i => JsonValue.Create(i), long l => JsonValue.Create(l), bool b => JsonValue.Create(b),
      Dictionary<string, int> d => Ps.Obj(d), Dictionary<string, string> d => Ps.Obj(d), List<string> l => Ps.Arr(l),
      _ => throw new NotSupportedException(f.Name)
    };
    return o;
  }

  // The pairing key goes to disk only encrypted for this Windows user (DPAPI). Atomic: a crash never leaves half a file.
  public void Save(string path) {
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    var o = Json(); o["key"] = Protect(Key); o["adminKey"] = Protect(AdminKey);
    foreach (var kv in Extra) o[kv.Key] = kv.Value?.DeepClone();
    // UTF-8 with a BOM, as PowerShell 5.1's Set-Content -Encoding UTF8: DeskGlide 5.x reads it back correctly
    // relaxed escaping: a local file, not HTML, so "Ctrl+Alt+Right" stays readable instead of "Ctrl+Alt..."
    var opt = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    using (var f = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write)) {
      f.Write(new UTF8Encoding(true).GetPreamble()); f.Write(Encoding.UTF8.GetBytes(o.ToJsonString(opt))); f.Flush(true);   // on the disk before the rename: a power cut leaves the old file or the new one
    }
    File.Move(path + ".tmp", path, true);
  }

  // The pairing key (base64) <-> 'dpapi:<base64 blob>' in config.json, readable only by this Windows user on this PC.
  static readonly byte[] DpapiExtra = Encoding.UTF8.GetBytes("DeskGlide pairing key");
  public static string Protect(string b64) {
    if (string.IsNullOrEmpty(b64)) return "";
    return "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(b64), DpapiExtra, DataProtectionScope.CurrentUser));
  }
  public static string Unprotect(string s) {   // '' if it can't be read (another user or PC): DeskGlide then asks to pair again
    if (s == null || !s.StartsWith("dpapi:", StringComparison.OrdinalIgnoreCase)) return s ?? "";
    try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s.Substring(6)), DpapiExtra, DataProtectionScope.CurrentUser)); } catch { return ""; }
  }
}

// PowerShell's loose conversions, for values read from config.json and from the other PC's messages ([bool], [string],
// [int], [long], To-Hash), and its case-insensitive names. 5.x PCs send what their PowerShell made of the same rules.
public static class Ps {
  public static long NowMs { get { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); } }
  public static bool Eq(string a, string b) { return string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase); }   // -eq on strings
  public static Dictionary<string, int> Map() { return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); }
  public static bool Bool(JsonNode n) {
    switch (n) {
      case null: return false;
      case JsonArray a: return a.Count == 1 ? Bool(a[0]) : a.Count > 1;
      case JsonObject o: return o.Count > 0;   // an empty object is $false in PowerShell
    }
    switch (n.GetValueKind()) {
      case JsonValueKind.True: return true;
      case JsonValueKind.Number: return Num(n) != 0;
      case JsonValueKind.String: return n.GetValue<string>().Length > 0;
      default: return false;
    }
  }
  public static string Str(JsonNode n) {
    if (n == null) return "";
    if (n is JsonValue) switch (n.GetValueKind()) {
      case JsonValueKind.String: return n.GetValue<string>();
      case JsonValueKind.True: return "True";
      case JsonValueKind.False: return "False";
      case JsonValueKind.Null: return "";
    }
    return n.ToJsonString();
  }
  public static long Long(JsonNode n) {
    if (n is not JsonValue) return 0;
    switch (n.GetValueKind()) {
      case JsonValueKind.Number: { string raw = n.ToJsonString(); return long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long l) ? l : (long)Math.Round(Num(n)); }   // [long] rounds half to even, as Math.Round
      case JsonValueKind.String: return double.TryParse(n.GetValue<string>(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? (long)Math.Round(d) : 0;
      case JsonValueKind.True: return 1;
      default: return 0;
    }
  }
  static double Num(JsonNode n) { return double.Parse(n.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture); }   // parsed or built in code alike
  public static int Int(JsonNode n) { return (int)Math.Clamp(Long(n), int.MinValue, int.MaxValue); }
  public static Dictionary<string, int> IntMap(JsonNode n) {   // To-Hash: { "MSI4CE8": 15 } -> MSI4CE8 = 15
    var h = Map(); if (n is JsonObject o) foreach (var kv in o) h[kv.Key] = Int(kv.Value); return h;
  }
  public static Dictionary<string, string> StrMap(JsonNode n) {
    if (n is not JsonObject o || o.Count == 0) return null;
    var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var kv in o) h[kv.Key] = Str(kv.Value); return h;
  }
  public static List<string> StrList(JsonNode n) {   // @($x | ? { $_ })
    var l = new List<string>();
    if (n is JsonArray a) { foreach (var x in a) if (Bool(x)) l.Add(Str(x)); }
    else if (Bool(n)) l.Add(Str(n));
    return l;
  }
  public static JsonObject Obj<T>(Dictionary<string, T> d) { if (d == null) return null; var o = new JsonObject(); foreach (var kv in d) o[kv.Key] = JsonValue.Create(kv.Value); return o; }
  public static JsonArray Arr(IEnumerable<string> l) { var a = new JsonArray(); foreach (var s in l) a.Add(s); return a; }
  public static bool Like(string s, string pattern) {   // -like: * and ?, any case
    return System.Text.RegularExpressions.Regex.IsMatch(s ?? "", "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$",
      System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
  }
}
