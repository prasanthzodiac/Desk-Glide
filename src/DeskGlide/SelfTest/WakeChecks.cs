using System.Linq;

namespace DeskGlide;

// Wake-on-LAN (packet bytes, MAC parsing, when to wake, where to send; nothing is sent) and the window's Health list rows
public static partial class SelfTest {
  static void WakeChecks() {
    // MAC addresses
    var mac = Wol.ParseMac("00-1A-2b-3C-4d-5E");
    Check(mac != null && Wol.MacText(mac) == "00-1A-2B-3C-4D-5E", "MAC: dashes, any case, normalized");
    Check(Wol.MacText(Wol.ParseMac("00:1a:2b:3c:4d:5e")) == "00-1A-2B-3C-4D-5E" && Wol.MacText(Wol.ParseMac(" 001A2B3C4D5E ")) == "00-1A-2B-3C-4D-5E", "MAC: colons and bare hex");
    Check(new[] { null, "", "00-1A-2B-3C-4D", "00-1A-2B-3C-4D-5E-6F", "00-1A-2B-3C-4D-5G", "001-A2B-3C4-D5E", "00-00-00-00-00-00", "FF-FF-FF-FF-FF-FF", "01-00-5E-00-00-01" }
      .All(s => Wol.ParseMac(s) == null), "MAC: rejects short, long, non-hex, odd grouping, empty, broadcast and multicast");
    Check(Wol.MacText(new byte[] { 0, 0, 0, 0, 0, 0 }) == "" && Wol.MacText(null) == "" && Wol.MacText(new byte[5]) == "", "MAC: no text for an unusable one");

    // the magic packet: 6 x 0xFF, then the MAC 16 times
    var p = Wol.Packet(mac);
    Check(p.Length == 102 && p.Take(6).All(b => b == 0xFF), "magic packet: 102 bytes, 6 x 0xFF first");
    Check(Enumerable.Range(0, 16).All(r => p.Skip(6 + r * 6).Take(6).SequenceEqual(mac)), "magic packet: the MAC 16 times");

    // when to wake: on, MAC known, unseen for over 30 s, at most once a minute
    var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc); string m = "00-1A-2B-3C-4D-5E";
    Check(Wol.Due(true, m, DateTime.MinValue, DateTime.MinValue, now), "wake: never seen since start");
    Check(Wol.Due(true, m, now.AddSeconds(-31), DateTime.MinValue, now) && !Wol.Due(true, m, now.AddSeconds(-30), DateTime.MinValue, now) && !Wol.Due(true, m, now.AddSeconds(-5), DateTime.MinValue, now), "wake: only after 30 s unseen");
    Check(!Wol.Due(true, m, DateTime.MinValue, now.AddSeconds(-59), now) && Wol.Due(true, m, DateTime.MinValue, now.AddSeconds(-60), now), "wake: at most once a minute");
    Check(!Wol.Due(false, m, DateTime.MinValue, DateTime.MinValue, now) && !Wol.Due(true, "", DateTime.MinValue, DateTime.MinValue, now) && !Wol.Due(true, "junk", DateTime.MinValue, DateTime.MinValue, now), "wake: not when switched off or the MAC is unknown");

