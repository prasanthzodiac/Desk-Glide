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

    // waking a PC that never answers: told at the first try and once more at the fourth, not every time
    var told = Enumerable.Range(0, 20).Select(i => Wol.Tell(i, "PC-B")).ToList();
    Check(told[0].StartsWith("Waking PC-B") && told[3].StartsWith("PC-B didn't wake up after 3 tries") && told.Count(x => x != "") == 2, "wake: a PC that doesn't answer is announced twice, not every time");

    // the hotkeys
    var keys = new[] { cf.HotkeyPeer, cf.HotkeyMe, cf.PanicKey, cf.HotkeyStay, cf.HotkeyMedia };
    Check(keys.All(k => Rules.ParseHotkey(k)?.Text == k) && keys.Distinct().Count() == keys.Length, "hotkeys: all valid, none twice");

    // taskbar flashes reach the hidden window; other shell messages don't count
    int flashed = -1; string scan = null;
    var th = new Thread(() => {
      var f = new FlashWin(); foreach (int code in new[] { 6, 1, 4, 0x8004, 0x8006 }) SendMessageW(f.Handle, FlashWin.Msg, code, 123);
      flashed = f.Flashed.Count(h => h == 123); f.DestroyHandle();
      try { Toasts.Showing(); scan = "ok"; } catch (Exception e) { scan = e.Message; }
    });
    th.SetApartmentState(ApartmentState.STA); th.Start(); Check(th.Join(20000), "alert: the look at the notifications ends");
    Check(flashed == 1, "alert: a flashing taskbar button is seen, once (" + flashed + ")"); Check(scan == "ok", "alert: notifications can be looked at: " + scan);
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
  }
}
