using System.Globalization;
using System.Linq;

namespace DeskGlide;

// DeskGlide Link: its parts one by one, then two engines over loopback UDP with NoInject (the receiver records what it
// would inject; nothing reaches this PC's keyboard or mouse)
public static partial class SelfTest {
  static readonly Mon[] One = { new Mon(0, 0, 1920, 1080, 96) };
  static readonly Mon[] Two = { new Mon(0, 0, 2560, 1440, 144), new Mon(2560, 180, 4480, 1260, 96) };   // 1440p at 150% and a lower 1080p on its right
  static string latMove = "", latKey = "", hot = ""; static double rtt, lossMs, backMs, recMs; static int jumps;   // the summary lines

  static void LinkChecks() {
    string se = null;   // send errors: the first one, then "works again" once, not one every few seconds while the network is down
    Check(Link.SendNote(ref se, null) == null && Link.SendNote(ref se, "unreachable") == "can't send: unreachable" && Link.SendNote(ref se, "unreachable") == null
      && Link.SendNote(ref se, "other") == null && Link.SendNote(ref se, null) == "sending works again" && Link.SendNote(ref se, null) == null, "send errors logged once, then once when sending works");
    // packets: the header (version included) is authenticated; tampering, another key or a cut packet is refused
    byte[] lk = Dg.SessionKey(Pk, "link", Seq(1, 16)), nonce = Seq(1, 8), body = { 72, 1, 2, 3 };
    byte[] p = LinkProto.Seal(lk, 1, nonce, body, 4, LinkProto.Version);
    byte[] o = LinkProto.Open(lk, p, p.Length, out int ver, out int kind, out byte[] nn);
    Check(o != null && Dg.Hex(o) == "48010203" && ver == LinkProto.Version && kind == 1 && H(nn) == H(nonce) && p.Length <= 12 + 4 + Dg.CryptoOverhead, "link packet round trip");
    foreach (int i in new[] { 2, 3, 5, 20, p.Length - 1 }) { var t = (byte[])p.Clone(); t[i] ^= 1; Check(LinkProto.Open(lk, t, t.Length, out ver, out kind, out nn) == null, "tampered link byte " + i + " accepted"); }
    Check(LinkProto.Open(Pk, p, p.Length, out ver, out kind, out nn) == null && LinkProto.Open(lk, p, 40, out ver, out kind, out nn) == null, "link packet: other key or cut short accepted");
    byte nv = LinkProto.Version + 1; var p2 = LinkProto.Seal(lk, 0, nonce, body, 4, nv);
    Check(LinkProto.Open(lk, p2, p2.Length, out ver, out kind, out nn) != null && ver == nv, "version byte authenticated and readable");
    Check(M(LinkProto.VersionText(nv, "PC-B"), "Update DeskGlide on this PC") && M(LinkProto.VersionText(0, "PC-B"), "Update DeskGlide on PC-B"), "version mismatch: says which PC to update");
    // game mode: float deltas, whole pixels out, the remainder kept
    var co = new Coalescer(); for (int i = 0; i < 3; i++) co.Add(0.4, -0.4);
    Check(co.Take(out int dx, out int dy) && dx == 1 && dy == -1 && Math.Abs(co.X - 0.2) < 1e-9 && Math.Abs(co.Y + 0.2) < 1e-9, "coalesce: whole pixels out, remainder kept");
    Check(!co.Take(out dx, out dy), "coalesce: nothing yet");
    co.Add(0.85, 0); Check(co.Take(out dx, out dy) && dx == 1 && dy == 0, "coalesce: remainder carried into the next packet");
    // modifiers: the full bitmap, the receiver's corrections, AltGr's fake LCtrl
    Check(KeyMap.Apply(0, 0xA5, false) == 0x20 && KeyMap.Apply(0x20, 0xA5, true) == 0 && KeyMap.Apply(5, 0x41, false) == 5, "modifier bitmap");
    Check(string.Join(",", KeyMap.Reconcile(0x05, 0x02)) == "256,1,258" && KeyMap.Reconcile(0x11, 0x11).Count == 0, "modifiers reconciled: press LShift, release RShift, press LCtrl");
    Check(KeyMap.FakeCtrl(0xA2, 0x21D) && !KeyMap.FakeCtrl(0xA2, 0x1D) && !KeyMap.FakeCtrl(0xA5, 0x38), "AltGr: only the fake LCtrl dropped");
    Check(KeyMap.HotMods(0x24) == 3 && KeyMap.HotMods(0x41) == 12, "modifier bits to hotkey modifiers");
    // release-all: everything injected and not released comes back
    var hd = new Held(); hd.Key(0x2A, false); hd.Key(0x11D, false); hd.Key(0x1E, false); hd.Key(0x1E, true); hd.Key(0x10013, false); hd.Button(0, true); hd.Button(3, true); hd.Button(0, false); hd.Button(4, true);
    Check(hd.Mods() == 0x09, "held modifiers: LShift and RCtrl");
    Check(string.Join(",", hd.TakeKeys().OrderBy(x => x)) == "42,285,65555" && string.Join(",", hd.TakeButtons()) == "3,4" && hd.TakeKeys().Count == 0 && hd.Mods() == 0, "release-all, then nothing held");
    // edges: per-monitor layout in physical pixels, DPI, dead zones
    Check(Math.Abs(Geo.Leave(One, 1919, 540, 3, 0, 'r', 8) - 540.5 / 1080) < 1e-9, "leaves the right edge halfway down");
    Check(Geo.Leave(One, 1919, 540, -3, 0, 'r', 8) < 0 && Geo.Leave(One, 1918, 540, 3, 0, 'r', 8) < 0 && Geo.Leave(One, 1919, 540, 3, 0, 'l', 8) < 0, "no crossing: moving back, not at the edge, other edge");
    Check(Geo.Leave(One, 1919, 4, 3, 0, 'r', 8) < 0 && Geo.Leave(One, 1919, 1075, 3, 0, 'r', 8) < 0 && Geo.Leave(One, 1919, 8, 3, 0, 'r', 8) > 0, "corner dead zones");
    Check(Geo.Leave(Two, 2559, 700, 5, 0, 'r', 8) < 0 && Math.Abs(Geo.Leave(Two, 4479, 700, 5, 0, 'r', 8) - 700.5 / 1440) < 1e-9, "between monitors is not an edge; the outer one is");
    Check(Geo.Leave(Two, 2559, 100, 5, 0, 'r', 8) > 0 && Geo.Leave(Two, 3000, 180, 0, -2, 'u', 8) > 0 && Geo.Leave(Two, 1000, 0, 0, -2, 'u', 8) > 0, "outer edges of uneven monitors");
    Geo.Entry(Two, 'l', 540.5 / 1080, out int x, out int y); Check(x == 0 && y == 720, "entry: halfway down there too");
    Geo.Entry(Two, 'r', 0.05, out x, out y); Check(x == 2559 && y == 72, "entry: the outermost monitor at that height");
    Geo.Entry(Two, 'r', 0.5, out x, out y); Check(x == 4479 && y == 720, "entry: right edge of the right monitor");
    Geo.Entry(One, 'l', 1.0, out x, out y); Check(x == 0 && y == 1079, "entry: clamped to the screen");
    Geo.Entry(Two, 'u', 0.75, out x, out y); Check(x == 3360 && y == 180, "entry: top edge of the lower monitor");
    Check(Geo.Scale(100, 96, 144) == 1.5 && Math.Abs(Geo.Scale(200, 144, 96) - 4.0 / 3) < 1e-9 && Geo.Scale(50, 0, 0) == 0.5, "DPI ratio and speed");
    double mx = 2500, my = 700.5;
    Check(Geo.Move(Two, ref mx, ref my, 100, 0, 'l', 8) < 0 && mx == 2600, "pointer model crosses between monitors");
    Check(Geo.Move(Two, ref mx, ref my, 0, -1000, 'l', 8) < 0 && my == 180, "pointer model clamped to its monitor");
    mx = 10.5; my = 700.5; double f = Geo.Move(Two, ref mx, ref my, -20, 0, 'l', 8);
    Check(Math.Abs(f - 700.5 / 1440) < 1e-9 && mx == 0, "pointer model leaves through the edge back to this PC");
    mx = 10.5; my = 3.5; Check(Geo.Move(Two, ref mx, ref my, -20, 0, 'l', 8) < 0 && mx == 0, "no way back through a corner");
    // absolute coordinates: every pixel round-trips whether Windows truncates (n * size / 65536) or rounds (n * (size - 1) / 65535);
    // 100%, 125% and 150% layouts in physical pixels, one with a monitor left of the main one
    var lays = new Dictionary<string, Mon[]> {
      ["100%"] = new[] { new Mon(0, 0, 1920, 1080, 96) },
      ["125%"] = new[] { new Mon(0, 0, 2560, 1600, 120), new Mon(2560, 0, 4480, 1080, 96) },
      ["150%"] = new[] { new Mon(-1920, 0, 0, 1080, 96), new Mon(0, 0, 3840, 2160, 144) } };
    foreach (var (name, ms) in lays) {
      Geo.Bounds(ms, out int vx, out int vy, out int vw, out int vh); var bad = new List<string>();
      foreach (var m in ms) {
        int[][] pts = { new[] { m.L, m.T }, new[] { m.L + 1, m.T + 1 }, new[] { (m.L + m.R) / 2, (m.T + m.B) / 2 }, new[] { m.R - 2, m.B - 2 }, new[] { m.R - 1, m.B - 1 } };
        foreach (var pt in pts) for (int a = 0; a < 2; a++) {
          int v = pt[a], org = a == 0 ? vx : vy, sz = a == 0 ? vw : vh;
          int nn2 = Geo.Norm(v, org, sz); double tr = org + Math.Floor((double)nn2 * sz / 65536), rd = org + Math.Round((double)nn2 * (sz - 1) / 65535);
          if (tr != v || rd != v || nn2 < 0 || nn2 > 65535) bad.Add(v + " -> " + nn2 + " -> " + tr + "/" + rd);
        }
      }
      int nx = Geo.Norm(vx + vw - 1, vx, vw), ny = Geo.Norm(vy + vh - 1, vy, vh);
      Check(bad.Count == 0 && nx >= 65500 && ny >= 65500, "absolute coordinates, " + name + " layout: bottom-right pixel -> " + nx + "," + ny + " and back " + string.Join("; ", bad));
    }
    int cx = 5000, cy = 1200; Geo.Clamp(Two, ref cx, ref cy); int cx2 = 100, cy2 = 1500; Geo.Clamp(Two, ref cx2, ref cy2);
    Check(cx == 4479 && cy == 1200 && cx2 == 100 && cy2 == 1439, "clamped onto the nearest monitor: the edge rows stay reachable");
    // reliable stream: out of order held back, delivered once and in order, resent until acknowledged
    var tx = new Reliable(); var rx = new Reliable();
    var i1 = tx.Add(new byte[] { 1 }, 0); var i2 = tx.Add(new byte[] { 2 }, 0); var i3 = tx.Add(new byte[] { 3 }, 0);
    Check(rx.Got(2, i2.Data).Count == 0 && rx.Got(3, i3.Data).Count == 0 && rx.Ack == 0, "reliable: out of order held back");
    var d = rx.Got(1, i1.Data); Check(d.Count == 3 && d[0][0] == 1 && d[1][0] == 2 && d[2][0] == 3 && rx.Ack == 3, "reliable: delivered in order");
    Check(rx.Got(2, i2.Data).Count == 0 && rx.Got(9000, i2.Data).Count == 0, "reliable: duplicate or nonsense dropped");
    Check(tx.Due(4, 30).Count == 0 && tx.Due(5, 30).Count == 3 && tx.Due(34, 30).Count == 0 && tx.Due(35, 30).Count == 3, "reliable: a second copy after 5 ms, then resent every timeout");
    tx.Acked(2); var due = tx.Due(70, 30); Check(tx.Pending == 1 && due.Count == 1 && due[0].Seq == 3, "reliable: an ack removes up to it, the rest is resent");
    tx.Acked(3); Check(tx.Pending == 0, "reliable: all acknowledged");
    // heartbeat, loss and reconnect backoff (ms)
    var cn = new Conn(); cn.Kick(0);
    string Ticks(int from, int to, int bit) { var l = new List<int>(); for (int t = from; t <= to; t++) if ((cn.Tick(t) & bit) != 0) l.Add(t); return string.Join(",", l); }
    Check(Ticks(0, 5000, 1) == "0,100,300,700,1500,3100", "reconnect backoff doubles");
    Check(Ticks(5001, 9000, 1) == "5100,7100", "reconnect backoff capped at 2 s, forever");
    cn.Kick(9001); Check((cn.Tick(9001) & 1) != 0, "network change or wake-up: hello right away");
    Check(cn.Rx(9100) && cn.Up && (cn.Tick(9100) & 2) != 0 && (cn.Tick(9200) & 2) == 0 && (cn.Tick(9350) & 2) != 0, "up: heartbeat every 250 ms");
    cn.Fast = true; Check((cn.Tick(9400) & 2) == 0 && (cn.Tick(9600) & 2) != 0 && (cn.Tick(9699) & 2) == 0 && (cn.Tick(9700) & 2) != 0, "while a PC has control: a keep-alive every 100 ms");
    cn.Fast = false; cn.Rx(9100); cn.Slack = 120;
    Check((cn.Tick(10720) & 4) == 0 && cn.Up, "not lost at 1.5 s plus the resend timeout");
    int fl = cn.Tick(10721); Check((fl & 4) != 0 && (fl & 1) != 0 && !cn.Up, "lost after 1.5 s (plus the resend timeout) without any packet, hello at once");
    // round trip, jitter and the resend timeout
    var re = new RttEst(); Check(re.Rto == 50, "resend timeout before any round trip: 50 ms");
    re.Add(2); Check(re.Rto == 10, "fast LAN: resend timeout 10 ms at least");
    for (int i = 1; i <= 20; i++) re.Add(i % 2 == 1 ? 20 : 120); Check(re.Rto == 200 && re.Var > 30, "jittery hotspot: resend timeout capped at 200 ms");
    re = new RttEst(); for (int i = 0; i < 40; i++) re.Add(30); Check(Math.Abs(re.Srtt - 30) < 0.01 && re.Var < 1 && re.Rto == 30, "steady 30 ms: the timeout follows it");
    // keeping awake: only while input went to the other PC in the last 5 minutes
    Check(Awake.Want(true, 1000, 1000 + 299999) && !Awake.Want(true, 1000, 1000 + 300000) && !Awake.Want(false, 1000, 1001), "sender stays awake 5 minutes after the last forwarded input, then sleeps");
    var lm = new LossMeter(); for (uint s = 1; s <= 40; s++) if (s != 5 && s != 15 && s != 25 && s != 35) lm.Got(s); Check(Math.Abs(lm.Pct - 10) < 1e-9, "packet loss 10%");
    // the network adapter whose subnet holds the other PC; a real one before a virtual one
    var ips = new[] { "192.168.1.5", "192.168.56.1", "10.0.0.5", "192.168.1.20", "100.64.0.3" }.Select(IPAddress.Parse).ToArray();
    var masks = new[] { "255.255.255.0", "255.255.255.0", "255.0.0.0", "255.255.255.0", "255.192.0.0" }.Select(IPAddress.Parse).ToArray();
    int[] idx = { 6, 7, 8, 9, 10 }; bool[] virt = { true, true, false, false, true };
    int Pick(string ip) { return Nic.Pick(IPAddress.Parse(ip), idx, ips, masks, virt); }
    Check(Pick("192.168.1.30") == 9 && Pick("192.168.56.101") == 7 && Pick("100.100.1.1") == 10 && Pick("8.8.8.8") == -1 && Pick("127.0.0.1") == -1, "adapter: real before virtual, VPN only when nothing else");
    var sp = Nic.Second(new[] { "192.168.1.30", "192.168.56.101", "10.0.0.7" }.Select(IPAddress.Parse).ToArray(), IPAddress.Parse("192.168.1.30"), 9, idx, ips, masks, virt, out int via);
    var none = Nic.Second(new[] { "192.168.1.30", "192.168.56.101" }.Select(IPAddress.Parse).ToArray(), IPAddress.Parse("192.168.1.30"), 9, idx, ips, masks, virt, out via);
    Check(sp?.ToString() == "10.0.0.7" && none == null, "second path: another address through another real adapter, never a virtual one");
    Check(Nic.Virtual("Hyper-V Virtual Ethernet Adapter") && Nic.Virtual("VirtualBox Host-Only Ethernet Adapter") && !Nic.Virtual("Intel(R) Ethernet Connection I219-V"), "virtual adapters");
    // hook watch: Raw Input saw real input and the hook none of it within 200 ms = reinstall; nothing injected, idle = nothing
    var hw = new HookWatch(0, 0, 0); bool any = false; for (int t = 0; t <= 5000; t++) any |= hw.Tick(0, 0, t);
    Check(!any, "hook watch: idle, nothing happens");
    Check(!hw.Tick(1, 1, 5010) && !hw.Tick(5, 4, 5100) && !hw.Tick(9, 8, 5400), "hook watch: the hook sees the input, fine");
    Check(!hw.Tick(9, 9, 6000) && !hw.Tick(10, 9, 6250) && !hw.Tick(10, 10, 6280), "hook watch: the hook a moment after Raw Input, fine");
    Check(!hw.Tick(10, 11, 7000) && !hw.Tick(11, 11, 7010) && !hw.Tick(12, 11, 7150), "hook watch: Raw Input just after a hook call is the same event");
    Check(!hw.Tick(13, 11, 7500) && !hw.Tick(14, 11, 7699) && hw.Tick(15, 11, 7700), "hook watch: input the hook missed for 200 ms, reinstall");
    Check(!hw.Tick(16, 11, 7800) && !hw.Tick(16, 12, 7850) && !hw.Tick(20, 16, 9000), "hook watch: once, then the new hook answers");
    // capture: made-up Raw Input and hook structs through the real parsers and callbacks (called directly: no hook is installed)
    int h = Link.RawHeader; var raw = new byte[h + 24];
    BitConverter.GetBytes(1L).CopyTo(raw, 8); BitConverter.GetBytes((ushort)0x400).CopyTo(raw, h + 4); BitConverter.GetBytes((short)-60).CopyTo(raw, h + 6);
    BitConverter.GetBytes(3).CopyTo(raw, h + 12); BitConverter.GetBytes(-2).CopyTo(raw, h + 16);
    IntPtr mem = Marshal.AllocHGlobal(64);
    try {
      Marshal.Copy(new byte[64], 0, mem, 64); Marshal.Copy(raw, 0, mem, raw.Length);
      Check(Link.ParseRaw(mem, out int b1, out int b2, out int b3, out int b4) && b1 == 3 && b2 == -2 && b3 == 0x400 && b4 == -60, "raw input: movement, wheel flag and a sub-120 delta");
      Marshal.WriteInt64(mem, 8, 0); Check(!Link.ParseRaw(mem, out b1, out b2, out b3, out b4), "raw input: injected input (no device) ignored");
      var hl = new Link(); Marshal.Copy(new byte[64], 0, mem, 64); Marshal.WriteInt32(mem, 0, 0x41);
      Check(Link.HookTest(hl, true, mem) == 0 && hl.Queued == 0 && hl.HookKb == 1, "hook: passes everything while this PC has control; real keys counted");
      hl.Active = true; Check(Link.HookTest(hl, true, mem) == 1 && hl.Queued == 1 && Link.HookTest(hl, false, mem) == 1, "hook: swallows and enqueues while the other PC has control");
      Marshal.WriteInt64(mem, 16, 0x44474C4B); Check(Link.HookTest(hl, true, mem) == 0, "hook: DeskGlide's own input passes");
      Check(hl.HookKb == 3 && hl.HookMs == 1, "hook watch: real keys and mouse counted");
      Marshal.WriteInt64(mem, 16, 0); Marshal.WriteInt32(mem, 8, 0x10); Marshal.WriteInt32(mem, 12, 1);
      Check(Link.HookTest(hl, true, mem) == 1 && Link.HookTest(hl, false, mem) == 1 && hl.HookKb == 3 && hl.HookMs == 1, "hook: other programs' injected input swallowed, not counted as real");
    } finally { Marshal.FreeHGlobal(mem); }
  }