    // where to send it
    var ip = new[] { IPAddress.Parse("192.168.1.20"), IPAddress.Parse("10.0.0.5"), IPAddress.Parse("127.0.0.1") };
    var mask = new[] { IPAddress.Parse("255.255.255.0"), IPAddress.Parse("255.255.0.0"), IPAddress.Parse("255.0.0.0") };
    var t = Wol.Targets(IPAddress.Parse("192.168.1.30"), ip, mask);
    Check(t.Count == 2 && t.All(x => x.From.Equals(ip[0])) && t[0].To.Equals(IPAddress.Broadcast) && t[1].To.Equals(IPAddress.Parse("192.168.1.255")), "wake: out of the adapter facing it, limited and subnet broadcast");
    t = Wol.Targets(IPAddress.Parse("10.0.200.7"), ip, mask);
    Check(t.Count == 2 && t[1].To.Equals(IPAddress.Parse("10.0.255.255")), "wake: subnet broadcast follows the adapter's mask");
    t = Wol.Targets(IPAddress.Parse("100.101.5.7"), ip, mask);
    Check(t.Count == 2 && t[0].From == null && t[0].To.Equals(IPAddress.Broadcast) && t[1].To.Equals(IPAddress.Parse("100.101.5.255")), "wake: routed address: limited broadcast and its /24");
    t = Wol.Targets(null, ip, mask);
    Check(t.Count == 1 && t[0].From == null && t[0].To.Equals(IPAddress.Broadcast), "wake: no address known: limited broadcast only");

    // the other PC announces its MAC in the state message; 5.x sends none
    var st = new AppState { MyMac = m }; var cf = new Config { Peer = "PC-B" };
    Check(Ps.Str(Json(Rules.StateJson(cf, st, "PC-A"))["mac"]) == m, "state message carries this PC's MAC");
    Check(new Config().Wake && new Config().PeerMac == "", "wake on by default, no MAC yet");

    // Health rows
    HealthRow R(List<HealthRow> rows, string area) { return rows.First(r => r.Area == area); }
    var areas = new[] { "Connection", "Keyboard & mouse", "Monitor", "Sound", "Microphone", "Files", "Admin control", "Updates" };
    var c = new Config { Peer = "PC-B", Link = true, KmHost = "PC-A", Hp = "PC-A", Audio = "follow", Mic = "off", Monitor = true, Input = 15, UpdateAt = 1 };
    var s = new AppState { PeerVer = 5, PeerCx = new() { "log" }, PeerInput = 17, Cable = -1, PeerCable = true, PeerSeen = now.AddSeconds(-1), Ddc = true,
      Link = new Link { Up = true }, Mons = new() { new MonInfo { Id = "MSI4CE8", Name = "MSI" } } };
    var h = Rules.Health("PC-A", c, s, true, true, now);
    Check(h.Select(r => r.Area).SequenceEqual(areas) && h.All(r => r.Text != ""), "health: one row per area, in order, each with a text");
    Check(R(h, "Connection").Color == "good" && R(h, "Keyboard & mouse").Color == "good" && R(h, "Monitor").Color == "good" && R(h, "Sound").Color == "good" && R(h, "Files").Color == "good" && R(h, "Updates").Color == "good", "health: all well");
    Check(R(h, "Microphone").Color == "off" && R(h, "Admin control").Color == "off" && h.All(r => r.Fix == null), "health: off is grey, no fix buttons when all is well");
    Check(R(h, "Keyboard & mouse").Detail == Rules.LinkStatus("PC-A", c, true, true, 5, s.Link, false), "health: the full status text as detail");

    // offline: wake when its MAC is known, else the firewall
    s.PeerSeen = now.AddMinutes(-5); h = Rules.Health("PC-A", c, s, true, false, now);
    Check(R(h, "Connection").Color == "bad" && R(h, "Connection").Fix == "firewall" && R(h, "Sound").Color == "off", "health: offline, no MAC: firewall fix");
    c.PeerMac = m; h = Rules.Health("PC-A", c, s, true, false, now);
    Check(R(h, "Connection").Fix == "wake" && R(h, "Connection").FixText == "Wake PC-B", "health: offline with a MAC: wake fix");
    s.WakeAt = now.AddSeconds(-10); h = Rules.Health("PC-A", c, s, true, false, now);
    Check(R(h, "Connection").Color == "warn" && R(h, "Connection").Text.StartsWith("Waking PC-B") && R(h, "Connection").Fix == null, "health: waking");

