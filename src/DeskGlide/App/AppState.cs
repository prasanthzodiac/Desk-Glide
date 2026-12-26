using System.Text.Json.Nodes;

namespace DeskGlide;

// What the app knows right now (DeskGlide.ps1's $S). Times are UTC; DateTime.MinValue = never.
public class AppState {
  public byte[] Key;                                  // the pairing key; null = not paired
  public bool Server; public string Log = ""; public long Pos;   // Synergy: this PC is the server, its log and how far it was read
  public string Screen = "";                          // this PC's Synergy screen name
  public string Active, ActiveName = "";              // where the mouse is: null, "me" or "peer"
  public string Want, WantName = ""; public DateTime Since = DateTime.MinValue;   // where it is going (edge crossings wait a moment)
  public DateTime ActiveSince = DateTime.UtcNow, ReadAt = DateTime.MinValue; public bool InputOk;
  public IPAddress PeerAddr; public DateTime PeerSeen = DateTime.MinValue;
  public int PeerInput; public Dictionary<string, int> PeerInputs = Ps.Map();
  public List<LinkDef> PeerLinks = new();
  public long T;                                      // our last timestamp (the other PC's: Config.PeerT)
  public DateTime LastSend = DateTime.MinValue, RoleAt = DateTime.UtcNow, StatAt = DateTime.UtcNow;
  public int N, OkCtl, BadCtl;
  public string AudioErr = "", LastErr = ""; public DateTime LastErrAt = DateTime.MinValue;
  public string SavedMuted = ""; public HashSet<string> Told = new();
  public IPAddress FixedIp; public DateTime FixedSeen = DateTime.MinValue;   // the saved/typed address, resolved
  public Verify Verify; public string MonMsg = ""; public bool MonErr;
  public List<LinkDef> Links = new(); public string ConfPath = ""; public DateTime ConfTime;   // Synergy 3's layout
  public string Code = "", MyAddrs = "", PairErr = "", AddrErr = ""; public int BadAt; public DateTime PairStart = DateTime.UtcNow; public DateTime? UnpairAt, VolAt;
  public int Wiz;                                     // the window's setup guide: its step (0 = closed)
  public int IconState = 3;                           // 0 unknown, 1 mouse here, 2 mouse there, 3 paused or not paired
  public int PeerVer; public string PeerScreen = ""; public List<string> PeerCx = new();   // PeerCx: what it can do beyond 5.3 ('cx')
  public UpdateJob Upd; public NewerRelease Newer; public string UpdMsg = ""; public DateTime StartedAt = DateTime.UtcNow;
  public int Cable = -1; public DateTime CableAt = DateTime.MinValue; public bool PeerCable; public string OutName = ""; public bool OutCable, PeerOutCable;
  public FileOffer Offer, PeerOffer; public string FetchedId = "", FetchSig = "", Pasted = "", FileMsg = ""; public bool FileErr; public string[] FileSaved = new string[0];
  public DateTime? RetryUntil; public DateTime RetryAt;   // a cut transfer: resumed while the other PC is back before RetryUntil, tried again from RetryAt
  public long Hk, HkSeen; public string HkTo = ""; public bool? LastSa; public string HkErr = ""; public MsgWin MsgWin;
  public List<MonInfo> Mons = new(); public DateTime MonAt = DateTime.MinValue;
  public Link Link; public DateTime LinkAt = DateTime.MinValue; public string LinkWant;
  public bool Synergy; public DateTime SynAt = DateTime.MinValue; public DateTime? SpeedAt;
  public bool Psave; public DateTime PsaveAt = DateTime.MinValue;
  public string DragOut = "", PeerDrag = "", DragReady = "", PeerReady = ""; public bool DragHanded, PeerHanded;   // a file drag caught at the edge here, as its offer's id ('dr'); the other PC's
  public ClipOffer ClipOffer, PeerClip; public string ClipGot = "", ClipSig = ""; public DateTime ClipSetAt = DateTime.MinValue; public DateTime? ClipBusyAt;
  public SvcStatus Svc; public byte[] AdminKey; public AdminPending AdminPend; public bool AdminWant; public DateTime? AdminUntil;
  public AppAlert AlertOut; public MediaCmd MediaOut; public long AlertSeen, MediaSeen; public bool Stay, PeerStay;   // sent to the other PC; the newest taken from it; the mouse is kept on one PC (Alerts.cs)
  public Dictionary<string, DateTime> AlertedAt = new(StringComparer.OrdinalIgnoreCase);
  public bool Panel; public DateTime PeerWants = DateTime.MinValue; public NowPlaying MyNow, PeerNow; internal Player.Cover PeerArt, MyArt;   // the control center is open here; the other PC's is until; what plays (null = not known yet)
  public int Idle, PeerIdle;                          // seconds since the keyboard or mouse was last used, here and on the other PC ('ui')
  public int WakeTries;                               // woken by itself since it was last heard from
  public string MyMac = ""; public DateTime WakeAt = DateTime.MinValue, ArpAt = DateTime.MinValue; public bool? Ddc; public int DdcMiss;   // this PC's MAC toward the other PC ('mac'); Wake-on-LAN sent; ARP asked; a monitor answers DDC/CI
}

