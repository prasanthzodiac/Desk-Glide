using System.Linq;

namespace DeskGlide;

// The monitor follows the mouse: DDC/CI input switching, learning each PC's input per monitor, checking the switch worked.
public partial class AppCore {
  internal void RefreshMonitors() {   // not while one is off the desktop: Windows doesn't list it then
    if (Dg.Detached) return;
    S.Mons = Dg.ListMonitors().Select(l => l.Split('\t')).Select(a => new MonInfo { Id = a[0], Path = a[1], Name = a.Length > 2 && a[2] != "" ? a[2] : "Monitor" }).ToList();
  }
  public List<PlanItem> SwitchPlan() { return Rules.SwitchPlan(S.Mons, C.MonOff, S.PeerInputs, S.PeerInput); }   // empty: the "Switch now" button is off

  public void SwitchMonitor() {   // to the other PC; also the "Switch now" button
    AutoWake();   // it sleeps: wake it first (a monitor switched to a sleeping PC shows nothing)
    var had = S.Mons; RefreshMonitors(); if (S.Mons.Count == 0) S.Mons = had;   // one plugged in or out since the last look
    var plan = SwitchPlan();
    if (plan.Count == 0) { S.MonMsg = "Can't switch yet: " + PeerLabel + "'s input isn't known, or no monitor is set to switch. Show " + PeerLabel + " on the monitor once."; S.MonErr = true; Say(S.MonMsg); return; }
    S.MonErr = false;
    if (O.DryRun) {
      foreach (var p in plan) {
        Say("dry run: would switch " + p.Name + " to input " + p.To);
        if (C.Detach) { string r = Dg.Detach(p.Path, true); Say("dry run: taking " + p.Name + " off this PC's desktop " + (!string.IsNullOrEmpty(r) ? "would not work: " + r : "would work")); }
      }
      S.MonMsg = "Dry run: would switch " + string.Join(", ", plan.Select(p => p.Name + " to " + Rules.InputName(p.To))) + "."; return;
    }
    var done = plan.Where(p => Dg.SetInputOn(p.Id, (uint)p.To)).ToList();
    var bad = plan.Except(done).ToList();
    if (done.Count > 0) {
      Say("Monitor -> " + string.Join(", ", done.Select(p => p.Id + " input " + p.To))); S.MonMsg = "Switched " + string.Join(", ", done.Select(p => p.Name + " to " + Rules.InputName(p.To))) + ".";
      foreach (var p in done) p.From = C.Inputs.TryGetValue(p.Id, out int f) ? f : 0;
      S.Verify = new Verify { At = DateTime.UtcNow.AddSeconds(2), Items = done, Tries = 1, Active = S.Active };
    }
    if (bad.Count > 0) { S.MonErr = true; S.MonMsg = string.Join(", ", bad.Select(p => p.Name)) + " did not accept the switch to " + PeerLabel + "."; Say(S.MonMsg, "error"); }
  }

  // The mouse came back because the other PC went away (shut down, asleep, crashed): it can't switch the monitor back, so
  // this PC tries. Some monitors only listen to the PC they show; those need their input button.
  void TakeMonitors() {
    foreach (var kv in C.Inputs) {
      if (C.MonOff.Any(x => Ps.Eq(x, kv.Key)) || (S.PeerInputs.Count > 0 && !S.PeerInputs.ContainsKey(kv.Key))) continue;
      if (O.DryRun) Say("dry run: would take " + kv.Key + " back to input " + kv.Value);
      else if (Dg.SetInputOn(kv.Key, (uint)kv.Value)) Say(PeerLabel + " is gone: monitor " + kv.Key + " back to input " + kv.Value);
    }
  }

