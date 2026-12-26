using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DeskGlide;

// The app's decisions and texts (Rules), the state message and settings sync, updates, install and config.json
public static partial class SelfTest {
  static void RulesChecks() {
    // Synergy's log
    string a = "[t] - INFO - x - [core] switch from \"pc-a\" to \"pc-b\" at 2559,478 - {}";   // Synergy 3
    string b = "[2026-01-01T12:00:00] INFO: switch from \"pc-b\" to \"PC-A\" at 1,491";        // ISO time stamps (other Synergy-compatible tools)
    Check(Ps.Eq(Rules.GetTarget(a), "pc-b"), "Synergy line");
    Check(Ps.Eq(Rules.GetTarget(a + "\n" + b), "pc-a"), "last line wins, names case-insensitive");
    Check(Rules.GetTarget("[core] entering screen") == null, "noise matched");
    string f = Path.Combine(Tmp, "synergy.log"); File.WriteAllText(f, a + "\n" + b + "\npartial");
    string text = Rules.ReadLines(f, 0, out long pos);
    Check(Ps.Eq(Rules.GetTarget(text), "pc-a") && pos == a.Length + b.Length + 2, "Read-Lines keeps the partial last line");
    File.Delete(f);

    Check(Rules.InputName(15) == "DisplayPort" && Rules.InputName(17) == "HDMI 1" && Rules.InputName(18) == "HDMI 2" && Rules.InputName(3) == "input 3", "input names");

    // addresses and network adapters
    Check(Rules.ParseAddress(" 192.168.1.20 ") == "192.168.1.20" && Rules.ParseAddress("100.101.5.7 (Tailscale)") == "100.101.5.7", "address: IPv4");
    Check(Rules.ParseAddress("LAPTOP") == "LAPTOP" && Rules.ParseAddress("pc.tail1234.ts.net") == "pc.tail1234.ts.net", "address: names");
    Check(Rules.ParseAddress("") == "" && Rules.ParseAddress("999.1.1.1") == null && Rules.ParseAddress("1.2.3") == null && Rules.ParseAddress("my pc") == null && Rules.ParseAddress("-x") == null, "address: rejects");
    Check(Rules.AdapterLabel("Ethernet", "Intel(R) Ethernet I219-V", "Ethernet") == "Ethernet" && Rules.AdapterLabel("Wi-Fi", "Intel Wi-Fi 6 AX201", "Wireless80211") == "Wi-Fi", "label: real adapters");
    Check(Rules.AdapterLabel("Tailscale", "Tailscale Tunnel", "Unknown") == "Tailscale" && Rules.AdapterLabel("ZeroTier One [abc]", "ZeroTier Virtual Port", "Ethernet") == "ZeroTier", "label: VPNs");
    Check(Rules.AdapterLabel("Ethernet 2", "VirtualBox Host-Only Ethernet Adapter", "Ethernet") == null && Rules.AdapterLabel("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", "Ethernet") == null && Rules.AdapterLabel("Loopback Pseudo-Interface 1", "", "Loopback") == null, "label: virtual adapters hidden");

    // Synergy's layout, and DeskGlide's own
    string conf = "section: screens\n\tlaptop:\n\t\tswitchCorners = none\n\tdesk-pc:\n\t\tswitchCorners = none\nend\nsection: links\n\tlaptop:\n\t\tright = desk-pc\n\tdesk-pc:\n\t\tleft = laptop\nend\nsection: options\n\theartbeat = 5000\nend\n";
    var links = Rules.ParseLinks(conf);
    Check(links.Count == 2 && links[1].From == "desk-pc" && links[1].Dir == "left" && links[1].To == "laptop", "links: Synergy 3 sample");
    var lay = Rules.LayoutOf(links, "DESK-PC"); Check(lay != null && Ps.Eq(lay.Other, "laptop") && lay.Dir == "left", "layout seen from the server");
    lay = Rules.LayoutOf(new[] { links[1] }, "LAPTOP"); Check(lay != null && Ps.Eq(lay.Other, "desk-pc") && lay.Dir == "right", "layout from the reverse link");
    links = Rules.ParseLinks("section: links\n  top:\n    down(0,100) = bottom(0,100)\n  bottom:\n    UP = top\n    sideways = x\n  garbage line\n= = =\nend\nsection: options\n  left = nope\nend");
    Check(links.Count == 2 && links[0].Dir == "down" && links[0].To == "bottom" && links[1].Dir == "up", "links: up/down, ranges and garbage");
    Check(Rules.ParseLinks("random text").Count == 0, "links: no section");
    var ly = Ps.StrMap(JsonNode.Parse("{\"LAPTOP\":\"left\"}"));   // as loaded from config.json
    lay = Rules.LayoutStored(ly, "DESK-PC", "LAPTOP"); Check(lay != null && lay.Other == "LAPTOP" && lay.Dir == "left", "stored layout on DESK-PC");
    lay = Rules.LayoutStored(ly, "LAPTOP", "DESK-PC"); Check(lay != null && lay.Other == "DESK-PC" && lay.Dir == "right", "stored layout on the other PC");
    Check(Rules.LayoutStored(null, "DESK-PC", "X") == null && Rules.LayoutStored(ly, "DESK-PC", "") == null && Rules.LayoutStored(Ps.StrMap(JsonNode.Parse("{\"X\":\"sideways\"}")), "DESK-PC", "X") == null, "no or bad stored layout");
    // edges from DeskGlide's layout (for DeskGlide Link)
    string edges = Rules.EdgeLinks("DESK-PC", "LAPTOP", "left");
    Check(edges.Contains("DESK-PC:\n\t\tleft = LAPTOP\n") && edges.Contains("LAPTOP:\n\t\tright = DESK-PC\n"), "edges: both ways");
    var back = Rules.ParseLinks(edges);
    Check(back.Count == 2 && Rules.LayoutOf(back, "DESK-PC")?.Dir == "left" && Rules.LayoutOf(back, "LAPTOP")?.Dir == "right", "edges: read back as the same layout");

    // release asset and digest (auto-update)
    var rel = JsonNode.Parse("{\"tag_name\":\"v4.1\",\"assets\":[{\"name\":\"SHA256SUMS.txt\",\"digest\":\"sha256:86D9A02F9F2F747023DE7F9808065BF4D7F922FFDE67C7308061A5865D367AC2\"},{\"name\":\"DeskGlide-4.1.zip\",\"digest\":\"sha256:8d19004cc3625623489d96580c1b58fd13ee78185689907fd4478595f93fab9a\"}]}");
    Check(Ps.Str(Rules.PickAsset(rel, "DeskGlide-*.zip")?["name"]) == "DeskGlide-4.1.zip" && Rules.PickAsset(rel, "Other-*.zip") == null, "asset by name");
    Check(Rules.ParseDigest(Ps.Str(Rules.PickAsset(rel, "SHA256SUMS.txt")?["digest"])) == "86d9a02f9f2f747023de7f9808065bf4d7f922ffde67c7308061a5865d367ac2", "digest: lowercased");
    Check(Rules.ParseDigest("") == null && Rules.ParseDigest("sha512:abcd") == null && Rules.ParseDigest("sha256:xyz") == null && Rules.ParseDigest("sha256:" + new string('a', 63)) == null, "digest: rejects");
    Check(Rules.NewerVersion("v4.1", "4.0") == "4.1" && Rules.NewerVersion("4.0.1", "4.0") == "4.0.1" && Rules.NewerVersion("v4.0", "4.0") == null && Rules.NewerVersion("v3.9", "4.0") == null && Rules.NewerVersion("nightly", "4.0") == null, "newer version");

    // Link status, in plain words
    var L5 = new Config { Peer = "PC-B", Link = true, KmHost = "PC-A", PanicKey = "Ctrl+Alt+Pause" };
    var eng = new Link { Up = true };   // never started: only its status fields
    Check(M(Rules.LinkStatus("PC-A", L5, true, true, 5, eng, false), "^Connected. Move the mouse"), "link status: ready here");
    eng.Active = true; Check(M(Rules.LinkStatus("PC-A", L5, true, true, 5, eng, false), @"are on PC-B.*Ctrl\+Alt\+Pause"), "link status: on the other PC");
    eng.Active = false; eng.Controlled = true; eng.Uipi = true; Check(M(Rules.LinkStatus("PC-B", L5, true, true, 5, eng, false), "admin window"), "link status: admin window in front");
    Check(M(Rules.LinkStatus("PC-A", L5, true, true, 4, eng, false), "Update DeskGlide on PC-B") && M(Rules.LinkStatus("PC-A", L5, true, true, 5, eng, true), "sharing app is running"), "link status: old peer, Synergy running");
    eng.Up = false; Check(M(Rules.LinkStatus("PC-A", L5, true, true, 5, eng, false), "Waiting for PC-B"), "link status: waiting");
    eng.VersionMsg = "DeskGlide on PC-B is older."; Check(Rules.LinkStatus("PC-A", L5, true, true, 5, eng, false) == "DeskGlide on PC-B is older.", "link status: version mismatch");
    L5.KmHost = ""; Check(M(Rules.LinkStatus("PC-A", L5, true, true, 5, eng, false), "Choose the PC"), "link status: no keyboard PC");
    L5.Link = false; Check(M(Rules.LinkStatus("PC-A", L5, true, true, 5, null, false), "^Off"), "link status: off");
    // admin control: the service's status line, the page's texts on both PCs
    var sv = Rules.SvcState("ok enabled=1 paired=1 link=1 up=1 controlled=1 helper=1 sas=1 peer=PC-A refused=0 dropped=0");
    Check(sv["controlled"] == "1" && Rules.SvcOn(sv) && !Rules.SvcOn(Rules.SvcState("ok enabled=1 paired=0")) && !Rules.SvcOn(Rules.SvcState("ok enabled=0 paired=1")) && Rules.SvcState("refused") == null && Rules.SvcState("") == null, "service status parsed");
    L5.Link = true; L5.KmHost = "PC-A"; L5.Peer = "PC-A";   // seen from PC-B
    Check(M(Rules.LinkStatus("PC-B", L5, true, true, 5, null, false, sv), "admin windows, UAC prompts and the lock screen included"), "link status: controlled through the service");
    sv["controlled"] = "0"; sv["up"] = "0"; Check(M(Rules.LinkStatus("PC-B", L5, true, true, 5, null, false, sv), @"^Admin control: on \(service\). Waiting for PC-A"), "link status: service waiting");
    Check(M(Rules.AdminStatus("PC-B", L5, sv, true, false, false, false), @"^On \(service\). Ctrl\+Alt\+Del: press Ctrl\+Alt\+End on PC-A"), "admin status: on, Ctrl+Alt+Del allowed");
    Check(M(Rules.AdminStatus("PC-B", L5, null, false, false, false, false), "^Off. Turning it on installs"), "admin status: off");
    Check(M(Rules.AdminStatus("PC-B", L5, null, true, false, false, false), "installed but doesn't answer"), "admin status: installed, not running");
    Check(M(Rules.AdminStatus("PC-B", L5, null, false, true, true, false), "check that PC-A shows the same number"), "admin status: setup open");
    L5.Peer = "PC-B";   // seen from PC-A
    Check(M(Rules.LinkStatus("PC-A", L5, true, true, 5, eng, false, sv), "service holds this PC's keyboard and mouse port"), "link status: service here, but this is the keyboard PC");
    Check(M(Rules.AdminStatus("PC-A", L5, null, false, false, false, false), "^Turn this on in DeskGlide on PC-B"), "admin status: keyboard PC");
    L5.PeerAdmin = true; Check(M(Rules.AdminStatus("PC-A", L5, null, false, false, false, true), "^On at PC-B") && M(Rules.AdminStatus("PC-A", L5, null, false, false, false, false), "not paired with this PC"), "admin status: the other PC has it");
    var core = new AppCore(new AppOptions { ConfigDir = Tmp, DataDir = Tmp, DropDir = Tmp }, null);   // constructed only: no files, no ports
    core.S.Svc = Rules.SvcState("ok enabled=1 paired=1 up=1");
    Check(core.S.Link == null && core.LinkUsed, "clipboard: text and pictures still shared while the admin service has the Link (5.2.2 stopped)");

    // hotkeys: RegisterHotKey values
    var k = Rules.ParseHotkey("Ctrl+Alt+Right"); Check(k != null && k.Mods == 3 && k.Vk == 0x27 && k.Text == "Ctrl+Alt+Right", "hotkey: default");
    k = Rules.ParseHotkey(" control + shift + left "); Check(k != null && k.Mods == 6 && k.Vk == 0x25 && k.Text == "Ctrl+Shift+Left", "hotkey: spaces and case");
    k = Rules.ParseHotkey("Win+Alt+k"); Check(k != null && k.Mods == 9 && k.Vk == 0x4B && k.Text == "Win+Alt+K", "hotkey: letter");
    k = Rules.ParseHotkey("Ctrl+F12"); Check(k != null && k.Vk == 0x7B && k.Text == "Ctrl+F12", "hotkey: F12");
    Check(Rules.ParseHotkey("Alt+F24")?.Vk == 0x87 && Rules.ParseHotkey("Ctrl+7")?.Vk == 0x37, "hotkey: F24 and digits");
    k = Rules.ParseHotkey("Ctrl+Alt+Pause"); Check(k != null && k.Vk == 0x13 && k.Mods == 3 && k.Text == "Ctrl+Alt+Pause" && Rules.ParseHotkey("ctrl+break")?.Vk == 0x13 && Rules.ParseHotkey("Shift+ScrollLock")?.Vk == 0x91, "hotkey: the panic key");
    Check(Rules.ParseHotkey("Right") == null && Rules.ParseHotkey("Ctrl+Ctrl+Right") == null && Rules.ParseHotkey("Ctrl+Alt+PgUp") == null && Rules.ParseHotkey("Hyper+Right") == null && Rules.ParseHotkey("Ctrl+F25") == null && Rules.ParseHotkey("") == null, "hotkey: rejects");

    // monitors: each PC's input per monitor, unchecked monitors stay put, DeskGlide 3 peers have one input for all
    var mons = new List<MonInfo> { new() { Id = "MSI4CE8", Path = "p1", Name = "MAG 275QF" }, new() { Id = "DEL4321", Path = "p2", Name = "DELL U2720Q" }, new() { Id = "DEL4321-2", Path = "p3", Name = "DELL U2720Q" } };
    var pi = Ps.IntMap(JsonNode.Parse("{\"MSI4CE8\":17,\"DEL4321\":16}"));
    Check(Rules.PeerInputOf(pi, 15, "MSI4CE8") == 17 && Rules.PeerInputOf(pi, 15, "DEL4321-2") == 15 && Rules.PeerInputOf(Ps.Map(), 0, "X") == 0, "peer input per monitor, else its one input");
    var plan = Rules.SwitchPlan(mons, new[] { "DEL4321" }, pi, 0);
    Check(plan.Count == 1 && plan[0].Id == "MSI4CE8" && plan[0].To == 17 && plan[0].Path == "p1", "plan: unchecked monitor and unknown input skipped");
    plan = Rules.SwitchPlan(mons, new string[0], Ps.Map(), 17);
    Check(plan.Count == 3 && plan.All(p => p.To == 17), "plan: DeskGlide 3 peer switches every monitor to its input");
    Check(Rules.SwitchPlan(mons, new string[0], Ps.Map(), 0).Count == 0, "plan: nothing known, nothing switched");
    plan = Rules.SwitchPlan(mons, new string[0], Ps.IntMap(JsonNode.Parse("{\"MSI4CE8\":17}")), 17);
    Check(plan.Count == 1 && plan[0].Id == "MSI4CE8", "plan: monitors only this PC uses stay on it");
    Check(Rules.SwitchPlan(mons, new string[0], Ps.IntMap(JsonNode.Parse("{\"MSI4CE9\":17}")), 17).Count == 3, "plan: the other PC sees the monitor under another id: its one input");
    Check(Ps.IntMap(null).Count == 0 && Ps.IntMap(JsonNode.Parse("{\"a\":\"5\"}"))["a"] == 5, "to-hash");

    // connection quality in the window, Wi-Fi power saving from powercfg
    Check(Rules.LinkQuality(2, 0.5, 0) == "Good" && Rules.LinkQuality(35, 8, 0) == "Fair" && Rules.LinkQuality(12, 3, 2) == "Fair" && Rules.LinkQuality(40, 35, 0) == "Poor" && Rules.LinkQuality(5, 1, 10) == "Poor", "connection quality: Good, Fair, Poor");
    string pq = "Possible Setting Index: 000\nCurrent AC Power Setting Index: 0x00000000\nCurrent DC Power Setting Index: 0x00000002";
    Check(!Rules.PowerSaveOn(pq, true) && Rules.PowerSaveOn(pq, false) && !Rules.PowerSaveOn("", true), "Wi-Fi power saving: per power source, nothing when unknown");
  }