  static Link TestLink(Mon[] mons, string name) { var e = new Link(); e.SetLocal(mons); e.Name = name; e.Key = Pk; e.Peer = IPAddress.Loopback; return e; }

  // two engines over loopback UDP: the sender fed made-up input, the receiver records what it would inject
  static void LoopbackChecks() {
    Check(Link.NoInject, "link: NoInject is on");   // never inject into this PC's real desktop
    int lp = 47300 + Pid % 400;
    Link A = TestLink(One, "PC-A"), B = TestLink(Two, "PC-B"); A.Sender = true; A.Dir = 'r'; A.SetCursor(1900, 540);
    var acc = new List<string>();
    List<string> Took() { var o = new List<string>(); while (B.Injected.TryDequeue(out var s)) o.Add(s.Split('|')[1]); return o; }
    bool Collect(Func<List<string>, bool> cond, int ms = 3000) { return Until(() => { acc.AddRange(Took()); return cond(acc); }, ms); }   // what B would inject, as it comes
    try {
      A.Start(lp, lp + 1); B.Start(lp + 1, lp);
      Check(Until(() => A.Up && B.Up && A.HasRemote && B.HasRemote), "link: connected over loopback");
      while (A.Log.TryDequeue(out _)) { }
      for (int i = 0; i < 5; i++) { A.Key = (byte[])Pk.Clone(); Thread.Sleep(30); }   // the app re-sets the key every poll (5.2 flapped)
      bool flap = false; while (A.Log.TryDequeue(out var m)) if (M(m, "new pairing")) flap = true;
      Check(A.Up && !flap, "link: the same key handed over again keeps the session");
      A.FeedMouse(10, 0, 0, 0); Check(!Until(() => A.Active, 300), "link: 10 px short of the edge stays here");
      acc.Clear(); A.FeedMouse(20, 0, 0, 0); Check(Until(() => A.Active && B.Controlled) && Collect(l => l.Contains("move 0,720"), 1000), "link: crossing the right edge; enters halfway down");
      acc.Clear(); A.FeedMouse(10, 4, 0, 0); Check(Collect(l => l.Contains("move 15,726"), 3000), "link: moves scaled by the DPI ratio (96 -> 144)");
      A.FeedKey(0xA0, 0x2A, 0, 1); A.FeedKey(0x41, 0x1E, 0, 2); A.FeedKey(0x41, 0x1E, 0x80, 3); A.FeedKey(0xA2, 0x21D, 0, 4); A.FeedKey(0xA5, 0x38, 1, 4);
      A.FeedMouse(0, 0, 0x1, 0); A.FeedMouse(0, 0, 0x2, 0); A.FeedMouse(0, 0, 0x40, 0); A.FeedMouse(0, 0, 0x400, 60); A.FeedMouse(0, 0, 0x800, -30);
      Check(Until(() => B.Injected.Count >= 9), "link: keys, buttons and wheel arrive");
      string got = string.Join(";", Took());
      Check(got == "key 2A down;key 1E down;key 1E up;key 38 ext down;button 0 down;button 0 up;button 3 down;wheel 60;hwheel -30", "link: in order, AltGr's fake LCtrl dropped, X1, small wheel steps: " + got);
      A.FeedMouse(-40, 0, 0, 0); Check(Until(() => !A.Active && !B.Controlled) && A.Up, "link: back across the left edge of the other PC");
      string rel = string.Join(";", Took()); Check(M(rel, "key 2A up") && M(rel, "key 38 ext up") && M(rel, "button 3 up"), "link: everything held released on leave: " + rel);
      // just across, the hand's recoil doesn't take the pointer back; a push does
      A.FeedMouse(30, 0, 0, 0); Check(!Until(() => A.Active, 300), "link: just back here, a small push stays too"); A.FeedMouse(30, 0, 0, 0); Check(Until(() => A.Active && B.Controlled), "link: across for the recoil");
      A.FeedMouse(-2, 0, 0, 0); A.FeedMouse(-3, 1, 0, 0); Check(!Until(() => !A.Active, 300), "link: a twitch back at the edge stays on the other PC");
      A.FeedMouse(-40, 0, 0, 0); Check(Until(() => !A.Active && !B.Controlled), "link: a push takes it back"); Took();
      A.FeedMouse(2, 0, 0, 0); Check(!Until(() => A.Active, 300), "link: and a twitch there stays here"); A.SetCursor(1900, 540); A.FeedMouse(-60, 0, 0, 0); A.FeedMouse(50, 0, 0, 0);
      // panic key: Ctrl+Alt+Pause (Pause arrives as Break with Ctrl)
      A.FeedMouse(30, 0, 0, 0); Check(Until(() => A.Active && B.Controlled), "link: across again");
      Took(); A.FeedKey(0xA2, 0x1D, 0, 1); A.FeedKey(0xA4, 0x38, 0, 2); A.FeedKey(3, 0x46, 1, 3);
      Check(Until(() => !A.Active && !B.Controlled) && M(string.Join(";", Took()), "key 1D down;key 38 down.*key (1D|38) up;key (1D|38) up$"), "link: panic key takes control back, releases Ctrl and Alt there");
      // the panic key on the other PC: the keyboard PC hears of it, or everything typed would go nowhere
      A.FeedMouse(30, 0, 0, 0); Check(Until(() => A.Active && B.Controlled), "link: across for a panic there");
      B.Panic(); Check(Until(() => !A.Active && !B.Controlled, 1000), "link: panic on the other PC brings the keyboard and mouse back here");
      Thread.Sleep(200); A.SetCursor(1900, 540); A.FeedMouse(30, 0, 0, 0); Check(Until(() => A.Active && B.Controlled) && !Until(() => !A.Active, 300), "link: and crossing works as before after it");
      A.Panic(); Until(() => !A.Active && !B.Controlled); A.SetCursor(1900, 540);
      // game mode: the other PC's game holds the pointer, so raw running sums go instead
      A.Game = true; B.TestBlocked = true; Thread.Sleep(400);   // a heartbeat carries it over
      A.FeedMouse(30, 0, 0, 0); Check(Until(() => A.Active), "link: across, game on the other PC");
      Took(); acc.Clear(); for (int i = 0; i < 4; i++) { A.FeedMouse(1, 1, 0, 0); Thread.Sleep(3); }
      Check(Collect(l => l.Count(s => s.StartsWith("rel ")) >= 2), "game mode: relative movement");
      A.Panic(); Check(Until(() => !A.Active), "panic from the hotkey"); A.Game = false; B.TestBlocked = false;
      StayChecks(A, B, Took);
      A.TestBlocked = true; A.SetCursor(1900, 540); A.FeedMouse(30, 0, 0, 0);
      Check(!Until(() => A.Active, 300), "link: no crossing while a game holds the pointer here"); A.TestBlocked = false;
      // latency over loopback: made-up input to what the receiver would inject
      A.SetCursor(1900, 540); A.FeedMouse(30, 0, 0, 0); Until(() => A.Active && B.Controlled); Thread.Sleep(100); Took();
      while (A.Fed.TryDequeue(out _)) { }
      string Lat(Action<int> feed, int n) {
        var ms = new List<double>();
        for (int i = 1; i <= n; i++) {
          int c = B.Injected.Count; feed(i); Until(() => B.Injected.Count > c, 1000);
          B.Injected.TryDequeue(out var s); A.Fed.TryDequeue(out long t);
          if (s == null) Check(false, "link latency: nothing arrived within 1 s (sample " + i + ")");
          ms.Add((long.Parse(s.Split('|')[0]) - t) / 1000.0);
        }
        ms.Sort(); return string.Format(CultureInfo.InvariantCulture, "{0:0.00}/{1:0.00}/{2:0.00} ms", ms[n / 2], ms[(int)(n * 0.99) - 1], ms[^1]);
      }
      latMove = Lat(i => A.FeedMouse(i % 2 == 1 ? 3 : -3, 0, 0, 0), 300);
      A.FeedKey(0x41, 0x1E, 0, 0); A.FeedKey(0x41, 0x1E, 0x80, 0); Until(() => B.Injected.Count >= 4); Took(); while (A.Fed.TryDequeue(out _)) { }   // Ctrl and Alt still held from the panic test: reconciled first
      latKey = Lat(i => A.FeedKey(0x41, 0x1E, i % 2 == 1 ? 0 : 0x80, i), 300);
      // packet loss: 30% each way, still every key once and in order
      A.DropPct = 30; B.DropPct = 30; Took();
      for (int i = 0; i <= 99; i++) { A.FeedKey(0x41 + i % 10, 0x10 + i % 10, 0, i); A.FeedKey(0x41 + i % 10, 0x10 + i % 10, 0x80, i); }
      Check(Until(() => B.Injected.Count >= 200, 8000), "loss: all 200 key events arrive (" + B.Injected.Count + ")");
      var want = new List<string>(); for (int i = 0; i <= 99; i++) { want.Add(string.Format("key {0:X2} down", 0x10 + i % 10)); want.Add(string.Format("key {0:X2} up", 0x10 + i % 10)); }
      Check(string.Join(";", Took()) == string.Join(";", want), "loss: once each, in order");
      A.DropPct = 0; B.DropPct = 0;
      // a phone hotspot: 10% loss and 0..50 ms jitter each way, then a 300 ms outage. No cursor jumps, every key once and in
      // order, control kept through the outage.
      rtt = A.Rtt; var all = new List<string>(); void Pull() { all.AddRange(Took()); }
      var wantKeys = new List<string>(); int kn = 0;
      void Keys(int count) {
        for (int i = 1; i <= count; i++) {
          kn++; int c = kn % 10; A.FeedKey(0x41 + c, 0x10 + c, 0, kn); A.FeedKey(0x41 + c, 0x10 + c, 0x80, kn);
          wantKeys.Add(string.Format("key {0:X2} down", 0x10 + c)); wantKeys.Add(string.Format("key {0:X2} up", 0x10 + c));
        }
      }
      List<string> GotKeys() { return all.Where(s => s.StartsWith("key ")).ToList(); }
      A.DropPct = 10; B.DropPct = 10; A.JitterMs = 50; B.JitterMs = 50; Thread.Sleep(500); Took(); int j0 = B.Jumps, st0 = B.Stale;
      for (int i = 1; i <= 300; i++) { A.FeedMouse(i <= 150 ? 4 : -4, i <= 150 ? 1 : -1, 0, 0); if (i % 15 == 0) Keys(1); Thread.Sleep(2); if (i % 50 == 0) Pull(); }
      Until(() => { Pull(); return GotKeys().Count >= wantKeys.Count; }, 3000); Thread.Sleep(300); Pull();
      string last = all.LastOrDefault(s => s.StartsWith("move "));
      Check(B.Jumps == j0 && last == "move " + A.Pointer, "hotspot: no cursor jumps (" + (B.Jumps - j0) + "), pointer ends where the sender has it (" + last + " / " + A.Pointer + ")");
      A.Outage(300); B.Outage(300); var t0 = Stopwatch.StartNew(); Keys(10);
      bool ok = Until(() => { Pull(); return GotKeys().Count >= wantKeys.Count; }, 4000); recMs = t0.Elapsed.TotalMilliseconds - 300;
      Check(ok && string.Join(";", GotKeys()) == string.Join(";", wantKeys), "hotspot: all " + wantKeys.Count + " key events once and in order, through the outage");
      Check(A.Active && B.Controlled && A.Up && B.Up && B.Jumps == j0, "hotspot: a 300 ms outage keeps control and the session");
      jumps = B.Jumps - j0; hot = string.Format(CultureInfo.InvariantCulture, "rtt {0:0} ms, jitter {1:0} ms, loss {2:0}%, {3} stale mouse packets dropped", A.Rtt, A.Jitter, A.Loss, B.Stale - st0);
      A.DropPct = 0; B.DropPct = 0; A.JitterMs = 0; B.JitterMs = 0; Thread.Sleep(200); Took();
      // losing the link: control comes back, keys released, then it reconnects by itself
      A.FeedKey(0x42, 0x30, 0, 1); Until(() => B.Injected.Count > 0); Took();
      t0.Restart(); A.DropPct = 100; B.DropPct = 100;
      Check(Until(() => !A.Up && !A.Active && !B.Controlled, 2500) && Took().Contains("key 30 up"), "link lost after 1.5 s: control back here, held key released there");
      lossMs = t0.Elapsed.TotalMilliseconds;
      A.DropPct = 0; B.DropPct = 0; t0.Restart();
      Check(Until(() => A.Up && B.Up, 3000), "link: reconnects by itself (backoff at most 2 s)");
      backMs = t0.Elapsed.TotalMilliseconds;
      // the other PC restarts: a new engine on the same port, found again
      B.Stop(); B = TestLink(Two, "PC-B"); B.Start(lp + 1, lp);
      Check(Until(() => A.Up && B.Up, 4000), "link: the other PC restarted and was found again");
      // an older or newer DeskGlide says so, instead of "wrong key"
      byte[] hk = Dg.SessionKey(Pk, "link hello", new byte[0]), hb = new byte[20]; Encoding.UTF8.GetBytes("PC-C").CopyTo(hb, 16);
      byte[] vp = LinkProto.Seal(hk, 0, Seq(9, 8), hb, hb.Length, LinkProto.Version + 1);
      using (var u = new UdpClient()) u.Send(vp, vp.Length, "127.0.0.1", lp);
      Check(Until(() => A.VersionMsg != "") && M(A.VersionMsg, "PC-C is newer. Update DeskGlide on this PC"), "version mismatch shown: " + A.VersionMsg);
    } finally { A.Stop(); B.Stop(); }
    HelloReplay(lp + 2);
  }