public class MonInfo { public string Id, Path, Name; }
public class PlanItem { public string Id, Path, Name; public int To, From; }
public class LinkDef { public string From, Dir, To; }                 // a Synergy link: the other screen is on the Dir side of From
public class Lay { public string Other, Dir; public double At; }      // where the other PC is: on the Dir side of this one, At along it (0 = level, in screen lengths, down and right are +)
public class LayoutView { public Lay Own, Syn, Show; }                 // DeskGlide's layout, Synergy's, and the one in use
public class Hotkey { public string Text; public uint Mods, Vk; }     // RegisterHotKey values
public class AudioMode { public int Send, Recv, Dev = -1; }
public class Verify { public DateTime At; public List<PlanItem> Items; public int Tries; public string Active; }
public class NewerRelease { public string Ver, Url, Sha, Page; }
public class UpdateJob { public string Stage, Dir; public Job Job; }
public class AdminPending { public string Id, Check; public byte[] Key, Mine, Commit; public SvcPair Pair; public DateTime At; }   // Check: null until the number can be shown

// Files on the clipboard, as offered in the state message ('fo'): small, so it fits; the names are only for the window
// W (DeskGlide 6, 'w'): the newest write time of the files (UTC ticks), so an edit that keeps the size still reads as new; 0 from 5.x
public class FileOffer {
  public string Id = ""; public int N; public long B, W; public string[] Names = new string[0];
  public JsonObject Json() { return new JsonObject { ["id"] = Id, ["n"] = N, ["b"] = B, ["names"] = Ps.Arr(Names), ["w"] = W }; }
  public static FileOffer From(JsonNode n) {
    if (!Ps.Bool(n) || n is not JsonObject o) return null;
    return new FileOffer { Id = Ps.Str(o["id"]), N = Ps.Int(o["n"]), B = Ps.Long(o["b"]), W = Ps.Long(o["w"]), Names = Ps.StrList(o["names"]).ToArray() };
  }
}
// Text or a picture copied, as offered in the state message ('co'): k = "text" or "png"
public class ClipOffer {
  public string Id = "", K = ""; public long B;
  public JsonObject Json() { return new JsonObject { ["id"] = Id, ["k"] = K, ["b"] = B }; }
  public static ClipOffer From(JsonNode n) {
    if (!Ps.Bool(n) || n is not JsonObject o) return null;
    return new ClipOffer { Id = Ps.Str(o["id"]), K = Ps.Str(o["k"]), B = Ps.Long(o["b"]) };
  }
}
// The admin control service's status line 'ok enabled=1 paired=1 ...', by name; a missing name reads as null
public class SvcStatus {
  readonly Dictionary<string, string> v = new(StringComparer.OrdinalIgnoreCase);
  public string this[string k] { get { return v.TryGetValue(k, out var s) ? s : null; } set { v[k] = value; } }
}
