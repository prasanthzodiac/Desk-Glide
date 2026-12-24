using System.Linq;
using System.Text.Json.Nodes;

namespace DeskGlide;

// The control channel (UDP, the control port): signed state messages both ways, finding the other PC, pairing with a
// code, and pairing the other PC's admin control service.
public partial class AppCore {
  void SendRaw(string json, IPEndPoint to) {
    byte[] b = Encoding.UTF8.GetBytes(Dg.Seal(S.Key, json));
    try { udp.Send(b, b.Length, to); } catch { }
  }

  public void SendState() {
    if (S.Key == null) return;
    S.T = Math.Max(S.T + 1, Ps.NowMs);   // strictly increasing, the peer drops replays
    S.Idle = IdleSeconds();
    byte[] b = Dg.SealCtl(S.Key, Rules.StateJson(C, S, Name), C.PeerEnc);
    // broadcast finds the peer (and re-finds it when its address changes); unicast reaches it where broadcast doesn't
    var to = new List<IPAddress>();
    if (!O.NoBroadcast) to.AddRange(Dg.Broadcasts());
    if (S.PeerAddr != null) to.Add(S.PeerAddr);
    if (S.FixedIp != null) to.Add(S.FixedIp);
    foreach (var ip in to) {
      try { udp.Send(b, b.Length, new IPEndPoint(ip, O.PeerPort)); } catch { }   // one dead adapter must not stop the rest; "not found" shows in the window
    }
    S.LastSend = DateTime.UtcNow;
  }

