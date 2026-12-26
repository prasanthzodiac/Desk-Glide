using System.Linq;
using System.Text.Json.Nodes;

namespace DeskGlide;

// Alerts from the PC you can't see, play and pause there, and keeping the mouse on one PC (App/Alerts.cs, Link.Stay and Link.Go)
public static partial class SelfTest {
  [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);

  static void AlertChecks() {
    Check(Rules.Caps.Contains("alert") && Rules.Caps.Contains("media"), "alerts and media keys announced in cx");
    var cf = new Config { Peer = "PC-B", KmHost = "PC-A" }; var st = new AppState { Screen = "PC-A", Active = "peer" };
    JsonObject Msg() { return Json(Rules.StateJson(cf, st, "PC-A")); }

    // the app's name: from other programs and from the other PC, so one short clean line
    Check(Rules.AppName("  Microsoft Teams ") == "Microsoft Teams" && Rules.AppName("") == "An app" && Rules.AppName(null) == "An app", "alert: app name");
    Check(Rules.AppName("Te\r\nams\u202e\u0007") == "Teams" && Rules.AppName(new string('x', 500)).Length <= 63, "alert: control and direction characters dropped, long names cut");

    // when to watch, and how often to tell
    Check(!Rules.AlertWatch(cf, st, true), "alert: not to a PC that doesn't show them"); st.PeerCx.Add("alert");
    Check(Rules.AlertWatch(cf, st, true) && !Rules.AlertWatch(cf, st, false), "alert: watched while the other PC is there");
    st.Active = "me"; Check(!Rules.AlertWatch(cf, st, true), "alert: not while the mouse is here"); st.Active = "peer";
    cf.Alerts = false; Check(!Rules.AlertWatch(cf, st, true), "alert: switched off"); cf.Alerts = true;
    var t0 = DateTime.UtcNow; Check(Rules.AlertDue(st, "Teams", t0) && !Rules.AlertDue(st, "DeskGlide", t0), "alert: not about DeskGlide's own notifications");
    st.AlertedAt["Teams"] = t0;
    Check(!Rules.AlertDue(st, "teams", t0.AddSeconds(29)) && Rules.AlertDue(st, "Teams", t0.AddSeconds(30)) && Rules.AlertDue(st, "Outlook", t0) && Rules.AlertDue(st, "Teams", t0.AddHours(-1)), "alert: the same app every 30 s at most, also after the clock was set back");

    // the state message
    Check(Msg()["al"] == null && Msg()["mk"] == null && !Ps.Bool(Msg()["sy"]), "alert: nothing sent at first");
    st.AlertOut = new AppAlert { T = Ps.NowMs, App = "Teams" }; var a = AppAlert.From(Msg()["al"]);
    Check(a != null && a.App == "Teams" && a.T == st.AlertOut.T && ((JsonObject)Msg()["al"]).Count == 2, "alert: the app's name and the time, nothing else");
    cf.Alerts = false; Check(Msg()["al"] == null, "alert: not sent when switched off"); cf.Alerts = true;
    st.AlertOut.T = Ps.NowMs - 15001; Check(Msg()["al"] == null, "alert: gone after 15 s");
    Check(AppAlert.From(null) == null && AppAlert.From(JsonNode.Parse("\"x\"")) == null && AppAlert.From(JsonNode.Parse("{\"a\":\"x\"}")) == null, "alert: a 5.x or odd message has none");
    st.MediaOut = new MediaCmd { T = Ps.NowMs, C = "play" }; Check(MediaCmd.From(Msg()["mk"])?.C == "play", "media key: round trip");
    st.MediaOut.T = Ps.NowMs - 5001; Check(Msg()["mk"] == null, "media key: gone after 5 s, so a late one doesn't start music");
    Check(Rules.MediaVk("play") == 0xB3 && Rules.MediaVk("next") == 0xB0 && Rules.MediaVk("prev") == 0xB1 && Rules.MediaVk("lwin") == 0, "media key: only play, next and previous");
    Check(MediaCmd.From(JsonNode.Parse("{\"t\":5,\"c\":\"shutdown\"}")) == null, "media key: anything else is refused");
    st.Stay = true; Check(Ps.Bool(Msg()["sy"]), "mouse kept on one PC: in the state message");

    // what plays, for the control center: only while the other PC has it open
    Check(Rules.Caps.Contains("now") && Msg()["np"] == null && !Ps.Bool(Msg()["wp"]), "now playing: announced in cx, nothing sent unasked");
    st.MyNow = new NowPlaying { Title = "Song", Artist = "Band", Playing = true, Art = "0123456789abcdef" }; Check(Msg()["np"] == null, "now playing: not sent while nobody looks");
    st.PeerWants = DateTime.UtcNow.AddSeconds(5); var np = NowPlaying.From(Msg()["np"]); Check(np != null && np.Same(st.MyNow), "now playing: round trip");
    st.PeerWants = DateTime.UtcNow.AddSeconds(-1); Check(Msg()["np"] == null, "now playing: stops when the other PC closes it"); st.Panel = true; Check(Ps.Bool(Msg()["wp"]), "now playing: asked for while open here");
    np = NowPlaying.From(JsonNode.Parse("{\"t\":\"a\\nb\\u202e\",\"a\":\"" + new string('y', 900) + "\",\"i\":\"../../x\"}"));
    Check(np.Title == "a b" && np.Artist.Length <= 63 && np.Art == "" && !np.Playing && NowPlaying.From(null) == null && !NowPlaying.From(JsonNode.Parse("{}")).Any, "now playing: cleaned, cut, odd cover ids dropped");
    Check(Rules.Line(new string('x', 99) + "\ud83c\udfb5 more", 100).IndexOf('\ud83c') < 0, "now playing: an emoji isn't cut in half");
    st.MyNow = new NowPlaying { Title = new string('\u0ba4', 100), Artist = new string('\u0ba4', 60) }; st.PeerWants = DateTime.UtcNow.AddSeconds(5);
    Check(Encoding.UTF8.GetByteCount(Rules.StateJson(cf, st, "PC-A")) < 8000, "now playing: the state message stays small"); st.MyNow = null;

    // waking a PC that never answers: told at the first try and once more at the fourth, not every time
    var told = Enumerable.Range(0, 20).Select(i => Wol.Tell(i, "PC-B")).ToList();
    Check(told[0].StartsWith("Waking PC-B") && told[3].StartsWith("PC-B didn't wake up after 3 tries") && told.Count(x => x != "") == 2, "wake: a PC that doesn't answer is announced twice, not every time");

    // the hotkeys
    var keys = new[] { cf.HotkeyPeer, cf.HotkeyMe, cf.PanicKey, cf.HotkeyStay, cf.HotkeyMedia, cf.HotkeyPanel };
    Check(keys.All(k => Rules.ParseHotkey(k)?.Text == k) && keys.Distinct().Count() == keys.Length, "hotkeys: all valid, none twice");

    // taskbar flashes reach the hidden window; other shell messages don't count
    int flashed = -1; string scan = null, center = null;
    var th = new Thread(() => {
      var f = new FlashWin(); foreach (int code in new[] { 6, 1, 4, 0x8004, 0x8006 }) SendMessageW(f.Handle, FlashWin.Msg, code, 123);
      flashed = f.Flashed.Count(h => h == 123); f.DestroyHandle();
      try { Toasts.Showing(); scan = "ok"; } catch (Exception e) { scan = e.Message; }
      try {   // the control center: with music, with nothing, offline, and with a cover that isn't a picture
        string dir = Path.Combine(Tmp, "center"); Directory.CreateDirectory(dir);
        var core = new AppCore(new AppOptions { ConfigDir = dir, Name = "PC-A", Shot = "none" }, null) { C = new Config { Peer = "PC-B", Link = true, KmHost = "PC-A", Hp = "PC-A" } }; core.S.Key = new byte[32]; core.Demo("me");
        var w = new ControlCenter(core, () => { }, true); w.Show(); string Text(string n) { return ((System.Windows.Controls.TextBlock)w.FindName(n)).Text; }
        w.Refresh(); var said = new List<string> { Text("PeerTitle") }; w.Demo(); w.Refresh(); said.Add(Text("PeerTitle") + ((System.Windows.UIElement)w.FindName("PeerNote")).Visibility);
        bool mon = core.C.Monitor; ((System.Windows.Automation.Provider.IToggleProvider)new System.Windows.Automation.Peers.ToggleButtonAutomationPeer((System.Windows.Controls.Primitives.ToggleButton)w.FindName("QMon"))).Toggle();
        if (core.C.Monitor == mon) said.Add("a screen reader can't switch a tile");
        core.S.PeerNow = new NowPlaying(); core.S.MyNow = null; w.Refresh(); said.Add(Text("PeerTitle") + ((System.Windows.UIElement)w.FindName("MeCard")).Visibility);
        core.S.PeerNow = new NowPlaying { Title = "X", Art = "bad" }; core.S.PeerArt = new Player.Cover { Id = "bad", Jpeg = new byte[50] }; w.Refresh(); said.Add(Text("PeerTitle") + ((System.Windows.UIElement)w.FindName("PeerNote")).Visibility);
        core.S.PeerSeen = DateTime.MinValue; w.Refresh(); said.Add(Text("PeerTitle")); center = string.Join("|", said);
      } catch (Exception e) { center = e.ToString(); }
    });
    th.SetApartmentState(ApartmentState.STA); th.Start(); Check(th.Join(20000), "alert: the look at the notifications ends");
    Check(flashed == 1, "alert: a flashing taskbar button is seen, once (" + flashed + ")"); Check(scan == "ok", "alert: notifications can be looked at: " + scan);
    Check(center == "Update DeskGlide there|Late Train HomeHidden|Nothing playingCollapsed|XVisible|Not connected", "control center: " + center);
  }

