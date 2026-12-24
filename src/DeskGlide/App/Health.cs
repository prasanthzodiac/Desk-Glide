using System.Linq;

namespace DeskGlide;

// A line of the window's Health list (Home). Color: good, warn, bad or off. Detail: the full status text (the tooltip).
// Fix: what its button does ("wake", "firewall", "monitor", "cable", "update", "admin"), FixText its label; null = no button.
public class HealthRow { public string Area, Color, Text, Detail = "", Fix, FixText; }

public static partial class Rules {
  // One line per area, from the same state and status texts as the pages. Cheap: it runs with every refresh of the window.
  public static List<HealthRow> Health(string me, Config cfg, AppState s, bool paired, bool online, DateTime now, bool adminInstalled = false, bool adminBusy = false, string adminRepair = null) {
    string peer = Has(cfg.Peer) ? cfg.Peer : "the other PC";
    var o = new List<HealthRow>();
    HealthRow Row(string area, string color, string text, string detail = "") { var r = new HealthRow { Area = area, Color = color, Text = text, Detail = detail ?? "" }; o.Add(r); return r; }

    // the connection: found, and how good the link is
    var l = s.Link; bool up = l != null && l.Up;
    if (!paired) Row("Connection", "off", "Not paired yet: use the Pairing page.");
    else if (online) {
      if (up && l.Rtt >= 0) { string q = LinkQuality(l.Rtt, l.Jitter, l.Loss); Row("Connection", q == "Good" ? "good" : q == "Fair" ? "warn" : "bad", "Online, " + q.ToLowerInvariant() + " link (" + Math.Round(l.Rtt) + " ms)"); }
      else Row("Connection", "good", "Online");
    } else if ((now - s.WakeAt).TotalSeconds < 120) Row("Connection", "warn", "Waking " + peer + "...", "It needs Wake-on-LAN turned on in its BIOS and network adapter.");
    else {
      var r = Row("Connection", "bad", s.PeerSeen == DateTime.MinValue ? "Can't find " + peer : peer + " is offline",
        "Check that " + peer + " is on, running DeskGlide and on the same network. If it is, Windows Firewall may block DeskGlide on one of the PCs. If you unpaired it there, click Unpair on the Pairing page here too, then pair again.");
      if (Wol.ParseMac(cfg.PeerMac) != null) { r.Fix = "wake"; r.FixText = "Wake " + peer; }
      else { r.Fix = "firewall"; r.FixText = "Allow DeskGlide in Windows Firewall"; }
    }

    // keyboard and mouse
    const string K = "Keyboard & mouse";
    string ls = LinkStatus(me, cfg, paired, online, s.PeerVer, l, s.Synergy, s.Svc);
    bool svcOn = SvcOn(s.Svc), kmHere = Eq(cfg.KmHost, me);
    if (!cfg.Link) Row(K, "off", "Off: another app shares them", ls);
    else if (!paired) Row(K, "off", "Pair first", ls);
    else if (!Has(cfg.KmHost)) Row(K, "warn", "Choose the PC they're plugged into", ls);
    else if (s.Synergy) Row(K, "bad", "Another sharing app is running: quit it", ls);
    else if (svcOn) Row(K, kmHere ? "bad" : s.Svc["up"] == "1" ? "good" : "warn", kmHere ? "Admin control holds them: turn it off" : s.Svc["up"] == "1" ? "Connected (admin control)" : "Waiting for " + peer, ls);
    else if (online && s.PeerVer < 5) Row(K, "bad", "Update DeskGlide on " + peer, ls);
    else if (l != null && (Has(l.VersionMsg) || Has(l.InjectError))) Row(K, "bad", "Not working: see the Keyboard & mouse page", ls);
    else if (up && (s.Stay || s.PeerStay)) {
      var r = Row(K, "warn", "The mouse stays on " + ((s.Stay ? l.Active : !l.Controlled) ? peer : "this PC"), ls);
      if (s.Stay) { r.Fix = "stay"; r.FixText = "Let the mouse cross"; }
    }
    else if (up) Row(K, "good", l.Active ? "On " + peer : l.Controlled ? "In use from " + peer : "Connected", ls);
    else Row(K, "warn", l == null ? "Starting..." : "Waiting for " + peer, ls);

    // the monitor: DDC/CI answers, both inputs known
    var plan = SwitchPlan(s.Mons, cfg.MonOff, s.PeerInputs, s.PeerInput);
    if (!paired) Row("Monitor", "off", "Pair first");
    else if (cfg.Paused) Row("Monitor", "off", "Paused");
    else if (!cfg.Monitor) { var r = Row("Monitor", "warn", "Doesn't follow the mouse"); r.Fix = "monitor"; r.FixText = "Turn on Monitor follows mouse"; }
    else if (s.Mons.Count == 0) Row("Monitor", "off", "No monitor DeskGlide can talk to");
    else if (s.Ddc == false) Row("Monitor", "bad", "Doesn't answer: turn on DDC/CI in its menu");
    else if (s.Mons.All(m => cfg.MonOff.Any(x => Eq(x, m.Id)))) Row("Monitor", "off", "No monitor is set to switch");
    else if (plan.Count == 0) Row("Monitor", "warn", "Show " + peer + " on the monitor once", "DeskGlide learns each PC's input while that PC is on screen.");
    else if (s.MonErr) Row("Monitor", "bad", "The last switch didn't work", s.MonMsg);
    else if (MyInput(cfg) == 0) Row("Monitor", "warn", "Show this PC on the monitor once", "DeskGlide learns each PC's input while that PC is on screen.");
    else Row("Monitor", "good", "Follows the mouse");

    // sound and microphone
    bool hpHere = Eq(cfg.Hp, me), hpThere = Has(cfg.Hp) && Eq(cfg.Hp, cfg.Peer);
    string aw = OutWarning(s.OutCable, s.OutName, online && s.PeerOutCable, peer, cfg.Audio);
    string at = aw != "" ? aw : AudioStatus(me, cfg, paired, online, s.Active, s.PeerVer);
    if (!paired || cfg.Paused || Eq(cfg.Audio, "off")) Row("Sound", "off", !paired ? "Pair first" : cfg.Paused ? "Paused" : "Off", at);
    else if (!hpHere && !hpThere) Row("Sound", "warn", "Choose where your headphones are", at);
    else if (aw != "") Row("Sound", "bad", "Windows plays it into VB-Cable", at);
    else if (!online) Row("Sound", "off", "Waiting for " + peer, at);
    else if (s.PeerVer < 4) Row("Sound", "bad", "Update DeskGlide on " + peer, at);
    else Row("Sound", "good", hpHere ? "In the headphones here" : "In the headphones on " + peer, at);

    string mt = MicStatus(me, cfg, paired, online, s.Active, s.PeerVer, s.PeerCable, s.Cable);
    if (!paired || cfg.Paused || Eq(cfg.Mic, "off")) Row("Microphone", "off", !paired ? "Pair first" : cfg.Paused ? "Paused" : "Off", mt);
    else if (!hpHere && !hpThere) Row("Microphone", "warn", "Choose where your headphones are", mt);
    else if (hpThere && s.Cable < 0) { var r = Row("Microphone", "bad", "Install VB-Cable on this PC", mt); r.Fix = "cable"; r.FixText = "Get VB-Cable"; }
    else if (!online) Row("Microphone", "off", "Waiting for " + peer, mt);
    else if (s.PeerVer < 4) Row("Microphone", "bad", "Update DeskGlide on " + peer, mt);
    else if (hpHere && !s.PeerCable) Row("Microphone", "bad", "Install VB-Cable on " + peer, mt);
    else Row("Microphone", "good", hpHere ? "Goes to " + peer : "Comes from " + peer, mt);

    // files: the last transfer
    if (!cfg.Files) Row("Files", "off", "Off");
    else if (!paired) Row("Files", "off", "Pair first");
    else if (s.FileErr) Row("Files", "bad", "The last copy didn't work", s.FileMsg);
    else Row("Files", "good", "Ready", s.FileMsg != "" ? s.FileMsg : "Copy files on one PC, paste them on the other.");

    // admin control (optional, so off is grey)
    string ad = AdminStatus(me, cfg, s.Svc, adminInstalled, adminBusy, s.AdminWant, s.AdminKey != null);
    if (adminBusy) Row("Admin control", "warn", "Finish in the admin window", ad);
    else if (adminRepair != null) { var r = Row("Admin control", "bad", adminRepair, "Repair puts this DeskGlide in as the service again, after one Windows prompt. Its pairing is kept."); r.Fix = "admin"; r.FixText = "Repair admin control"; }
    else if (svcOn) Row("Admin control", "good", "On", ad);
    else if (kmHere) Row("Admin control", cfg.PeerAdmin ? (s.AdminKey != null ? "good" : "bad") : "off", cfg.PeerAdmin ? (s.AdminKey != null ? "On at " + peer : "Not paired: turn it off and on at " + peer) : "Off (optional)", ad);
    else if (s.Svc != null) Row("Admin control", "bad", "Not paired: turn it off and on again", ad);
    else if (adminInstalled) Row("Admin control", "bad", "Doesn't answer: turn it off and on again", ad);
    else Row("Admin control", "off", "Off (optional)", ad);

    // updates: this PC's, then whether the other PC still runs 5.x
    if (Has(s.UpdMsg)) Row("Updates", "bad", "The update didn't install", s.UpdMsg);
    else if (s.Upd != null && s.Upd.Stage == "get") Row("Updates", "warn", "Downloading DeskGlide " + s.Newer?.Ver + "...");
    else if (s.Newer != null) { var r = Row("Updates", "warn", "DeskGlide " + s.Newer.Ver + " is available"); r.Fix = "update"; r.FixText = "Install DeskGlide " + s.Newer.Ver; }
    else if (online && !s.PeerCx.Contains("log")) Row("Updates", "warn", peer + " runs DeskGlide 5: update it there");
    else if (cfg.UpdateAt == 0) Row("Updates", "off", "Not checked yet");
    else Row("Updates", "good", "Up to date");
    return o;
  }

  // Admin control needs repairing (Health's fix "admin"): why, in plain words, or null. five: DeskGlide 5's compiled
  // DeskGlideService.exe is still there; svc/svcWrite: the installed DeskGlide.exe's version and file time (null: none);
  // answers: its pipe replied. Same version but an older file = an earlier build (test builds keep 6.0.0). Never offered
  // for a service newer than this app: that would go back.
  public static string AdminRepair(bool installed, bool five, bool answers, Version svc, DateTime svcWrite, Version app, DateTime appWrite) {
    if (!installed) return null;
    if (five) return "DeskGlide 5's service is still installed";
    if (svc != null && app != null && (svc < app || (svc == app && svcWrite < appWrite.AddMinutes(-1)))) return "The service is an older DeskGlide (" + svc.ToString(3) + ")";
    return answers ? null : "The service doesn't answer";
  }
}