  // The state message each PC sends, and newest-wins settings sync. One story on two configs, in DeskGlide.ps1's order.
  static JsonObject Msg(Config c, string me) { return Json(Rules.StateJson(c, S, me)); }
  static Config Pc(string peer, int input) { return new Config { Peer = peer, Hp = "", Monitor = true, Audio = "follow", Paused = false, Vol = 100, SyncAt = 5, Input = input, InputOverride = 0 }; }
  static void SyncChecks() {
    // headphones owner: one shared value, newest wins, an echo or an older message never clears it
    Config PA = Pc("PC-B", 15), PB = Pc("PC-A", 17);
    PA.Hp = "PC-A"; PA.Vol = 60; PA.SyncAt = 10;   // picked "headphones on PC-A" on PC-A
    Check(Rules.MergeSettings(PB, Msg(PA, "PC-A")) && PB.Hp == "PC-A" && PB.Vol == 60, "owner and volume not synced");
    Check(!Rules.MergeSettings(PA, Msg(PB, "PC-B")) && PA.Hp == "PC-A", "echo from the other PC changed the owner");
    PB.Hp = "PC-B"; PB.SyncAt = 20;                // then picked "PC-B" on PC-B
    Check(Rules.MergeSettings(PA, Msg(PB, "PC-B")) && PA.Hp == "PC-B", "change on the other PC not synced");
    var old = Msg(PA, "PC-A"); old["st"] = 30; old["m"] = false; old.Remove("hp");   // a DeskGlide 2 message
    Check(Rules.MergeSettings(PB, old) && PB.Hp == "PC-B" && !PB.Monitor, "DeskGlide 2 message cleared the owner");
    var stale = Msg(PB, "PC-B"); stale["hp"] = ""; stale["st"] = 1;
    Check(!Rules.MergeSettings(PA, stale) && PA.Hp == "PC-B", "older message overwrote the owner");
    Check(Ps.Bool(Msg(PA, "PC-B")["h"]) && !Ps.Bool(Msg(PA, "PC-A")["h"]), "h flag for DeskGlide 2 peers");
    S.OutCable = true; Check(Ps.Bool(Msg(PA, "PC-A")["oc"]), "VB-Cable speaker flag sent"); S.OutCable = false;

    // DeskGlide's own layout: one value, read from either PC's side, synced newest-wins
    PA = Pc("PC-B", 15); PB = Pc("PC-A", 15);
    PA.Layout = Dict("PC-B", "up"); PA.SyncAt = 9;
    Check(Rules.MergeSettings(PB, Msg(PA, "PC-A")) && Rules.LayoutStored(PB.Layout, "PC-B", "PC-A")?.Dir == "down", "layout not synced");
    PA.Layout["*at"] = "0.4"; PA.SyncAt = 10;
    Check(Rules.MergeSettings(PB, Msg(PA, "PC-A")) && Rules.LayoutStored(PA.Layout, "PC-A", "PC-B").At == 0.4 && Rules.LayoutStored(PB.Layout, "PC-B", "PC-A") is { Dir: "down", At: -0.4 }, "layout: the place along the side, mirrored on the other PC");
    PA.Layout["*at"] = "NaN"; Check(Rules.LayoutStored(PA.Layout, "PC-A", "PC-B").At == 0, "layout: a bad place is level");
    Check(Rules.Drop(300, 5, 292, 154) is { Dir: "right", At: 0 } && Rules.Drop(-280, 60, 292, 154) is { Dir: "left", At: 0.39 } && Rules.Drop(20, -150, 292, 154) is { Dir: "up", At: 0 } && Rules.Drop(200, 160, 292, 154) is { Dir: "down", At: 0.68 } && Rules.Drop(300, 150, 292, 154) is { Dir: "right", At: 0.75 }, "layout: where a dragged screen lands");
    PB.Layout = null; PB.SyncAt = 99;
    Check(Rules.MergeSettings(PB, Msg(PA, "PC-A")) && PB.Layout != null, "first layout not taken from an older message");

    // the keyboard PC choice, synced
    PA = Pc("PC-B", 15); PB = Pc("PC-A", 15); PA.KmHost = "PC-A";
    Check(Rules.MergeSettings(PB, Msg(PA, "PC-A")) && PB.KmHost == "PC-A" && PB.SyncAt == 5, "keyboard PC: first one set is taken");
    PB.KmHost = "PC-B"; PB.SyncAt = 50;
    Check(Rules.MergeSettings(PA, Msg(PB, "PC-B")) && PA.KmHost == "PC-B", "keyboard PC synced");
    var v3 = Msg(PA, "PC-A"); foreach (string p in new[] { "ver", "kh", "sn", "mi", "mo" }) v3.Remove(p); v3["st"] = 99;
    Check(Rules.MergeSettings(PB, v3) && PB.KmHost == "PC-B", "DeskGlide 3 message cleared the keyboard PC");
    Check(Ps.Int(Msg(PA, "PC-A")["ver"]) == 5, "state message has ver 5");
    Check(Ps.StrList(Msg(PA, "PC-A")["cx"]).Contains("log"), "DeskGlide 6 abilities announced in cx");
    // DeskGlide Link settings: on/off and lock sync are shared; a DeskGlide 4 message (no lk) keeps ours
    PA.Link = true; PA.LockSync = true; PB.Link = false; PA.SyncAt = 800;
    Check(Rules.MergeSettings(PB, Msg(PA, "PC-A")) && PB.Link && PB.LockSync, "Link on and lock sync synced");
    var v4 = Msg(PA, "PC-A"); v4.Remove("lk"); v4.Remove("ls"); v4["st"] = 900; PB.Link = true;
    Check(Rules.MergeSettings(PB, v4) && PB.Link, "DeskGlide 4 message turned Link off");
    PA.SyncAt = 5; PB.SyncAt = 99;   // as the checks below expect
    S.ClipOffer = new ClipOffer { Id = "c1", K = "text", B = 5 }; Check(Ps.Str(Msg(PA, "PC-A")["co"]?["k"]) == "text", "clipboard offer in the state message"); S.ClipOffer = null;

    // a hotkey press, for 10 s
    S.Hk = Ps.NowMs; S.HkTo = "PC-B"; var hm = Msg(PA, "PC-A");
    Check(Ps.Long(hm["hk"]) == S.Hk && Ps.Str(hm["ha"]) == "PC-B", "hotkey press in the state message");
    S.Hk = Ps.NowMs - 20000; Check(Ps.Long(Msg(PA, "PC-A")["hk"]) == 0, "old hotkey press not resent");
    S.Hk = 0; S.HkTo = "";

    // microphone mode and VB-Cable
    PA.Mic = "off"; PB.Mic = "always"; PB.SyncAt = 400; Check(Rules.MergeSettings(PA, Msg(PB, "PC-B")) && PA.Mic == "always", "mic mode synced");
    S.Cable = 2; Check(Ps.Bool(Msg(PA, "PC-A")["vc"]), "VB-Cable flag sent"); S.Cable = -1;

    // files: the offer message
    var o = Rules.FileOffer("ab12", new[] { @"C:\x\report.pdf", @"C:\x\Photos", @"C:\x\b.txt", @"C:\x\c.txt" }, 3145728);
    Check(o.Id == "ab12" && o.N == 4 && o.B == 3145728 && o.Names.Length == 3 && o.Names[1] == "Photos", "file offer: count, size, 3 names");
    S.Offer = o; PA.Files = true; var fm = Msg(PA, "PC-A");
    string mb = 3.0.ToString("0.0", CultureInfo.CurrentCulture);   // sizes in the user's number format
    Check(Ps.Str(fm["fo"]?["id"]) == "ab12" && Rules.OfferText(FileOffer.From(fm["fo"])) == "4 items: report.pdf, Photos, b.txt, ... (" + mb + " MB)", "file offer in the state message");
    S.Offer.W = 638000000000000000; Check(FileOffer.From(Msg(PA, "PC-A")["fo"]).W == S.Offer.W && FileOffer.From(Json("{\"id\":\"x\",\"n\":1,\"b\":5}")).W == 0, "file offer: write time sent; 0 from 5.x");
    PA.Files = false; Check(Msg(PA, "PC-A")["fo"] == null, "no file offer while file copy is off");
    S.Offer = null; Check(Rules.OfferText(Rules.FileOffer("x", new[] { @"C:\a.txt" }, 100)) == "a.txt (1 KB)", "offer text, one file");

    // unchecked monitors
    PA.MonOff = new(); PB.MonOff = new() { "DEL4321" }; PB.SyncAt = 600;
    Check(Rules.MergeSettings(PA, Msg(PB, "PC-B")) && PA.MonOff.Contains("DEL4321"), "unchecked monitors synced");
    v3["st"] = 700; Check(Rules.MergeSettings(PA, v3) && PA.MonOff.Contains("DEL4321"), "DeskGlide 3 message cleared the unchecked monitors");
  }

