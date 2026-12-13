namespace DeskGlide;

// Sound and microphone: the PC with the headphones receives the other PC's sound and sends its microphone; the other PC the
// opposite. The audio threads (Dg) run on their own; this hands them the settings twice a second.
public partial class AppCore {
  void TickAudio(DateTime now, bool online) {
    if ((now - S.CableAt).TotalSeconds >= 30) {
      S.CableAt = now; S.Cable = Dg.FindOutput("CABLE Input");
      bool was = S.OutCable; S.OutName = Dg.DefaultOutputName() ?? ""; S.OutCable = Dg.IsVirtualCable(S.OutName);
      if (S.OutCable && !was) Say(Rules.OutWarning(true, S.OutName, false, "", "follow"), "error");
    }
    var a = Rules.AudioModes(Name, C, online, S.Active, S.PeerVer, S.PeerCable, S.Cable);
    Dg.Key = S.Key;
    Dg.Target = S.PeerAddr != null ? new IPEndPoint(S.PeerAddr, O.AudioPort) : null;
    Dg.SendMode = a.Send; Dg.RecvMode = a.Recv; Dg.RecvDevice = a.Dev;
    Dg.RemoteOn = Ps.Eq(C.Audio, "both") || S.Active == "peer";
    Dg.Volume = Math.Clamp(C.Vol, 0, 100) / 100f;
    if (a.Recv == Dg.Sound && Ps.Eq(C.Audio, "follow") && S.Active == "peer") Dg.MuteOthers(true, Environment.ProcessId);
    else if (Dg.Muted.Count > 0) Dg.MuteOthers(false, Environment.ProcessId);
    SaveMuted();
    if (!string.IsNullOrEmpty(Dg.LastError)) Say("Audio: " + Dg.LastError, "error");
  }

  // The apps we muted, on disk, so a crash or kill doesn't leave them muted
  void SaveMuted() {
    string ids = string.Join("\n", Dg.Muted);
    if (ids == S.SavedMuted) return;
    S.SavedMuted = ids;
    if (ids != "") File.WriteAllText(MutedPath, ids); else File.Delete(MutedPath);
  }
  public static void RestoreMuted(string mutedPath) {   // unmute the apps a previous run muted (crash, kill, uninstall)
    if (!File.Exists(mutedPath)) return;
    foreach (string id in File.ReadAllLines(mutedPath)) Dg.Muted.Add(id);
    Dg.MuteOthers(false, Environment.ProcessId); File.Delete(mutedPath);
  }

  // The Sound card's text: the VB-Cable warning first, else why sound plays or not, and how late
  public string AudioText() {
    string w = Rules.OutWarning(S.OutCable, S.OutName, PeerOnline && S.PeerOutCable, PeerLabel, C.Audio);
    if (w != "") return w;
    string t = Rules.AudioStatus(Name, C, Paired, PeerOnline, S.Active, S.PeerVer);
    if (Dg.AudioBufferMs > 20) t += " The network is uneven, so sound plays " + Dg.AudioBufferMs + " ms late to stay smooth; a cable or a home router makes it quicker.";
    return t;
  }
}