  void ResolvePeer() {   // the saved/typed address -> IP for unicast
    S.FixedIp = null;
    if (C.PeerAddress == "") return;
    // ponytail: DNS lookup on the UI thread; only on start, on change, and once a minute while it fails
    try { S.FixedIp = Dns.GetHostAddresses(C.PeerAddress).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork); } catch { }
    if (S.FixedIp == null) Say("Can't find the address " + C.PeerAddress + ".");
  }

  internal void ReceiveControl() {
    while (udp.Available > 0) {
      var ep = new IPEndPoint(IPAddress.Any, 0);
      string json = Dg.OpenCtl(S.Key, udp.Receive(ref ep));
      if (json == null) { S.BadCtl++; continue; }   // not paired with us, or tampered: drop
      if (JsonNode.Parse(json) is not JsonObject m) continue;
      string n = Ps.Str(m["n"]);
      if (Ps.Eq(n, Name)) continue;            // our own broadcast
      // the name goes into the switch script's and the admin setup's command lines: a plain PC name or nothing
      if (C.Peer == "" && !Rules.PcName(n)) { Once("badname", "The other PC's name has characters DeskGlide doesn't accept. Give it a plain name in Windows' Settings.", "error"); continue; }
      if (C.Peer == "") { C.Peer = n; S.Code = ""; SaveConfig(); Say("Paired with " + n + ".", "info"); }
      if (!Ps.Eq(n, C.Peer)) continue;
      if (Ps.Bool(m["adm"])) { AdminPairing(m, ep); continue; }   // pairing the other PC's admin control service: its own messages
      // the other PC wants what was copied here but can't connect in (firewall): connect out to it. Always to the known
      // peer, never an address from a message. ponytail: no replay guard; a replay only makes this PC dial the peer, which needs the key
      if (Ps.Bool(m["rv"])) { if (S.PeerAddr != null) Files.Reverse(S.PeerAddr.ToString(), O.PeerPort + 1, Ps.Str(m["rv"])); continue; }
      long t = Ps.Long(m["t"]); bool quiet = (DateTime.UtcNow - S.PeerSeen).TotalSeconds > 30;
      if (!Rules.Fresh(t, C.PeerT, quiet, Ps.NowMs)) {
        if (quiet) Once("clock", "Ignoring messages from " + n + " that are older than its last ones. If it stays offline here, check the date and time on both PCs.");
        continue;
      }
      C.PeerT = t; S.OkCtl++;   // saved with the next change and when DeskGlide quits
      if (S.PeerAddr == null || !S.PeerAddr.Equals(ep.Address)) { Say("Found " + n + " at " + ep.Address + "."); S.MyMac = Wol.MacToward(ep.Address); }
      S.PeerAddr = ep.Address; S.PeerSeen = DateTime.UtcNow;
      LearnMac(Ps.Str(m["mac"]), ep.Address);
      if (Rules.LearnPeerInputs(C, m)) SaveConfig();
      S.PeerInput = C.PeerIn; S.PeerInputs = C.PeerInputs;
      if (m["as"] != null && Ps.Bool(m["as"]) != C.PeerAdmin) { C.PeerAdmin = Ps.Bool(m["as"]); SaveConfig(); }   // kept: the sign-in screen sends nothing
      S.PeerVer = Ps.Int(m["ver"]); S.PeerScreen = Ps.Bool(m["sn"]) ? Ps.Str(m["sn"]) : n; S.PeerCx = Ps.StrList(m["cx"]);
      if (S.PeerCx.Contains("enc") != C.PeerEnc) { C.PeerEnc = !C.PeerEnc; SaveConfig(); }   // it was updated (or put back): the form it reads
      S.PeerOffer = FileOffer.From(m["fo"]); S.PeerCable = Ps.Bool(m["vc"]); S.PeerClip = ClipOffer.From(m["co"]); S.PeerDrag = Ps.Str(m["dr"]); S.PeerOutCable = Ps.Bool(m["oc"]);
      // remember the address for the next start; only replace it once it went quiet, so a peer on two adapters doesn't flip-flop
      if (S.FixedIp != null && S.FixedIp.Equals(ep.Address)) S.FixedSeen = DateTime.UtcNow;
      else if ((DateTime.UtcNow - S.FixedSeen).TotalSeconds > 10) { C.PeerAddress = ep.Address.ToString(); S.FixedIp = ep.Address; S.FixedSeen = DateTime.UtcNow; SaveConfig(); }
      bool server = Ps.Bool(m["s"]);
      if (server) S.PeerLinks = (m["l"] as JsonArray ?? new JsonArray()).Select(x => Ps.Str(x).Split(' ')).Where(w => w.Length == 3 && Rules.Opp.ContainsKey(w[1]))
                                  .Select(w => new LinkDef { From = w[0], Dir = w[1].ToLowerInvariant(), To = w[2] }).ToList();
      if (Rules.MergeSettings(C, m)) { SaveConfig(); Updated?.Invoke(); }
      // follow the server when where the mouse is changes there (not every message, so a hotkey here isn't undone by a stale one)
      bool sa = Ps.Bool(m["sa"]);
      if (server && !S.Server && !C.Link && sa != S.LastSa) { S.LastSa = sa; if (sa) SetActive("peer", n); else SetActive("me", Name); }
      TakeExtras(m, n);   // alerts, media keys, the mouse kept on one PC (Alerts.cs)
      long hk = Ps.Long(m["hk"]);
      if (hk > S.HkSeen) {   // a hotkey on the other PC
        S.HkSeen = hk; S.Want = null;
        string ha = Ps.Str(m["ha"]);
        if (Ps.Eq(ha, Name)) SetActive("me", S.Screen); else if (ha != "") SetActive("peer", S.PeerScreen);
      }
    }
  }

  // The other PC's elevated setup pairs its admin control service with this PC (SvcPair): answer its ECDH exchange and show the
  // number to compare there; once the user confirmed it there (and the service took the key), keep the service's key.
  void AdminPairing(JsonObject m, IPEndPoint ep) {
    string adm = Ps.Str(m["adm"]), id = Ps.Str(m["id"]), n = Ps.Str(m["n"]);
    byte[] B(string f) { try { return Convert.FromBase64String(Ps.Str(m[f])); } catch { return null; } }
    void Reply(string what, byte[] pub) { SendRaw(new JsonObject { ["n"] = Name, ["adm"] = what, ["id"] = id, ["pub"] = pub == null ? null : Convert.ToBase64String(pub) }.ToJsonString(), ep); }
    if (adm == "commit" || adm == "offer") {   // "offer": the setup of DeskGlide 5.2 to 6.0, which sends its key at once
      if (S.AdminPend == null || S.AdminPend.Id != id) {   // it resends: the same answer each time
        if (S.AdminPend != null && (DateTime.UtcNow - S.AdminPend.At).TotalSeconds < 3) return;   // one new number every 3 s at most, so nobody can draw numbers until one fits
        byte[] theirs = B("pub"), c = B("c"); var p = new SvcPair();
        var n1 = new AdminPending { Id = id, Mine = p.Pub, At = DateTime.UtcNow };
        if (adm == "commit") { if (c == null || c.Length != 32) { p.Dispose(); return; } n1.Commit = c; n1.Pair = p; }
        else { n1.Key = p.Finish(theirs, n1.Mine, theirs, out n1.Check); p.Dispose(); if (n1.Key == null) return; }
        S.AdminPend?.Pair?.Dispose(); S.AdminPend = n1;
        if (n1.Check != null) ShowCheck(n);
      }
      Reply("answer", S.AdminPend.Mine);
    } else if (adm == "reveal" && S.AdminPend != null && id == S.AdminPend.Id) {
      var a = S.AdminPend;
      if (a.Pair != null) {
        byte[] theirs = B("pub"); if (theirs == null || !SvcPair.Commit(theirs).AsSpan().SequenceEqual(a.Commit)) return;   // not the key it promised
        a.Key = a.Pair.Finish(theirs, a.Mine, theirs, out a.Check); if (a.Key == null) return;
        a.Pair.Dispose(); a.Pair = null; ShowCheck(n);
      }
      Reply("shown", null);
    } else if (adm == "done" && S.AdminPend?.Key != null && id == S.AdminPend.Id) {
      byte[] proof; try { proof = Convert.FromBase64String(Ps.Str(m["proof"])); } catch { proof = null; }
      if (proof != null && Dg.Hex(proof) == Dg.Hex(SvcPair.Proof(S.AdminPend.Key, S.AdminPend.Id))) {
        S.AdminKey = S.AdminPend.Key; C.AdminKey = Convert.ToBase64String(S.AdminKey); C.PeerAdmin = true; SaveConfig();
        Say("Admin control on " + n + " is paired with this PC.", "info");
      }
      S.AdminPend = null;
    }
  }
  void ShowCheck(string n) {
    Say("Admin control on " + n + ": check that it shows " + S.AdminPend.Check + ", then confirm there.", "info");
    if (!O.Console) ShowRequested?.Invoke();
  }

  // A ticket the other PC brings when it connects out to here: the transfer then works even if its firewall blocks
  // connections in (company laptops). Whichever way connects first is used. Sent twice: it's UDP.
  string AskReverse() {
    string tk = Files.NewTicket();
    if (S.Key != null && S.PeerAddr != null)
      for (int i = 0; i < 2; i++) {
        byte[] b = Dg.SealCtl(S.Key, new JsonObject { ["n"] = Name, ["rv"] = tk }.ToJsonString(), C.PeerEnc);
        try { udp.Send(b, b.Length, new IPEndPoint(S.PeerAddr, O.PeerPort)); } catch { }
      }
    return tk;
  }

  // ---------- pairing ----------
  const string BadCode = "That code doesn't look right. It has 12 letters and digits, like K7MX-Q2PD-9RTB (8 if the other PC runs an older DeskGlide).";
  public void SetKey(string code) {
    if (!Dg.CodeOk(code)) throw new ArgumentException(BadCode);
    S.Key = Dg.DeriveKey(code); C.Key = Convert.ToBase64String(S.Key);
    C.Peer = ""; S.PeerAddr = null; C.PeerT = 0; C.PeerEnc = false; S.PairStart = DateTime.UtcNow; S.PairErr = ""; S.BadAt = S.BadCtl;
    SaveConfig(); Say("Pairing: waiting for the other PC..."); SendState();
  }
  public void ShowCode() {   // "Show a code": this PC makes the code, the other PC types it
    S.Code = Dg.NewCode(); S.MyAddrs = string.Join("   ", Rules.MyAddresses()); SetKey(S.Code);
  }
  public void PairEntered(string code) {   // the code typed here
    if (!Dg.CodeOk(code)) { S.PairErr = BadCode; return; }
    S.Code = ""; SetKey(code);
  }
  public void Unpair() {
    S.Key = null; C.Key = ""; C.Peer = ""; C.PeerAddress = ""; S.PeerAddr = null; S.FixedIp = null;
    S.Code = ""; S.PairErr = ""; S.UnpairAt = null; S.PeerInput = 0; S.PeerLinks = new();
    C.AdminKey = ""; C.PeerAdmin = false; S.AdminKey = null; C.PeerIn = 0; C.PeerInputs = Ps.Map(); S.PeerInputs = Ps.Map();
    C.PeerMac = ""; C.PeerT = 0; C.PeerEnc = false; S.AddrErr = "";
    SaveConfig(); Say("Unpaired.");
  }
  public bool UnpairArmed { get { return S.UnpairAt != null && (DateTime.UtcNow - S.UnpairAt.Value).TotalSeconds < 5; } }   // the button reads "Click again to unpair"
  public void UnpairClick() {
    if (!UnpairArmed) { S.UnpairAt = DateTime.UtcNow; return; }
    Unpair(); Files.Cancel();
    // admin control has a key of its own: left on, the other PC could go on controlling this one
    if (!Install.Packaged && AdminClient.Installed && !AdminClient.RunElevated("--service-remove", false))
      Say("Admin control is still on, so " + "the other PC can still control this one. Turn it off on the Keyboard & mouse page.", "error");
  }
  public void UseAddress(string text) {   // the other PC's address, typed in the Pairing page or Settings
    string a = Rules.ParseAddress(text);
    if (a == null) { S.AddrErr = "That isn't an address. Type an IP address like 192.168.1.20, or the PC's name."; return; }
    S.AddrErr = "";
    if (!Ps.Eq(a, C.PeerAddress)) { C.PeerAddress = a; S.FixedSeen = DateTime.UtcNow; SaveConfig(); ResolvePeer(); SendState(); }
  }

  // ---------- admin control: one Windows prompt, the rest in that admin window ----------
  public bool AdminInstalled { get { return SvcPipe.Installed; } }
  public string AdminRepair { get; private set; }   // why admin control needs repairing (Rules.AdminRepair), or null
  public void RepairAdmin() {   // one Windows prompt; the admin window closes by itself when it worked
    if (!AdminClient.RunElevated("--service-repair", false)) Say("Admin control: Windows' permission wasn't given.");
  }
  public bool AdminBusy {   // its elevated setup is open and hasn't finished yet
    get {
      bool busy = S.AdminUntil != null && DateTime.UtcNow < S.AdminUntil.Value && S.AdminWant != Rules.SvcOn(S.Svc);
      if (!busy) S.AdminUntil = null;
      return busy;
    }
  }
  // The admin control switch. confirm: shows the text with OK and Cancel, true for OK. Returns a message to show instead
  // (not paired yet), else null.
  public string ToggleAdmin(bool want, Func<string, bool> confirm) {
    if (S.AdminUntil == null && want != Rules.SvcOn(S.Svc)) return AdminSetup(want, confirm);
    return null;
  }
  public string AdminSetup(bool on, Func<string, bool> confirm) {
    string args;
    if (on) {
      var addr = S.PeerAddr ?? S.FixedIp;
      if (S.Key == null || C.Peer == "" || addr == null) return "Pair with " + PeerLabel + " first, and keep DeskGlide running on both PCs.";
      if (!confirm(Rules.AdminSetupText(true, PeerLabel))) return null;
      args = "--service-setup --setup-key " + Convert.ToBase64String(S.Key) + " --setup-peer " + addr + " --setup-peer-name " + C.Peer + " --name " + Name + " --peer-port " + O.PeerPort;
    } else {
      if (!confirm(Rules.AdminSetupText(false, PeerLabel))) return null;
      args = "--service-remove";
    }
    if (AdminClient.RunElevated(args, false)) { S.AdminWant = on; S.AdminUntil = DateTime.UtcNow.AddMinutes(3); }
    else Say("Admin control: Windows' permission wasn't given.");
    return null;
  }
}
