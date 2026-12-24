using System.Linq;
using System.Text.RegularExpressions;

namespace DeskGlide;

// Beyond switching its input: the monitor's brightness and speaker volume for each PC, and the check of what it can do.
public class CheckLine { public string Color, Text; }   // good, warn, bad or off

public static partial class Rules {
  // The input numbers in a monitor's own list of what it can do, "...vcp(02 10 60(11 12 0F) ...)...". null = no list, or
  // input switching isn't in it; empty = it is, without the numbers
  public static int[] CapsInputs(string caps) {
    int at = (caps ?? "").IndexOf("vcp", StringComparison.OrdinalIgnoreCase); if (at < 0) return null;
    at = caps.IndexOf('(', at); if (at < 0) return null;
    int depth = 0; string code = ""; List<int> got = null; var num = new StringBuilder();
    for (int i = at; i < caps.Length; i++) {
      char c = caps[i];
      if (Uri.IsHexDigit(c)) { num.Append(c); continue; }
      if (num.Length > 0) {
        string n = num.ToString(); num.Clear();
        // some leave out the spaces between codes ("0210 12"): two digits each
        for (int k = 0; k + 1 < n.Length; k += 2) { string two = n.Substring(k, 2); if (depth == 1) { code = two; if (two == "60") got ??= new(); } else if (depth == 2 && code == "60") got.Add(Convert.ToInt32(two, 16)); }
      }
      if (c == '(') depth++; else if (c == ')' && --depth == 0) break;
    }
    return got?.Distinct().ToArray();
  }
  // Which monitors brightness and volume are for: those the PCs share; a monitor only this PC uses keeps its own
  public static List<string> LookIds(List<MonInfo> mons, Config c, AppState s) {
    var shared = mons.Where(m => !c.MonOff.Any(x => Eq(x, m.Id)) && (s.PeerInputs.Count == 0 || s.PeerInputs.ContainsKey(m.Id))).Select(m => m.Id).ToList();
    return shared.Count > 0 ? shared : mons.ConvertAll(m => m.Id);
  }
  // The other PC changed brightness or volume for the first time ('lw': how it was before): that stays this PC's own, if it has none
  public static bool TakeLook(Config c, Dictionary<string, int> was) {
    bool took = false;
    foreach (string k in new[] { "bright", "volume" }) if (was != null && was.TryGetValue(k, out int v) && v is >= 0 and <= 100 && !c.Look.ContainsKey(k)) { c.Look[k] = v; took = true; }
    return took;
  }
}

public partial class AppCore {
  // ---------- brightness and speaker volume, for each PC ----------
  // This PC's values (Config.Look, percent) are set when it comes on the monitor. Nothing is touched before the user moved a
  // slider on either PC. A change with the monitor's own buttons is taken over.
  static byte Vcp(string key) { return key == "bright" ? (byte)0x10 : (byte)0x62; }
  public readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> LookNow = new();   // as the monitor says; a key missing = it can't, or not asked yet
  readonly Dictionary<string, int> lookWant = new(); int looking; volatile bool lookOk; int lookTries; DateTime lookAt = DateTime.MaxValue, lookRead = DateTime.MinValue; DateTime? lookSave;

