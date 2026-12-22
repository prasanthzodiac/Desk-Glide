namespace DeskGlide;

// Sound and microphone: the PC with the headphones receives the other PC's sound and sends its microphone; the other PC the
// opposite. The audio threads (Dg) run on their own; this hands them the settings twice a second.
public partial class AppCore {
  void TickAudio(DateTime now, bool online) {
    TickHeadphones(now);
    if ((now - S.CableAt).TotalSeconds >= 30) {
      S.CableAt = now; S.Cable = Dg.FindOutput("CABLE Input");
      bool was = S.OutCable; S.OutName = Dg.DefaultOutputName() ?? ""; S.OutCable = Dg.IsVirtualCable(S.OutName);
      if (S.OutCable && !was) Say(Rules.OutWarning(true, S.OutName, false, "", "follow"), "error");
    }
    var a = Rules.AudioModes(Name, C, online, S.Active, S.PeerVer, S.PeerCable, S.Cable);
    Dg.Key = S.Key; Dg.PeerOpus = S.PeerCx.Contains("opus");   // DeskGlide 5 only plays PCM
    Dg.Target = S.PeerAddr != null ? new IPEndPoint(S.PeerAddr, O.AudioPort) : null;
    Dg.SendMode = a.Send; Dg.RecvMode = a.Recv; Dg.RecvDevice = a.Dev;
    Dg.RemoteOn = Ps.Eq(C.Audio, "both") || S.Active == "peer";
    Dg.Volume = Math.Clamp(C.Vol, 0, 100) / 100f;
    if (a.Recv == Dg.Sound && Ps.Eq(C.Audio, "follow") && S.Active == "peer") { Dg.MuteOthers(true, Environment.ProcessId); unmuteAt = DateTime.MinValue; }
    else if (Dg.Muted.Count > 0 && now >= unmuteAt) { Dg.MuteOthers(false, Environment.ProcessId); unmuteAt = now.AddSeconds(10); }   // left: apps closed meanwhile, or on an unplugged device; Windows keeps them muted, so try again
    SaveMuted();
    string err = Dg.LastError; if (err != S.AudioErr) { S.AudioErr = err; if (err != "") Say("Audio: " + err, "error"); }   // once, until it clears
  }

  DateTime unmuteAt = DateTime.MinValue;

  // Headphones follow: Windows says when speakers come and go (Dg.WatchEndpoints); then look again for a few seconds, as a
  // Bluetooth headset takes a moment to settle. HpSense decides; the setting changes as if picked here, so it syncs.
  readonly HpSense hpSense = new(); bool? hpHere; DateTime hpLookUntil = DateTime.MinValue;
  void TickHeadphones(DateTime now) {
    bool first = hpHere == null;
    if (first) Dg.WatchEndpoints();
    if (Dg.EndpointsChanged) { Dg.EndpointsChanged = false; hpLookUntil = now.AddMilliseconds(HpSense.SettleMs + 2000); }
    if (first || now < hpLookUntil) hpHere = Dg.HeadphonesHere() ?? hpHere;
    if (hpHere == null) return;
    switch (hpSense.Step(hpHere.Value, Ps.NowMs, Name, C)) {
      case "here": SetHp(Name); Say("Headphones plugged into " + Name + ": sound comes here now.", "info"); break;
      case "gone": Say("Headphones unplugged from " + Name + ". Sound still comes here; if you moved them, choose their PC on the Sound page.", "info"); break;
    }
  }
  public void SetHpAuto(bool on) { if (C.HpAuto != on) { C.HpAuto = on; SaveConfig(); } }   // headphones plugged in here take the setting; this PC only

  // The apps we muted, on disk, so a crash or kill doesn't leave them muted
  void SaveMuted() {
    string ids = string.Join("\n", Dg.Muted);
    if (ids == S.SavedMuted) return;
    S.SavedMuted = ids;
    if (ids != "") File.WriteAllText(MutedPath, ids); else File.Delete(MutedPath);
  }
  public static void RestoreMuted(string mutedPath) {   // unmute the apps a previous run muted (crash, kill, uninstall)
    if (!File.Exists(mutedPath)) return;
    foreach (string id in File.ReadAllLines(mutedPath)) if (id != "") Dg.Muted.Add(id);
    Dg.MuteOthers(false, Environment.ProcessId);
    if (Dg.Muted.Count == 0) File.Delete(mutedPath); else File.WriteAllLines(mutedPath, Dg.Muted);   // the rest when they show up again
  }

  // The Sound page's text: the VB-Cable warning first, else why sound plays or not, and how late
  public string AudioText() {
    string w = Rules.OutWarning(S.OutCable, S.OutName, PeerOnline && S.PeerOutCable, PeerLabel, C.Audio);
    if (w != "") return w;
    string t = Rules.AudioStatus(Name, C, Paired, PeerOnline, S.Active, S.PeerVer);
    if (Dg.AudioBufferMs > 20) t += " The network is uneven, so sound plays " + Dg.AudioBufferMs + " ms late to stay smooth; a cable or a home router makes it quicker.";
    return t;
  }
}

// Whether headphones are on this PC, settled: a change counts once it holds for SettleMs, so a Bluetooth headset that drops
// and reconnects doesn't flip the setting. Step: "here" = they appeared on this PC and the setting names another PC (or
// none), "gone" = they left this PC while the setting names it, else null. The first look is only remembered: headphones
// already plugged in at start don't take the setting.
public class HpSense {
  public const int SettleMs = 3000;
  bool? stable; bool raw; long rawAt;
  public string Step(bool present, long now, string me, Config cfg) {
    if (stable == null) { stable = raw = present; return null; }
    if (present != raw) { raw = present; rawAt = now; }
    if (raw == stable || now - rawAt < SettleMs) return null;
    stable = raw;
    if (!cfg.HpAuto) return null;
    return raw ? (Ps.Eq(cfg.Hp, me) ? null : "here") : (Ps.Eq(cfg.Hp, me) ? "gone" : null);
  }
}