  // update: download, SHA256 check and extract (file:// so it runs offline), then the swap into the app folder
  static void UpdateChecks() {
    string ut = Path.Combine(Tmp, "update"), pkg = Path.Combine(ut, "pkg", "DeskGlide-6.1"), app = Path.Combine(ut, "app");
    Directory.CreateDirectory(pkg); Directory.CreateDirectory(app);
    File.WriteAllText(Path.Combine(pkg, "DeskGlide.exe"), "new exe"); File.WriteAllText(Path.Combine(pkg, "LICENSE"), "new license");
    File.WriteAllText(Path.Combine(app, "DeskGlide.exe"), "old exe"); File.WriteAllText(Path.Combine(app, "LICENSE"), "old license"); File.WriteAllText(Path.Combine(app, "README.md"), "old readme");
    string zip = Path.Combine(ut, "rel.zip"), dl = Path.Combine(ut, "dl.zip"), staged = Path.Combine(ut, "staged");
    ZipFile.CreateFromDirectory(Path.Combine(ut, "pkg"), zip);
    string sha = Dg.Hex(SHA256.HashData(File.ReadAllBytes(zip)));
    string Fetch(string sha256) { var j = Job.Start(new Uri(zip).AbsoluteUri, dl, sha256, staged); Until(() => j.Status != "", 10000); return j.Status; }
    Check(M(Fetch(new string('0', 64)), "SHA256 doesn.t match") && !File.Exists(dl) && !Directory.Exists(staged), "download with the wrong SHA256 kept");
    Check(Fetch(sha) == "ok" && File.Exists(Path.Combine(staged, "DeskGlide-6.1", "DeskGlide.exe")) && !Directory.Exists(staged + ".part"), "download, check, extract");
    string R(string p) { return File.ReadAllText(Path.Combine(app, p)); }
    Check(AppCore.Swap(staged, app) == null && R("DeskGlide.exe") == "new exe" && R("LICENSE") == "new license" && R("README.md") == "old readme" && R(@".previous\DeskGlide.exe") == "old exe", "updater: new files in, old kept in .previous");
  }