  public void SetLook(string key, int pct) {   // a slider: at once, and remembered for this PC
    pct = Math.Clamp(pct, 0, 100); if (!LookNow.TryGetValue(key, out int now) || now == pct) return;
    if (!C.Look.ContainsKey(key)) C.LookWas[key] = now;
    C.Look[key] = pct; LookNow[key] = pct; lookSave = DateTime.UtcNow; lookOk = true; lookRead = DateTime.UtcNow.AddSeconds(30);
    lock (lookWant) lookWant[key] = pct; LookWork(false);
  }
  void LookArrived() { lookOk = false; lookTries = 0; lookRead = DateTime.MinValue; lookAt = DateTime.UtcNow.AddSeconds(1.5); }   // this PC came on the monitor: when it has settled
  void TickLook(DateTime now) {   // twice a second
    if (lookSave != null && (now - lookSave.Value).TotalMilliseconds > 800) { lookSave = null; SaveConfig(); }
    if (S.Active != "me") { lookOk = false; lookAt = DateTime.MaxValue; return; }
    if (C.Look.Count > 0 && now >= lookAt && lookTries < 3 && C.Monitor && !C.Paused) {
      lookTries++; lookAt = now.AddSeconds(3);
      lock (lookWant) foreach (var kv in C.Look) lookWant[kv.Key] = kv.Value;
      LookWork(true); return;
    }
    if (S.Panel ? now >= lookRead && (LookNow.IsEmpty || (now - lookRead).TotalSeconds > 5) : lookOk && C.Look.Count > 0 && now >= lookRead) { lookRead = now.AddSeconds(30); LookWork(false, true); }
  }
  void LookWork(bool arriving, bool read = false) {   // DDC/CI takes some 60 ms a question: off the timer's thread, one at a time
    if (Interlocked.CompareExchange(ref looking, 1, 0) != 0) return;   // the one at work takes the newest values itself
    var ids = Rules.LookIds(S.Mons, C, S); bool dry = O.DryRun;
    Task.Run(() => {
      bool ok = false;
      try {
        while (true) {
          KeyValuePair<string, int>[] w; lock (lookWant) { w = lookWant.ToArray(); lookWant.Clear(); }
          if (w.Length == 0) break;
          foreach (var kv in w) foreach (string id in ids) if (dry || Dg.SetVcp(id, Vcp(kv.Key), kv.Value)) { ok = true; LookNow[kv.Key] = kv.Value; }
        }
        if (arriving && ok) { lookOk = true; lookAt = DateTime.MaxValue; lookRead = DateTime.UtcNow.AddSeconds(30); }
        if (read && ids.Count > 0) {
          foreach (string k in new[] { "bright", "volume" }) {
            int v = Dg.GetVcp(ids[0], Vcp(k)); if (v < 0) continue;
            LookNow[k] = v;
          }
          lookSeen = true;
        }
      } catch { } finally { Volatile.Write(ref looking, 0); }
      lock (lookWant) if (lookWant.Count == 0) return;
      LookWork(false);   // one more came in just now
    });
  }
  volatile bool lookSeen;
  void LookFollow() {   // the monitor's own buttons: what they set is this PC's from now on
    if (!lookSeen) return; lookSeen = false;
    if (!lookOk || S.Active != "me") return;
    bool changed = false;
    foreach (string k in C.Look.Keys.ToList()) if (LookNow.TryGetValue(k, out int v) && Math.Abs(v - C.Look[k]) > 1) { C.Look[k] = v; changed = true; }
    if (changed) SaveConfig();
  }

  // ---------- "Check my monitor" ----------
  public List<CheckLine> CheckLines { get; private set; } = new();
  public bool Checking { get { return checkTask != null || trial != 0; } }
  public string CheckResult { get; private set; } = "";   // for the list of tested monitors: the monitor, never a PC's name
  Task<List<(MonInfo M, int Input, string Caps, int Bright, int Volume)>> checkTask; List<(MonInfo M, int Input, string Caps, int Bright, int Volume)> seenMons = new();
  int trial; DateTime trialAt; int trialLeft; string trialSays = "not tried";