  // In the loopback test: A has the keyboard and mouse, its pointer a little left of the edge toward B
  static void StayChecks(Link A, Link B, Func<List<string>> took) {
    void Home() { A.Panic(); Until(() => !A.Active && !B.Controlled); A.SetCursor(1900, 540); took(); }
    A.StayMods = 3; A.StayVk = 0x28; Home();   // Ctrl+Alt+Down
    A.Stay = true; A.FeedMouse(30, 0, 0, 0); Check(!Until(() => A.Active, 300), "stay: the pointer doesn't cross");
    A.Stay = false; A.FeedMouse(30, 0, 0, 0); Check(Until(() => A.Active && B.Controlled), "stay: off again, it crosses"); took();
    // the key, typed while the keyboard is on the other PC, with its repeats
    A.FeedKey(0xA2, 0x1D, 0, 1); A.FeedKey(0xA4, 0x38, 0, 2); for (int i = 0; i < 5; i++) A.FeedKey(0x28, 0x50, 1, 3 + i);
    Check(Until(() => A.Stay), "stay: turned on by its key on the other PC"); Thread.Sleep(100); Check(A.Stay, "stay: held down, it counts once");
    Check(!took().Any(x => x.StartsWith("key 50")), "stay: the key isn't typed on the other PC");
    A.FeedKey(0x28, 0x50, 0x81, 9); A.FeedKey(0xA4, 0x38, 0x80, 10); A.FeedKey(0xA2, 0x1D, 0x80, 11);
    for (int i = 0; i < 3; i++) A.FeedMouse(-400, 0, 0, 0);
    Check(!Until(() => !A.Active, 300) && B.Controlled, "stay: the pointer doesn't come back either");
    A.Panic(); Check(Until(() => !A.Active && !B.Controlled) && !A.Stay, "stay: the panic key ends it"); A.SetCursor(500, 300);
    A.Stay = true; took(); A.Go = true; Check(Until(() => A.Active && B.Controlled) && !A.Stay && !A.Go, "go: crosses without the edge, and ends stay");
    A.Go = true; Check(Until(() => !A.Go) && A.Active, "go: already there, nothing happens"); Home();
    B.Go = true; Check(Until(() => !B.Go) && !B.Active && !A.Active, "go: only the PC with the keyboard can");
    A.StayMods = A.StayVk = 0;
    // a file drag to a PC with admin control: the button, held since before the crossing, is pressed there on request
    A.SetCursor(1900, 540); A.FeedMouse(0, 0, 0x1, 0); A.FeedMouse(30, 0, 0, 0); Until(() => A.Active && B.Controlled); Thread.Sleep(100); took();
    A.PressThere(); var ev = new List<string>(); Check(Until(() => { ev.AddRange(took()); return ev.Any(x => x.StartsWith("button 0 down")); }, 1000), "drag: the held button is pressed on the other PC");
    A.FeedMouse(0, 0, 0x2, 0); Check(Until(() => { ev.AddRange(took()); return ev.Any(x => x.StartsWith("button 0 up")); }, 1000), "drag: and let go there"); ev.Clear();
    A.PressThere(); Thread.Sleep(200); Check(!took().Any(x => x.StartsWith("button 0 down")), "drag: not pressed once it was let go"); Home();
  }
}