  // A recorded hello of an earlier session, sent again while the link is down, must not bring that session (and its recorded
  // keys) back. The other PC is played by hand here: its hellos, with a nonce of our choice.
  static void HelloReplay(int port) {
    byte[] hk = Dg.SessionKey(Pk, "link hello", new byte[0]), mine = null; var e = TestLink(One, "PC-A");
    using var u = new UdpClient(port + 1); u.Client.ReceiveTimeout = 200;
    byte[] Hello(byte[] nonce) {   // a hello that knows the engine's nonce
      var b = new byte[20]; mine?.CopyTo(b, 0); BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).CopyTo(b, 8); Encoding.UTF8.GetBytes("PC-B").CopyTo(b, 16);
      return LinkProto.Seal(hk, 0, nonce, b, b.Length, LinkProto.Version);
    }
    void Send(byte[] p) { u.Send(p, p.Length, "127.0.0.1", port); }
    try {
      e.Start(port, port + 1);
      Check(Until(() => { try { var from = new IPEndPoint(IPAddress.Any, 0); byte[] p = u.Receive(ref from); return p[3] == 0 && LinkProto.Open(hk, p, p.Length, out _, out _, out mine) != null; } catch { return false; } }), "hello replay: the engine's own hello read");
      byte[] first = Hello(Seq(1, 8)); Send(first); Check(Until(() => e.Up), "hello replay: first session up");
      Thread.Sleep(5); Send(Hello(Seq(50, 8))); Check(Until(() => e.Up), "hello replay: the other PC restarted");
      Check(Until(() => !e.Up, 4000), "hello replay: the link goes down");
      Send(first); Check(!Until(() => e.Up, 400), "a recorded hello of an earlier session doesn't bring it back");
      Send(Hello(Seq(50, 8))); Check(Until(() => e.Up), "the real one still reconnects");
      // one recorded heartbeat, and one recorded hello, again and again: the link still goes down on time
      byte[] sk = Dg.SessionKey(Pk, "link", Link.Order(mine, Seq(50, 8))), hb = new byte[31], again = Hello(Seq(50, 8)); hb[0] = (byte)'H'; hb[5] = 1;
      byte[] beat = LinkProto.Seal(sk, 1, Seq(50, 8), hb, hb.Length, LinkProto.Version); Send(again); Send(beat); Thread.Sleep(50);
      bool down = false; for (int i = 0; i < 40 && !down; i++) { Send(beat); Send(again); Thread.Sleep(100); down = !e.Up; }
      Check(down, "recorded packets sent again don't keep the link up");
      bool back = false; for (int i = 0; i < 5; i++) { Send(beat); Send(again); Thread.Sleep(60); back |= e.Up; }
      Check(!back, "nor bring it back");
    } finally { e.Stop(); }
  }
}