    // monitor, microphone, files, admin control and updates going wrong
    c.Monitor = false; h = Rules.Health("PC-A", c, s, true, true, now);
    Check(R(h, "Monitor").Color == "warn" && R(h, "Monitor").Fix == "monitor", "health: monitor follows mouse off: turn-on fix");
    c.Paused = true; Check(R(Rules.Health("PC-A", c, s, true, true, now), "Monitor").Text == "Paused", "health: paused, so the monitor row doesn't say it follows"); c.Paused = false;
    c.Monitor = true; s.Ddc = false; Check(R(Rules.Health("PC-A", c, s, true, true, now), "Monitor").Color == "bad", "health: DDC/CI not answering");
    s.Ddc = true; s.PeerInput = 0; Check(R(Rules.Health("PC-A", c, s, true, true, now), "Monitor").Color == "warn", "health: the other PC's input unknown");
    s.PeerInput = 17; c.Hp = "PC-B"; c.Mic = "follow"; h = Rules.Health("PC-A", c, s, true, true, now);
    Check(R(h, "Microphone").Color == "bad" && R(h, "Microphone").Fix == "cable", "health: microphone needs VB-Cable here: fix opens its page");
    s.FileErr = true; s.FileMsg = "Couldn't get the files: refused"; h = Rules.Health("PC-A", c, s, true, true, now);
    Check(R(h, "Files").Color == "bad" && R(h, "Files").Detail == s.FileMsg, "health: last transfer failed");
    s.Svc = Rules.SvcState("ok enabled=1 paired=0"); c.KmHost = "PC-B";
    Check(R(Rules.Health("PC-A", c, s, true, true, now), "Admin control").Color == "bad", "health: admin service not paired");
    Check(R(Rules.Health("PC-A", c, s, true, true, now, false, true), "Admin control").Color == "warn", "health: admin setup open");
    var rp = R(Rules.Health("PC-A", c, s, true, true, now, true, false, "The service doesn't answer"), "Admin control");
    Check(rp.Color == "bad" && rp.Fix == "admin" && rp.Text == "The service doesn't answer", "health: admin control needs repair: fix button");
    Version v6 = new(6, 0, 0, 0), v61 = new(6, 1, 0, 0); DateTime t0 = now.AddDays(-1);
    Check(Rules.AdminRepair(false, false, false, null, t0, v6, now) == null, "repair: not installed, nothing to repair");
    Check(Rules.AdminRepair(true, true, true, null, t0, v6, now) == "DeskGlide 5's service is still installed", "repair: DeskGlide 5's compiled service");
    Check(Rules.AdminRepair(true, false, true, v6, now, v61, now) == "The service is an older DeskGlide (6.0.0)", "repair: older version");
    Check(Rules.AdminRepair(true, false, true, v6, t0, v6, now) != null && Rules.AdminRepair(true, false, true, v6, now.AddSeconds(-30), v6, now) == null, "repair: same version, earlier build (a minute's slack)");
    Check(Rules.AdminRepair(true, false, true, v61, t0, v6, now) == null && Rules.AdminRepair(true, false, true, v6, now.AddDays(1), v6, now) == null, "repair: never for a newer service");
    Check(Rules.AdminRepair(true, false, false, v6, now, v6, now) == "The service doesn't answer" && Rules.AdminRepair(true, false, true, v6, now, v6, now) == null, "repair: not answering; all well");
    s.Newer = new NewerRelease { Ver = "6.1" }; h = Rules.Health("PC-A", c, s, true, true, now);
    Check(R(h, "Updates").Color == "warn" && R(h, "Updates").Fix == "update", "health: update available: install fix");
    s.Newer = null; s.PeerCx = new(); Check(R(Rules.Health("PC-A", c, s, true, true, now), "Updates").Text.Contains("DeskGlide 5"), "health: the other PC still on 5.x");
    h = Rules.Health("PC-A", new Config(), new AppState(), false, false, now);
    Check(h.Count == areas.Length && R(h, "Connection").Color == "off" && R(h, "Sound").Color == "off" && R(h, "Monitor").Color == "off", "health: not paired yet");
  }
}