  public void CheckMonitor() {   // asks each monitor what it can do; nothing is switched
    if (Checking) return;
    RefreshMonitors(); CheckResult = ""; trialSays = "not tried"; S.MonMsg = ""; S.MonErr = false;
    if (S.Mons.Count == 0) { CheckLines = new() { new CheckLine { Color = "bad", Text = "Windows lists no monitor DeskGlide can talk to. A laptop's own screen can't be switched; connect the monitor directly, without a dock or adapter, and try again." } }; return; }
    CheckLines = new() { new CheckLine { Color = "off", Text = "Asking the monitor..." } };
    var mons = S.Mons.ToList();
    checkTask = Task.Run(() => mons.Select(m => {
      int v = Dg.GetInputOf(m.Id); if (v < 0) { Thread.Sleep(300); v = Dg.GetInputOf(m.Id); }   // one missed answer is nothing
      return (m, v, v < 0 ? "" : Dg.Caps(m.Id), v < 0 ? -1 : Dg.GetVcp(m.Id, 0x10), v < 0 ? -1 : Dg.GetVcp(m.Id, 0x62));
    }).ToList());
  }
  public bool CanTrySwitch { get { return !Checking && seenMons.Any(x => x.Input >= 0) && PeerOnline && S.Active == "me" && C.Monitor && !C.Paused && SwitchPlan().Count > 0; } }
  public void TrySwitch() {   // to the other PC for 6 seconds and back, with the mouse staying here
    if (!CanTrySwitch) return;
    trialLeft = 0; trial = 1; trialAt = DateTime.UtcNow.AddSeconds(3); CheckLines.RemoveAll(l => l.Text.StartsWith("Switched") || l.Text.StartsWith("The switch"));
    Say("Trying a switch to " + PeerLabel + " and back."); ShowPc("peer");
  }
  void TickCheck(DateTime now) {   // twice a second
    if (checkTask != null && checkTask.IsCompleted) {
      seenMons = checkTask.IsCompletedSuccessfully ? checkTask.Result : new(); checkTask = null;
      S.Ddc = seenMons.Any(x => x.Input >= 0); Describe();
    }
    if (trial == 0 || now < trialAt) return;
    var p = SwitchPlan().FirstOrDefault(); int mine = p != null && C.Inputs.TryGetValue(p.Id, out int i) ? i : MyInput; int shows = p == null ? -1 : Dg.GetInputOf(p.Id);
    if (trial == 1) { trialLeft = shows == mine ? 0 : 1; trial = 2; trialAt = now.AddSeconds(3); return; }   // no answer: many monitors don't answer a PC they don't show
    if (trial == 2) { ShowPc("me"); trial = 3; trialAt = now.AddSeconds(5); return; }
    trial = 0; bool back = shows == mine;
    trialSays = trialLeft == 0 ? "no, it stayed" : back ? "yes" : "there, but not back by itself";
    Describe();
  }
  void Describe() {
    var o = new List<CheckLine>(); void Add(string color, string text) { o.Add(new CheckLine { Color = color, Text = text }); } var r = new StringBuilder();
    foreach (var x in seenMons) {
      string n = x.M.Name; int[] ins = Rules.CapsInputs(x.Caps); int peer = Rules.PeerInputOf(S.PeerInputs, S.PeerInput, x.M.Id);
      if (x.Input < 0) {
        Add("bad", n + " doesn't answer. Turn on DDC/CI in the monitor's own menu. If it is on, a dock, adapter or switch box in between can block it: try a direct cable.");
        r.AppendLine("Monitor: " + n + " (" + x.M.Id + ")").AppendLine("Answers DDC/CI: no"); continue;
      }
      Add("good", n + " answers DeskGlide.");
      if (ins == null) Add("warn", x.Caps == "" ? "It doesn't say what it can do. Many monitors don't: try a switch to be sure." : "It doesn't list input switching. Some switch all the same: try it.");
      else Add("good", "It lists input switching" + (ins.Length > 0 ? ": " + string.Join(", ", ins.Select(Rules.InputName)) : "") + ".");
      if (C.MonOff.Any(m => Ps.Eq(m, x.M.Id))) Add("off", "It is set to stay on this PC.");
      else if (!Paired) Add("off", "Pair your PCs, then a switch can be tried.");
      else if (peer == 0) Add("warn", "Show " + PeerLabel + " on it once, so DeskGlide learns which input that is.");
      else Add("good", "This PC is on " + Rules.InputName(C.Inputs.TryGetValue(x.M.Id, out int mine) ? mine : x.Input) + ", " + PeerLabel + " on " + Rules.InputName(peer) + ".");
      Add(x.Bright >= 0 ? "good" : "off", x.Bright >= 0 && x.Volume >= 0 ? "Its brightness and speaker volume can be set for each PC, in the control center." : x.Bright >= 0 ? "Its brightness can be set for each PC, in the control center." : "Its brightness can't be set from here.");
      r.AppendLine("Monitor: " + n + " (" + x.M.Id + ")").AppendLine("Answers DDC/CI: yes").AppendLine("Inputs it lists: " + (ins == null ? "none" : ins.Length == 0 ? "yes, without numbers" : string.Join(", ", ins.Select(v => Rules.InputName(v) + " (" + v + ")"))))
        .AppendLine("Brightness: " + (x.Bright >= 0 ? "yes" : "no") + ", speaker volume: " + (x.Volume >= 0 ? "yes" : "no"));
    }
    if (trialSays == "yes") Add("good", "Switched to " + PeerLabel + " and back. Your monitor works with DeskGlide.");
    else if (trialSays == "no, it stayed") Add("bad", "The switch didn't happen: the monitor stayed on this PC. In its menu, set the input to manual instead of auto, if it has that.");
    else if (trialSays.StartsWith("there")) Add("warn", "Switched to " + PeerLabel + ", but not back by itself. Check that DeskGlide runs there and that DDC/CI is on for that input too.");
    r.AppendLine("Switched to the other PC and back: " + trialSays).Append("DeskGlide " + Version + ", Windows " + Environment.OSVersion.Version.Build + ", " + Dg.GpuName());
    CheckLines = o; CheckResult = r.ToString();
  }
  internal void DemoCheck() {   // --shot --page check: a result without asking the monitor
    if (S.Mons.Count == 0) S.Mons.Add(new MonInfo { Id = "MSI4CE8", Name = "MAG 275QF X30" });
    seenMons = S.Mons.Take(1).Select(m => (m, 15, "(vcp(10 60(11 12 0F) 62))", 50, 50)).ToList(); trialSays = "yes"; Describe();
  }
  public void CopyCheck() { if (CheckResult != "") { System.Windows.Forms.Clipboard.SetDataObject(CheckResult, true, 10, 50); Say("The result of the monitor check is on the clipboard."); } }
  public void OpenMonitors() { Open(Home + "/blob/main/docs/monitors.md"); }
}
