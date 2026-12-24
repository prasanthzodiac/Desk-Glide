namespace DeskGlide;

// DeskGlide Link (keyboard and mouse sharing): start and stop the engine, hand it the settings, follow where it says the
// mouse is. And the hotkeys: show this PC or the other one, and the panic key.
public partial class AppCore {
  void PollLink() {
    bool on = C.Link && S.Key != null && C.Peer != "";
    if (!on) { if (S.Link != null) { S.Link.Stop(); S.Link = null; S.LinkWant = null; S.Stay = false; Say("Keyboard and mouse sharing stopped."); } return; }
    var svc = S.Svc;
    if (Rules.SvcOn(svc)) {   // admin control: DeskGlide's service receives here (and holds the port), not this app
      if (S.Link != null) { S.Link.Stop(); S.Link = null; Say("Admin control is on: DeskGlide's service receives the keyboard and mouse on this PC."); }
      if (!Ps.Eq(C.KmHost, Name) && svc["up"] == "1") Want(svc["controlled"] == "1" ? "me" : "peer");
      return;
    }
    if (S.Link == null) {
      if ((DateTime.UtcNow - S.LinkAt).TotalSeconds < 10) return;   // the port was busy: try again in a while
      S.LinkAt = DateTime.UtcNow;
      var nl = new Link { Name = Name };
      try { nl.Start(O.Port + 2, O.PeerPort + 2); } catch (Exception e) { Say("Keyboard and mouse sharing can't use UDP port " + (O.Port + 2) + ": " + e.Message, "error"); return; }
      S.Link = nl; Say("Keyboard and mouse sharing on UDP port " + (O.Port + 2) + (O.NoInject ? ", no injection" : "") + ".");
    }
    var l = S.Link;
    // the other PC's admin service has its own key
    l.Key = C.PeerAdmin && S.AdminKey != null && Ps.Eq(C.KmHost, Name) ? S.AdminKey : S.Key;
    if (S.PeerAddr != null) { if (!l.Up) l.Peer = S.PeerAddr; }   // while it is up, Link follows the other PC's address itself
    else if (S.FixedIp != null && l.Peer == null) l.Peer = S.FixedIp;
    l.Sender = Ps.Eq(C.KmHost, Name);
    var lay = CurrentLayout().Show; l.Dir = lay != null ? lay.Dir[0] : 'r';
    l.Speed = Math.Clamp(C.LinkSpeed, 25, 400); l.Game = C.Game; l.LockSync = C.LockSync; l.DualPath = C.DualPath;
    if (l.Up && l.Wireless && (DateTime.UtcNow - S.PsaveAt).TotalSeconds >= 300) { S.PsaveAt = DateTime.UtcNow; S.Psave = WifiPowerSave(); }
    var pk = Rules.ParseHotkey(C.PanicKey); l.PanicMods = pk != null ? (int)pk.Mods : 0; l.PanicVk = pk != null ? (int)pk.Vk : 0;
    var sk = Rules.ParseHotkey(C.HotkeyStay); l.StayMods = sk != null ? (int)sk.Mods : 0; l.StayVk = sk != null ? (int)sk.Vk : 0;
    FollowStay(l);
    if (l.EdgeBump) { l.EdgeBump = false; AutoWake(); }   // the pointer pushed at the edge toward the other PC while it was away
    while (l.Log.TryDequeue(out string msg)) Say("Link: " + msg);
    if (O.NoInject) while (l.Injected.TryDequeue(out string msg)) Say("Link would inject: " + System.Text.RegularExpressions.Regex.Replace(msg, @"^\d+\|", ""));
    // where the mouse is: the keyboard PC always knows; the other PC only while connected (a lost link doesn't move it)
    string want = l.Sender ? (l.Active ? "peer" : "me") : l.Up ? (l.Controlled ? "me" : "peer") : null;
    if (want != null) Want(want);
  }
  void Want(string want) {
    if (want == S.LinkWant) return;
    S.LinkWant = want; S.Want = want; S.WantName = want == "me" ? S.Screen : S.PeerScreen; S.Since = DateTime.UtcNow;
  }
  static bool WifiPowerSave() {   // the current power plan's Wi-Fi power saving mode (no admin)
    try {
      var p = Process.Start(new ProcessStartInfo("powercfg.exe", "/q SCHEME_CURRENT 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1 12bbebe6-58d6-4636-95bb-3217ef867c1a") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
      string q = p.StandardOutput.ReadToEnd(); p.WaitForExit(); p.Dispose();
      return Rules.PowerSaveOn(q, System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus != System.Windows.Forms.PowerLineStatus.Offline);
    } catch { return false; }
  }

  // ---------- hotkeys ----------
  void ShowPc(string who) {   // hotkey: the monitor and sound go to who ("me" or "peer"); the mouse stays put
    if (C.Peer == "" || C.Paused) return;
    if (who == "peer") AutoWake();
    S.Want = null;   // a pending edge crossing must not undo this
    S.Hk = Ps.NowMs; S.HkTo = who == "me" ? Name : C.Peer;
    Say("Hotkey: show " + S.HkTo + ".");
    SetActive(who, who == "me" ? S.Screen : S.PeerScreen);
    SendState();   // the other PC follows; if it is the one on screen, it switches the monitor to this PC
  }
  void ApplyHotkeys() {   // (re)registers the hotkeys; says which ones another program already has
    if (S.MsgWin == null) return;
    var bad = new List<string>();
    foreach (var (id, text) in new[] { (1, C.HotkeyPeer), (2, C.HotkeyMe), (3, C.PanicKey), (4, C.HotkeyStay), (5, C.HotkeyMedia), (6, C.HotkeyPanel) }) {
      var k = Rules.ParseHotkey(text);
      if (k == null) { S.MsgWin.SetHotkey(id, 0, 0); continue; }
      uint vk = k.Vk == 0x13 && (k.Mods & 2) != 0 ? 3 : k.Vk;   // Ctrl+Pause arrives as Break
      if (!S.MsgWin.SetHotkey(id, k.Mods, vk)) bad.Add(k.Text);
    }
    S.HkErr = bad.Count > 0 ? string.Join(" and ", bad) + (bad.Count > 1 ? " are" : " is") + " in use by another program. Choose another key." : "";
    if (bad.Count > 0) Say(S.HkErr);
  }
  // From the Settings page. A bad key leaves the old one and says why in S.HkErr.
  public void SetHotkeyPeer(string text) { SetHotkeyText(text, () => C.HotkeyPeer, v => C.HotkeyPeer = v); }   // show the other PC
  public void SetHotkeyMe(string text) { SetHotkeyText(text, () => C.HotkeyMe, v => C.HotkeyMe = v); }         // show this PC
  public void SetPanicKey(string text) { SetHotkeyText(text, () => C.PanicKey, v => C.PanicKey = v); }         // release a stuck keyboard and mouse
  public void SetHotkeyStay(string text) { SetHotkeyText(text, () => C.HotkeyStay, v => C.HotkeyStay = v); }      // keep the mouse on this PC
  public void SetHotkeyMedia(string text) { SetHotkeyText(text, () => C.HotkeyMedia, v => C.HotkeyMedia = v); }   // play or pause the other PC
  public void SetHotkeyPanel(string text) { SetHotkeyText(text, () => C.HotkeyPanel, v => C.HotkeyPanel = v); }   // the control center
  void SetHotkeyText(string text, Func<string> get, Action<string> set) {
    var k = Rules.ParseHotkey(text);
    if (k == null) { S.HkErr = "\"" + text + "\" isn't a hotkey DeskGlide understands. Use Ctrl, Alt, Shift or Win with an arrow, a letter, a digit, F1-F24 or Pause, like Ctrl+Alt+Right."; return; }
    if (Ps.Eq(get(), k.Text)) { S.HkErr = ""; return; }
    set(k.Text); SaveConfig(); ApplyHotkeys();
  }
}