  void CheckSwitch() {   // 2 s after a switch: did the monitors really change? retry once, then tell the user
    var v = S.Verify;
    if (v == null || DateTime.UtcNow < v.At) return;
    S.Verify = null;
    if (S.Active != v.Active) return;   // the mouse moved again meanwhile
    // still on this PC's input; no answer counts as switched (many monitors don't answer an input they don't show)
    var stuck = v.Items.Where(p => p.From != 0 && Dg.GetInputOf(p.Id) == p.From).ToList();
    if (C.Detach) foreach (var p in v.Items.Except(stuck)) { string r = Dg.Detach(p.Path, false); Say(!string.IsNullOrEmpty(r) ? "Couldn't take " + p.Name + " off this PC's desktop: " + r : "Took " + p.Name + " off this PC's desktop."); }
    if (stuck.Count == 0) return;
    string names = string.Join(", ", stuck.Select(p => p.Name));
    if (v.Tries < 2) {
      Say(names + " still shows this PC, trying again.");
      foreach (var p in stuck) Dg.SetInputOn(p.Id, (uint)p.To);
      v.Items = stuck; v.At = DateTime.UtcNow.AddSeconds(2); v.Tries++; S.Verify = v;
    } else {
      S.MonErr = true;
      S.MonMsg = names + " didn't accept the switch to " + PeerLabel + ". Check that DDC/CI is on in the monitor's menu. Some monitors only accept it with the input set to manual, not auto.";
      Say(names + " didn't accept the switch to " + PeerLabel + ".", "error");
    }
  }

  void ReattachMonitors() {
    if (!Dg.Detached) return;
    string r = Dg.Reattach();
    if (!string.IsNullOrEmpty(r)) Say("Couldn't put the monitors back on this PC's desktop: " + r + ". Press Win+P and choose Extend.", "error"); else Say("Put the monitors back on this PC's desktop.");
  }

  public void TestMonitor() {   // read-only: says what would happen
    string peer = PeerLabel; RefreshMonitors();
    if (S.Mons.Count == 0) { S.MonErr = true; S.MonMsg = "Windows lists no monitor that DeskGlide can talk to."; return; }
    var lines = new List<string>();
    foreach (var m in S.Mons) {
      int v = Dg.GetInputOf(m.Id), to = SwitchPlan().Find(p => p.Id == m.Id)?.To ?? 0;
      if (v < 0) { lines.Add(m.Name + " didn't answer: turn on DDC/CI in its on-screen menu."); continue; }
      string line = m.Name + " answers and shows " + Rules.InputName(v) + (C.Inputs.TryGetValue(m.Id, out int mine) && v == mine ? " (this PC)" : v == to ? " (" + peer + ")" : "") + ".";
      if (C.MonOff.Any(x => Ps.Eq(x, m.Id))) line += " It stays put when the mouse moves.";
      else if (to != 0) line += " When the mouse moves to " + peer + ", it switches to " + Rules.InputName(to) + ".";
      else line += " Show " + peer + " on it once so DeskGlide learns its input.";
      lines.Add(line);
    }
    S.MonErr = lines.Any(l => l.Contains("didn't answer")); S.Ddc = !lines.All(l => l.Contains("didn't answer"));
    S.MonMsg = string.Join("\n", lines) + (!C.Monitor ? "\nMonitor follows mouse is off, so nothing switches by itself." : "");
  }

  // Learn this PC's monitor input while it is on screen (retry if the monitor still shows the other PC)
  void LearnInput(DateTime now) {
    if (S.Active != "me" || S.InputOk || (now - S.ActiveSince).TotalSeconds < 3 || (now - S.ReadAt).TotalSeconds < 10) return;
    S.ReadAt = now; bool answered = false, changed = false;
    if (S.Mons.Count == 0) return;   // none listed (a laptop's own screen, one just switched away): nothing was asked
    foreach (var m in S.Mons) {   // one input per monitor; a monitor still showing the other PC is asked again later
      int v = Dg.GetInputOf(m.Id); if (v < 0) continue;
      answered = true;
      if (v == Rules.PeerInputOf(S.PeerInputs, S.PeerInput, m.Id)) continue;
      S.InputOk = true;
      if (!C.Inputs.TryGetValue(m.Id, out int had) || had != v) { C.Inputs[m.Id] = v; changed = true; Say("This PC is on input " + v + " of " + m.Name + "."); }
    }
    // a monitor busy waking or switching misses a question now and then: only three in a row count
    if (answered) { S.Ddc = true; S.DdcMiss = 0; } else if (++S.DdcMiss >= 3) S.Ddc = false;
    if (S.DdcMiss >= 3) Once("ddc", "The monitor does not answer DDC/CI. Turn on DDC/CI in the monitor's menu.", "error");
    int first = S.Mons.Count > 0 && C.Inputs.TryGetValue(S.Mons[0].Id, out int f0) ? f0 : 0;   // 'i' for DeskGlide 3 peers and the setup guide
    if (first != 0 && first != C.Input) { C.Input = first; changed = true; }
    if (changed) { SaveConfig(); SendState(); }
  }
}
