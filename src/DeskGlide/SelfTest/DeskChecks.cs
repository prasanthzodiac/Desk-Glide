using System.Linq;
using System.Text.Json.Nodes;

namespace DeskGlide;

// Keeping the PC awake that isn't used, copied text with its formatting, brightness and volume for each PC, and what a monitor
// says about itself. No monitor is asked or changed here.
public static partial class SelfTest {
  static void DeskChecks() {
    // awake
    var cf = new Config { Peer = "PC-B" }; var st = new AppState { Active = "peer", Screen = "PC-A" }; cf.Look.Clear();
    Check(Rules.StayAwake(cf, st, true, true, false), "awake: while the other PC is used");
    Check(!Rules.StayAwake(cf, st, true, false, false) && Rules.StayAwake(cf, st, true, false, true), "awake: not on battery, unless files are on their way");
    Check(!Rules.StayAwake(cf, st, false, true, false), "awake: not once the other PC is gone"); st.PeerIdle = Rules.IdleMax; Check(!Rules.StayAwake(cf, st, true, true, false), "awake: not when nobody uses the other PC either");
    st.PeerIdle = 0; st.Active = "me"; Check(!Rules.StayAwake(cf, st, true, true, false), "awake: here Windows decides"); st.Active = "peer"; cf.KeepAwake = false; Check(!Rules.StayAwake(cf, st, true, true, false), "awake: switched off");
    st.Idle = 42; Check(Ps.Int(Json(Rules.StateJson(cf, st, "PC-A"))["ui"]) == 42, "awake: idle time in the state message");

    // text with its formatting
    string html = "Version:0.9\r\nStartHTML:0000000105\r\n<html><body><!--StartFragment--><b>Gr\u00fc\u00dfe</b> <a href=\"https://example.com\">x</a><!--EndFragment--></body></html>", rtf = @"{\rtf1\ansi {\b Hi}}";
    Check(Rules.RichClip("plain", null, "") == null, "formatted copy: plain text stays plain");
    byte[] rich = Rules.RichClip("Gr\u00fc\u00dfe x", html, rtf); var d = Rules.RichData(rich);
    Check(d.GetText(System.Windows.Forms.TextDataFormat.UnicodeText) == "Gr\u00fc\u00dfe x" && d.GetText(System.Windows.Forms.TextDataFormat.Html) == html && d.GetText(System.Windows.Forms.TextDataFormat.Rtf) == rtf, "formatted copy: text, HTML and rich text arrive as they were");
    byte[] raw = Native(d, "HTML Format");   // on this thread: it is the app's kind (STA), and the data belongs to it
    Check(raw != null && Encoding.UTF8.GetString(raw).TrimEnd('\0') == html, "formatted copy: Windows gets the HTML byte for byte, in UTF-8");   // its header counts bytes
    d = Rules.RichData(Rules.RichClip("t", html, null)); Check(!d.ContainsText(System.Windows.Forms.TextDataFormat.Rtf) && d.ContainsText(System.Windows.Forms.TextDataFormat.Html), "formatted copy: only the kinds there were");
    string big = new string('a', 5 << 20); d = Rules.RichData(Rules.RichClip("t", html, big)); Check(d.ContainsText(System.Windows.Forms.TextDataFormat.Html) && !d.ContainsText(System.Windows.Forms.TextDataFormat.Rtf), "formatted copy: a document full of pictures goes without its rich text");
    Check(Rules.RichClip("t", big, big) == null, "formatted copy: both too big: plain text"); Check(Rules.Caps.Contains("rich"), "formatted copy: announced in cx");

    // Windows lets this app ask what plays (from the Store: only with globalMediaControl in the package). What it is isn't printed
    string no = null; try { if (!Task.Run(async () => await Player.Read()).Wait(8000)) no = "no answer"; } catch (Exception e) { no = e.InnerException?.Message ?? e.Message; }
    Check(no == null, "now playing: Windows lets this app ask: " + no);

    // what a monitor says it can do: a real MSI's, one without spaces, one without input switching, odd ones
    string msi = "(prot(monitor)type(LCD)model(MSI)cmds(01 02 03 07 0C E3 F3)vcp(04 10 12 14(04 05 08 0B) 16 18 1A 60( 11 12 0F) CC(00 01 60 03) D6(05)) mswhql(1)asset_eep(40)mccs_ver(2.2))";
    Check(Rules.CapsInputs(msi).SequenceEqual(new[] { 0x11, 0x12, 0x0F }), "monitor: inputs from its own list");
    Check(Rules.CapsInputs("(vcp(021014(05 08)60(0F1112)62))").SequenceEqual(new[] { 0x0F, 0x11, 0x12 }), "monitor: a list without spaces");
    Check(Rules.CapsInputs("(vcp(02 10 CC(60 61) 62))") == null, "monitor: 60 inside another code's values isn't input switching");
    Check(Rules.CapsInputs("(vcp(10 60 62))").Length == 0 && Rules.CapsInputs("") == null && Rules.CapsInputs(null) == null && Rules.CapsInputs("vcp") == null && Rules.CapsInputs("(vcp(60(11") != null, "monitor: listed without numbers, no list, a cut one");

    // brightness and volume for each PC
    var was = new Dictionary<string, int> { ["bright"] = 50, ["volume"] = 130, ["evil"] = 1 };
    Check(Rules.TakeLook(cf, was) && cf.Look["bright"] == 50 && cf.Look.Count == 1, "monitor: the other PC's first change leaves this PC what it had"); was["bright"] = 10;
    Check(!Rules.TakeLook(cf, was) && cf.Look["bright"] == 50 && !Rules.TakeLook(cf, null), "monitor: later ones don't change it");
    cf.LookWas["bright"] = 70; Check(Ps.Int(Json(Rules.StateJson(cf, st, "PC-A"))["lw"]["bright"]) == 70, "monitor: sent to the other PC");
    string p = Path.Combine(Tmp, "look.json"); cf.Save(p); var c2 = Config.Load(p, "PC-A"); Check(c2.Look["bright"] == 50 && c2.LookWas["bright"] == 70 && !c2.KeepAwake, "monitor: kept across a restart");
    var mons = new List<MonInfo> { new() { Id = "A" }, new() { Id = "B" }, new() { Id = "C" } }; cf.MonOff.Add("A"); st.PeerInputs["B"] = 17;
    Check(Rules.LookIds(mons, cf, st).SequenceEqual(new[] { "B" }), "monitor: only the shared one is dimmed"); cf.MonOff.Add("B"); Check(Rules.LookIds(mons, cf, st).Count == 3, "monitor: none shared: this PC's own");
  }

  // What another app would get for a clipboard format: over OLE, as from the real clipboard
  static byte[] Native(System.Windows.Forms.DataObject d, string format) {
    var ask = new System.Runtime.InteropServices.ComTypes.FORMATETC { cfFormat = (short)System.Windows.Forms.DataFormats.GetFormat(format).Id, dwAspect = System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL };
    ((System.Runtime.InteropServices.ComTypes.IDataObject)d).GetData(ref ask, out var m);
    IntPtr p = GlobalLock(m.unionmember); try { var b = new byte[(int)GlobalSize(m.unionmember)]; Marshal.Copy(p, b, 0, b.Length); return b; } finally { GlobalUnlock(m.unionmember); GlobalFree(m.unionmember); }
  }
  [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
  [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
  [DllImport("kernel32.dll")] static extern IntPtr GlobalSize(IntPtr h);
  [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr h);
}