  // install: where the app goes and its shortcuts (DeskGlide.exe --install itself stops running copies and makes real
  // shortcuts, so it isn't run here); the icon
  static void InstallChecks() {
    var noon = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc); Check(!Rules.ClockBack(DateTime.MinValue, noon) && !Rules.ClockBack(noon, noon.AddSeconds(-1)) && Rules.ClockBack(noon, noon.AddHours(-1)), "clock set back noticed, the first tick is fine");
    string own = Path.Combine(Tmp, "settings", "DeskGlide"), other = Path.Combine(Tmp, "settings", "Other"); foreach (string d in new[] { own, other }) { Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "config.json"), "{}"); }
    Install.RemoveSettings(own + "\\"); Install.RemoveSettings(other); Check(!Directory.Exists(own) && Directory.Exists(other), "uninstall: settings removed when asked, never another folder");
    Check(Rules.InstallVerb(null, "6.0.0") == "Install" && Rules.InstallVerb("5.3.6", "6.0.0") == "Update" && Rules.InstallVerb("6.0.0", "6.0.0") == "Reinstall" && Rules.InstallVerb("6.10.0", "6.9.0") == "Install", "installer: install, update, reinstall");
    string la = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), dd = new AppOptions().DataDir;   // run inside the Store package: the package's own folder
    Check(Install.Packaged ? dd.StartsWith(Path.Combine(la, "Packages")) && dd.EndsWith(@"LocalCache\Local\DeskGlide") : Install.AppDir(dd) == Path.Combine(la, "DeskGlide", "app"), "app folder");
    Check(Install.AppLnks.Length == 2 && Install.AppLnks.All(l => l.EndsWith(@"\DeskGlide.lnk", StringComparison.OrdinalIgnoreCase)), "app shortcuts: Start menu and Desktop");
    string to = Path.Combine(Tmp, "app"), exe = Path.Combine(to, "DeskGlide.exe"), lnk = Path.Combine(to, "t.lnk");
    Directory.CreateDirectory(to); File.WriteAllText(exe, "x");
    Install.NewLnk(lnk, exe, "--show-window");   // in the temp folder only
    dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); dynamic sc = sh.CreateShortcut(lnk);
    string target = sc.TargetPath, args = sc.Arguments, icon = sc.IconLocation;
    Check(Ps.Eq(Path.GetFileName(target), "DeskGlide.exe") && args == "--show-window" && M(icon, @"\\DeskGlide\.exe,0$"), "app shortcut opens the window: " + target + " " + args + " (icon " + icon + ")");

    var arp = Install.ArpValues(@"C:\Users\u\AppData\Local\DeskGlide\app\DeskGlide.exe", "6.0.0");
    Check((string)arp["UninstallString"] == "\"C:\\Users\\u\\AppData\\Local\\DeskGlide\\app\\DeskGlide.exe\" --uninstall" && ((string)arp["QuietUninstallString"]).EndsWith("--uninstall --silent")
      && (string)arp["DisplayVersion"] == "6.0.0" && (string)arp["InstallLocation"] == @"C:\Users\u\AppData\Local\DeskGlide\app" && (int)arp["NoModify"] == 1, "Settings > Apps entry: uninstall commands quoted, version, folder");
    Check(!Install.Packaged || File.Exists(Path.Combine(Install.ExeDir, "AppxManifest.xml")), "a plain exe isn't taken for the Store's MSIX package (own updater and Startup shortcut stay)");
    Check(AppOptions.Parse(new[] { "--install", "--silent" }).Silent && AppOptions.Parse(new[] { "/install", "/silent" }).Silent, "--silent and /silent for the Microsoft Store");
    using (var br = Dg.Brand()) using (var bmp = new Bitmap(br)) Check(bmp.Width == 256 && bmp.GetPixel(0, 0).A == 0 && bmp.GetPixel(120, 120).R > 240, "logo in the exe: a D on nothing, the white pointer in the middle");
    foreach (int size in new[] { 16, 20, 24, 32 }) using (Bitmap here = Dg.DrawIcon(size, 1), there = Dg.DrawIcon(size, 2), off = Dg.DrawIcon(size, 3)) {
      Color a = here.GetPixel(size / 8, size / 2), b = there.GetPixel(size - size / 4, size - size / 4), c = off.GetPixel(size / 8, size / 2);
      Check(a.B > a.R + 60 && b.R > 200 && b.B < 90 && Math.Abs(c.R - c.B) < 12 && c.A > 100, "tray icon " + size + ": the logo in blue, a dot while the mouse is on the other PC, grey when paused (" + a + b + c + ")");
    }
  }

  // the previous log kept; Copy diagnostics without keys; a file offer fetched once, and again once it changed
  static void DiagChecks() {
    string d = Path.Combine(Tmp, "diag"), log = Path.Combine(d, "deskglide.log"), old = Path.Combine(d, "deskglide.old.log");
    Directory.CreateDirectory(d);
    AppCore.RotateLog(log, old); Check(!File.Exists(old), "log rotation: no log yet, nothing kept");
    File.WriteAllText(log, "first start"); AppCore.RotateLog(log, old); File.WriteAllText(log, "second start"); AppCore.RotateLog(log, old);
    Check(!File.Exists(log) && File.ReadAllText(old) == "second start", "log rotation: the previous log kept, the older one replaced");
    File.WriteAllText(log, "a\nb\nc\n"); Check(Rules.Tail(log, 100) == "a\nb\nc\n" && Rules.Tail(log, 3) == "[the first 1 KB left out]\r\nc\n" && Rules.Tail(Path.Combine(d, "none"), 9) == null, "log tail: whole lines, missing = null");

    var core = new AppCore(new AppOptions { ConfigDir = d, DataDir = d, DropDir = d, Name = "PC-A" }, null) { C = new Config { Peer = "PC-B", Key = B64(Pk), AdminKey = "c3ZjLWtleS1zZWNyZXQ=", KmHost = "PC-A" } };
    core.S.Key = Pk; core.S.AdminKey = Convert.FromBase64String(core.C.AdminKey);
    core.Say("leaked " + B64(Pk));
    string dg = core.Diagnostics();
    Check(dg.Contains("DeskGlide " + AppCore.Version) && dg.Contains("Windows ") && dg.Contains("PC-B, not found") && dg.Contains("Admin control: ") && dg.Contains("\"kmHost\":\"PC-A\""), "diagnostics: version, Windows, the other PC, admin control, settings");
    Check(!dg.Contains(B64(Pk)) && !dg.Contains("c3ZjLWtleS1zZWNyZXQ=") && !dg.Contains("dpapi:") && dg.Contains("leaked [key]") && !M(Rules.SafeSettings(core.C), "\"(key|adminKey)\""), "diagnostics: no key material");
    Check(core.GetPeerLog() is { } gm && M(gm, "^Pair with PC-B"), "peer log: not while the other PC is offline");
    core.S.PeerAddr = IPAddress.Loopback; core.S.PeerSeen = DateTime.UtcNow;
    Check(core.GetPeerLog() is { } g5 && M(g5, "PC-B needs DeskGlide 6") && !core.PeerLogBusy, "peer log: a 5.x PC (no 'log' in cx) isn't asked");

    // fetch once: same offer (new id) and the saved files unchanged = paste them; another size or write time, or a file gone = fetch
    string a = Path.Combine(d, "big.bin"), f = Path.Combine(d, "Photos"); File.WriteAllBytes(a, new byte[1000]); Directory.CreateDirectory(f); File.WriteAllText(Path.Combine(f, "p.txt"), "12345");
    var c = new Config(); var o = Rules.FileOffer("id1", new[] { @"C:\x\big.bin", @"C:\x\Photos" }, 1005, 42);
    Check(!Rules.AlreadyFetched(c, o), "fetch once: nothing fetched yet");
    c.FetchedSig = Rules.OfferSig(o); c.FetchedPaths = new() { a, f };
    var again = Rules.FileOffer("id2", new[] { @"D:\y\big.bin", @"D:\y\Photos" }, 1005, 42);
    Check(Rules.AlreadyFetched(c, again), "fetch once: offered again with a new id, files still here: not fetched");
    Check(!Rules.AlreadyFetched(c, Rules.FileOffer("id3", new[] { "big.bin", "Photos" }, 1006, 42)) && !Rules.AlreadyFetched(c, Rules.FileOffer("id3", new[] { "big.bin", "Photos" }, 1005, 43)), "fetch once: changed on the other PC (size or write time): fetched");
    Check(!Rules.AlreadyFetched(c, Rules.FileOffer("id3", new[] { "big.bin", "Other" }, 1005, 42)), "fetch once: other files: fetched");
    File.WriteAllBytes(a, new byte[999]); Check(!Rules.AlreadyFetched(c, again), "fetch once: the saved copy changed size here: fetched");
    File.WriteAllBytes(a, new byte[1000]); File.Delete(a); Check(!Rules.AlreadyFetched(c, again), "fetch once: a saved file deleted: fetched");
    string cp = Path.Combine(d, "config.json"); c.Save(cp); var c2 = Config.Load(cp, "PC-A");
    Check(c2.FetchedSig == c.FetchedSig && c2.FetchedPaths.Count == 2 && c2.FetchedPaths[0] == a, "fetch once: remembered across a restart (config.json)");
  }

  // Pairing the admin control service: the elevated setup's half (AdminClient.Exchange) against the app's (AdminPairing) over loopback
  static void AdminPairChecks() {
    string dir = Path.Combine(Tmp, "admpair"); Directory.CreateDirectory(dir); int port = 47900 + Pid % 90; bool stop = false;
    var core = new AppCore(new AppOptions { ConfigDir = dir, Name = "PC-A", Console = true }, null) { C = new Config { Peer = "PC-B" } }; core.S.Key = Pk;
    core.udp = new System.Net.Sockets.UdpClient(port); var to = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port);
    var th = new Thread(() => { while (!stop) { core.ReceiveControl(); Thread.Sleep(5); } }); th.Start();
    try {
      using var u = new System.Net.Sockets.UdpClient(0);
      byte[] k = AdminClient.Exchange(u, Pk, "PC-B", "id1", to, 4, out string chk);
      Check(k != null && chk == core.S.AdminPend.Check && H(k) == H(core.S.AdminPend.Key), "admin pairing: both PCs show " + chk + " and hold the same key");
      Check(AdminClient.Exchange(u, Pk, "PC-B", "id2", to, 1, out _) == null && core.S.AdminPend.Id == "id1", "admin pairing: a second number isn't drawn within 3 s");
      core.S.AdminPend.At = DateTime.UtcNow.AddSeconds(-5);
      void Send(string adm, string f, byte[] v) { byte[] b = Encoding.UTF8.GetBytes(Dg.Seal(Pk, "{\"n\":\"PC-B\",\"adm\":\"" + adm + "\",\"id\":\"id3\",\"" + f + "\":\"" + B64(v) + "\"}")); u.Send(b, b.Length, to); }
      using SvcPair p1 = new SvcPair(), p2 = new SvcPair();
      Send("commit", "c", SvcPair.Commit(p1.Pub)); Check(Until(() => core.S.AdminPend.Id == "id3") && core.S.AdminPend.Check == null, "admin pairing: no number until the key is shown");
      Send("reveal", "pub", p2.Pub); Thread.Sleep(200); Check(core.S.AdminPend.Check == null, "admin pairing: another key than the promised one refused");
      Send("reveal", "pub", p1.Pub); Check(Until(() => core.S.AdminPend.Check != null), "admin pairing: the promised one accepted");
      // state messages: encrypted once the other PC says it reads them, signed only again when it was put back to an older version
      void State(string cx, bool enc) { byte[] b = Dg.SealCtl(Pk, "{\"n\":\"PC-B\",\"t\":" + Ps.NowMs + ",\"cx\":[" + cx + "]}", enc); u.Send(b, b.Length, to); Thread.Sleep(20); }
      State("\"enc\"", false); Check(Until(() => core.C.PeerEnc), "state messages: encrypted from when both PCs can"); int ok = core.S.OkCtl;
      State("\"enc\"", true); Check(Until(() => core.S.OkCtl > ok) && core.C.PeerEnc, "state messages: an encrypted one is read");
      State("\"log\"", false); Check(Until(() => !core.C.PeerEnc), "state messages: an older version there gets the signed form again");
    } finally { stop = true; th.Join(); core.udp.Close(); }
  }

  // config.json: new installs, upgrades from DeskGlide 2 and 3, round trip, DPAPI-protected keys. A temp copy only.
  static void ConfigChecks() {
    string dir = Path.Combine(Tmp, "config"), path = Path.Combine(dir, "config.json");
    Directory.CreateDirectory(dir);
    Config Load() { return Config.Load(path, "PC-A"); }
    Check(Load().Link && Load().PanicKey == "Ctrl+Alt+Pause", "new install: keyboard and mouse sharing on");
    File.WriteAllText(path, "{\"peer\":\"PC-B\",\"key\":\"a2V5\",\"input\":15,\"headphones\":true,\"syncAt\":5,\"audio\":\"both\"}");
    var C = Load();
    Check(!C.Link, "upgrade: keyboard and mouse sharing stays off until turned on (Synergy keeps working)");
    Check(C.Hp == "PC-A" && C.SyncAt > 5 && !C.Extra.ContainsKey("headphones") && C.Key == "a2V5" && C.Peer == "PC-B" && C.Audio == "both" && C.Vol == 100, "upgrade from DeskGlide 2 (headphones here)");
    File.WriteAllText(path, "{\"peer\":\"PC-B\",\"key\":\"a2V5\",\"headphones\":false,\"syncAt\":5}");
    C = Load(); Check(C.Hp == "" && C.SyncAt == 5 && C.Key == "a2V5", "upgrade from DeskGlide 2 (headphones elsewhere)");
    C = Load(); C.Peer = "PC-B"; C.Input = 17; C.Audio = "both"; C.Hp = "PC-B"; C.SyncAt = 1764000000000; C.Inputs = Ps.Map(); C.Inputs["MSI4CE8"] = 17; C.MonOff = new() { "X" };
    string report = "{\"i\":15,\"mi\":{\"MSI4CE8\":15}}";
    Check(Rules.LearnPeerInputs(C, Json(report)), "the other PC's inputs learned");
    Check(!Rules.LearnPeerInputs(C, Json(report)), "the same inputs again: nothing to save");
    Check(!Rules.LearnPeerInputs(C, Json("{\"i\":0,\"mi\":null}")) && C.PeerIn == 15, "an empty report keeps the known inputs");
    C.Save(path); C = Load();
    Check(C.Peer == "PC-B" && C.Input == 17 && C.Audio == "both" && C.Hp == "PC-B" && C.SyncAt == 1764000000000 && C.Monitor && C.Inputs.TryGetValue("MSI4CE8", out int mi) && mi == 17 && C.MonOff.Count == 1, "config round trip");
    Check(C.PeerIn == 15 && C.PeerInputs.TryGetValue("MSI4CE8", out int pv) && pv == 15 && Rules.PeerInputOf(C.PeerInputs, C.PeerIn, "MSI4CE8") == 15, "the other PC's inputs kept across a restart");
    // pairing key at rest: DPAPI-protected for this Windows user; DeskGlide 3's plain key is migrated on the next save
    string raw = File.ReadAllText(path);
    Check(M(raw, "\"key\":\\s*\"dpapi:") && !raw.Contains("a2V5") && C.Key == "a2V5", "key protected on disk, plain in memory");
    C.AdminKey = "c3Zj"; C.PeerAdmin = true; C.Save(path); raw = File.ReadAllText(path); C = Load();
    Check(M(raw, "\"adminKey\":\\s*\"dpapi:") && !raw.Contains("c3Zj") && C.AdminKey == "c3Zj" && C.PeerAdmin, "the other PC's admin service key protected on disk too");
    Check(!File.Exists(path + ".tmp"), "config written atomically (no temp file left)");
    File.WriteAllText(path, "{\"peer\":\"PC-B\",\"key\":\"a2V5\"}"); C = Load(); Check(C.Key == "a2V5", "DeskGlide 3 plain key read");
    C.Save(path); Check(!File.ReadAllText(path).Contains("a2V5") && Load().Key == "a2V5", "plain key migrated");
    File.WriteAllText(path, "{\"peer\":\"PC-B\",\"key\":\"dpapi:AAAA\"}"); var u = Load(); Check(u.Key == "" && u.Peer == "", "unreadable key means unpaired, no crash");
    C = Load(); C.Key = ""; C.Save(path); Check(M(File.ReadAllText(path), "\"key\":\\s*\"\""), "no key stays empty");
    foreach (string junk in new[] { "", "\0\0\0\0", "{\"peer\":\"PC-", "[1]", "{\"vol\":1,\"vol\":2}" }) { File.WriteAllText(path, junk); C = Load(); Check(C.WasBad && C.Peer == "" && !File.Exists(path) && File.ReadAllText(path + ".bad") == junk, "a damaged settings file is set aside, no crash"); }
    Check(!Load().WasBad, "and the next start is a normal one");
    // the other PC's messages: replays refused, a clock set back recovers; names that would reach a command line
    long now = 1800000000000;
    Check(Rules.Fresh(now + 1, now, false, now) && !Rules.Fresh(now, now, false, now) && !Rules.Fresh(now - 1000, now, false, now), "a state message must be newer than the last");
    Check(!Rules.Fresh(now - 3600000, now, true, now) && !Rules.Fresh(now - 5000, now - 1000, true, now) && Rules.Fresh(now + 5, now + 86400000, true, now), "after silence: an hour-old recorded one refused, a corrected clock accepted");
    Check(Rules.PcName("DESKTOP-A1B2C3D") && Rules.PcName("büro_1.lan") && !Rules.PcName("a & calc") && !Rules.PcName("a\"b") && !Rules.PcName("a\n") && !Rules.PcName(""), "PC names: plain ones only");
    var sc = new Config { FetchedSig = "sig", FetchedPaths = new() { "C:/private" } }; Check(!Rules.SafeSettings(sc).Contains("private"), "the settings sent with the log don't list copied files");
    // deleting the exe after an uninstall: only once it is no longer in use
    string gone = Path.Combine(dir, "removed & x.exe"); File.WriteAllText(gone, "x");
    using (new FileStream(gone, FileMode.Open, FileAccess.Read, FileShare.Read)) {
      Process.Start(new ProcessStartInfo("cmd.exe", Install.RemoveLater(gone, Install.ExeDir)) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() })?.Dispose();
      Thread.Sleep(3000); Check(File.Exists(gone), "uninstall: a file still in use stays");
    }
    Check(Until(() => !File.Exists(gone), 8000), "uninstall: deleted once it is free");
    Check(File.Exists(Path.Combine(Install.ExeDir, Path.GetFileName(Environment.ProcessPath))), "the folder updates go to is the one with the exe");
  }
}
