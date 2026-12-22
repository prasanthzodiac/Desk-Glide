using System.Linq;

namespace DeskGlide;

// Where the other PC sits, and Synergy: which PC is its server, where its log says the mouse is, and its layout
// (read-only, the default until DeskGlide has its own).
public partial class AppCore {
  public static string DefaultSynergyLog { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"synergy-dragon\logs\synergy-dragon-agent.log"); } }

  void DetectRole() {   // the PC whose Synergy log has "switch from" lines is the server
    string log = C.SynergyLog != "" ? C.SynergyLog : DefaultSynergyLog;
    if (!File.Exists(log)) return;
    string text = Rules.ReadLines(log, 0, out long pos);
    if (!text.Contains("switch from \"")) return;
    S.Server = true; S.Log = log; S.Pos = pos;
    Say("This PC has the sharing app's keyboard and mouse (log: " + log + ").");
    if (C.KmHost == "") { C.KmHost = Name; SaveConfig(); }   // the default for "keyboard and mouse are plugged into"
    string t = Rules.GetTarget(text);
    if (t == null || Ps.Eq(t, S.Screen)) SetActive("me", S.Screen); else SetActive("peer", t);
  }

  void ReadLayout() {   // Synergy 3's server config; re-read when the file changes
    string f = null; DateTime tm = default;
    try {
      string agent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"synergy-dragon\agent");
      if (Directory.Exists(agent))
        foreach (string d in Directory.GetDirectories(agent)) {
          string p = Path.Combine(d, "synergy-server.conf");
          if (File.Exists(p) && (f == null || File.GetLastWriteTimeUtc(p) >= tm)) { f = p; tm = File.GetLastWriteTimeUtc(p); }
        }
    } catch { }
    if (f == null) { S.Links = new(); S.ConfPath = ""; return; }
    if (f == S.ConfPath && tm == S.ConfTime) return;
    S.ConfPath = f; S.ConfTime = tm; S.Links = Rules.ParseLinks(File.ReadAllText(f));
  }

  // Where the other PC is, as shown on Home: DeskGlide's stored layout, else Synergy's. Also Synergy's, to compare.
  public LayoutView CurrentLayout() {
    var links = S.Server || S.PeerLinks.Count == 0 ? S.Links : S.PeerLinks;
    var syn = Rules.LayoutOf(links, S.Screen);
    if (syn != null) syn.Other = PcLabel(syn.Other);
    var own = Rules.LayoutStored(C.Layout, Name, C.Peer);
    return new LayoutView { Own = own, Syn = syn, Show = own ?? syn };
  }
  public void SetLayout(string dir, double at = 0) {   // the other PC is on the dir side of this one ("left", "right", "up", "down"), at along it
    var now = CurrentLayout().Show; bool same = Ps.Eq(dir, now?.Dir);
    if (C.Peer == "" || !Rules.Opp.ContainsKey(dir ?? "") || same && at == now.At) return;
    C.Layout = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [C.Peer] = dir };
    if (at != 0) C.Layout["*at"] = at.ToString(System.Globalization.CultureInfo.InvariantCulture);
    Changed();
    if (!same) Say("Layout: " + C.Peer + " is " + dir + " of this PC.");
  }

  public void SetLog(string p) {   // the Synergy log path from the Settings page
    p = (p ?? "").Trim().Trim('"');
    if (Ps.Eq(p, C.SynergyLog)) return;
    C.SynergyLog = p; SaveConfig(); S.Server = false; DetectRole();
  }
}
