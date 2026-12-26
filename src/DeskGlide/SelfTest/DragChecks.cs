using System.Linq;

namespace DeskGlide;

// Dragging files across the edge (App/Drag.cs): its decisions only. No real drag, no catcher window, the cursor untouched.
public static partial class SelfTest {
  static void DragChecks() {
    // where the catcher goes: the outer edge toward the other PC, near the pointer's monitor's edge, without the dead corners
    static string Z(Mon m) { return m.L + "," + m.T + "," + m.R + "," + m.B; }
    Check(Geo.Catch(One, 1910, 540, 'r', 24, 3, 8, out Mon z) && Z(z) == "1917,8,1920,1072", "catcher: along the right edge, dead corners left out");
    Check(!Geo.Catch(One, 1890, 540, 'r', 24, 3, 8, out z) && !Geo.Catch(One, 1919, 4, 'r', 24, 3, 8, out z) && !Geo.Catch(One, 1919, 540, 'l', 24, 3, 8, out z) && !Geo.Catch(One, 5000, 540, 'r', 24, 3, 8, out z), "catcher: not far from the edge, in a corner, at the other edge, off the monitors");
    Check(Geo.Catch(One, 3, 540, 'l', 24, 3, 8, out z) && Z(z) == "0,8,3,1072" && Geo.Catch(One, 960, 1075, 'd', 24, 3, 8, out z) && Z(z) == "8,1077,1912,1080", "catcher: left and bottom edges");
    Check(!Geo.Catch(Two, 2550, 700, 'r', 24, 3, 8, out z) && Geo.Catch(Two, 4470, 700, 'r', 24, 3, 8, out z) && Z(z) == "4477,188,4480,1252", "catcher: not between monitors; on the outer one");
    Check(Geo.Catch(Two, 2550, 100, 'r', 24, 3, 8, out z) && Z(z) == "2557,8,2560,1432" && Geo.Catch(Two, 3000, 185, 'u', 24, 3, 8, out z) && Z(z) == "2568,180,4472,183", "catcher: outer edges of uneven monitors");
    foreach (int y in new[] { 4, 8, 540, 1071, 1072 })   // it shows exactly where Link crosses
      Check(Geo.Catch(One, 1919, y, 'r', 24, 3, 8, out z) == Geo.Leave(One, 1919, y, 3, 0, 'r', 8) >= 0, "catcher and crossing agree at y " + y);

    // 'dr': the drag's offer id, only with file copy on; a 5.x message has none
    Check(Rules.Caps.Contains("drag"), "drag announced in cx");
    var cf = new Config { Files = true, Link = true }; var st = new AppState { DragOut = "ab12" };
    Check(Ps.Str(Json(Rules.StateJson(cf, st, "PC-A"))["dr"]) == "ab12", "drag: offer id in the state message");
    st.DragOut = ""; Check(Ps.Str(Json(Rules.StateJson(cf, st, "PC-A"))["dr"]) == "", "drag: nothing while no drag");
    st.DragOut = "ab12"; cf.Files = false; Check(Ps.Str(Json(Rules.StateJson(cf, st, "PC-A"))["dr"]) == "", "drag: nothing while file copy is off");
    Check(Ps.Str(Json("{\"n\":\"PC-B\",\"fo\":{\"id\":\"x\",\"n\":1,\"b\":5}}")["dr"]) == "", "drag: a 5.x message reads as no drag");

    // only with a 6.x PC that announces it, files on, Link on, and an app (not the admin service) holding the button
    var c = new Config { Files = true, Link = true }; var s6 = new AppState { PeerCx = new() { "log", "drag" } }; var s5 = new AppState();
    Check(Rules.DragOut(c, s6) && Rules.DragIn(c, s6), "drag: both ways with a 6.x PC");
    Check(!Rules.DragOut(c, s5) && !Rules.DragIn(c, s5), "drag: never with a 5.x PC (no 'drag' in cx)");
    c.Files = false; Check(!Rules.DragOut(c, s6) && !Rules.DragIn(c, s6), "drag: not while file copy is off"); c.Files = true;
    c.Link = false; Check(!Rules.DragOut(c, s6) && !Rules.DragIn(c, s6), "drag: not without Link"); c.Link = true;
    c.PeerAdmin = true; Check(!Rules.DragOut(c, s6) && Rules.DragIn(c, s6), "drag: not out to a PC with admin control whose app can't take part"); s6.PeerCx.Add("adrag"); Check(Rules.DragOut(c, s6), "drag: out to a PC with admin control"); s6.PeerCx.Remove("adrag"); c.PeerAdmin = false;
    var sv = new SvcStatus { ["enabled"] = "1", ["paired"] = "1" }; s6.Svc = sv; Check(Rules.DragOut(c, s6) && !Rules.DragIn(c, s6), "drag: from a PC with admin control; into it only when the other side can press there"); s6.PeerCx.Add("adrag"); Check(Rules.DragIn(c, s6), "drag: into a PC with admin control"); s6.PeerCx.Remove("adrag"); s6.Svc = null;
    var hs = new AppState { DragOut = "ab12", DragHanded = true, DragReady = "cd34" }; var hm = Json(Rules.StateJson(cf, hs, "PC-A")); Check(Ps.Bool(hm["dh"]) && Ps.Str(hm["dw"]) == "cd34", "drag: handed over and ready, in the state message"); hs.DragOut = ""; Check(!Ps.Bool(Json(Rules.StateJson(cf, hs, "PC-A"))["dh"]), "drag: nothing handed over once it ended");

    // the other PC: start once per offer, with control here and the button still held there, within the limit
    var o = Rules.FileOffer("id1", new[] { @"C:\x\a.txt" }, 1000);
    Check(Rules.StartDrag("id1", o, "", true, false, 1 << 20), "drag in: starts");
    Check(!Rules.StartDrag("id1", o, "", true, true, 1 << 20) && !Rules.StartDrag("id1", o, "", false, false, 1 << 20) && !Rules.StartDrag("id1", o, "id1", true, false, 1 << 20), "drag in: not after the release, without control, or twice");
    Check(!Rules.StartDrag("id2", o, "", true, false, 1 << 20) && !Rules.StartDrag("", o, "", true, false, 1 << 20) && !Rules.StartDrag("id1", null, "", true, false, 1 << 20) && !Rules.StartDrag("id1", o, "", true, false, 999), "drag in: not for another offer, none, or over the limit");

    // the release: drop, wait a little, or paste later
    const int MB = 1 << 20;
    Check(Rules.DragWait(true, false, 0, 0, 0, 10) == "drop" && Rules.DragWait(false, true, 5, 5, 1, 10) == "none", "drop: files here; failed");
    Check(Rules.DragWait(false, false, 0, 0, 0.5, 10) == "wait" && Rules.DragWait(false, false, 0, 0, 3, 10) == "later", "drop: the file list not in yet: a moment, then later");
    Check(Rules.DragWait(false, false, 10 * MB, 50 * MB, 1, 10) == "wait" && Rules.DragWait(false, false, 10 * MB, 500 * MB, 1, 10) == "later" && Rules.DragWait(false, false, 10 * MB, 0, 1, 10) == "wait", "drop: waits only for what comes within the cap");

    // the press on the other PC: recorded, not injected, under the self-test
    var lk = new Link(); lk.Press(true); lk.Controlled = true; lk.Press(true);
    Check(lk.Injected.Count(x => x.EndsWith("|button 0 down")) == 2, "drag in: the left button pressed here, both ways");
  }
}
