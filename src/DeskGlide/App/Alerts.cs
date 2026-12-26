using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows.Automation;

namespace DeskGlide;

// For the PC you can't see: an alert when an app there wants you, its play and pause, and keeping the mouse on one PC.

// An app that wants attention, in the state message ('al'): only its name, never what the notification says
public class AppAlert {
  public long T; public string App = "";
  public JsonObject Json() { return new JsonObject { ["t"] = T, ["a"] = App }; }
  public static AppAlert From(JsonNode n) { return n is JsonObject o && Ps.Long(o["t"]) > 0 ? new AppAlert { T = Ps.Long(o["t"]), App = Rules.AppName(Ps.Str(o["a"])) } : null; }
}
// A media key for the other PC ('mk'): "play" (play or pause), "next" or "prev"
public class MediaCmd {
  public long T; public string C = "";
  public JsonObject Json() { return new JsonObject { ["t"] = T, ["c"] = C }; }
  public static MediaCmd From(JsonNode n) { return n is JsonObject o && Ps.Long(o["t"]) > 0 && Rules.MediaVk(Ps.Str(o["c"])) != 0 ? new MediaCmd { T = Ps.Long(o["t"]), C = Ps.Str(o["c"]) } : null; }
}

public static partial class Rules {
  // A name fit for a one-line notification; it comes from other programs, and from the other PC
  public static string AppName(string s) {
    s = new string((s ?? "").Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format).ToArray()).Trim();
    return s == "" ? "An app" : s.Length > 60 ? s.Substring(0, 60).TrimEnd() + "..." : s;
  }
  // Watch for apps that want attention: only while the mouse is on the other PC, and that one shows them
  public static bool AlertWatch(Config c, AppState s, bool online) { return c.Alerts && online && s.Active == "peer" && s.PeerCx.Contains("alert"); }
  public static bool AlertDue(AppState s, string app, DateTime now) {   // the same app at most every 30 s: a chat flashes for every message
    return !Eq(app, "DeskGlide") && !(s.AlertedAt.TryGetValue(app, out var at) && now >= at && (now - at).TotalSeconds < 30);
  }
  public static int MediaVk(string c) { return c == "play" ? 0xB3 : c == "next" ? 0xB0 : c == "prev" ? 0xB1 : 0; }
}

// Taskbar buttons that start flashing: Windows tells every window registered for shell messages. Needs a top-level window
// (never shown), so MsgWin can't do it.
sealed class FlashWin : System.Windows.Forms.NativeWindow {
  [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string s);
  public static readonly uint Msg = RegisterWindowMessageW("SHELLHOOK");
  public readonly Queue<IntPtr> Flashed = new();
  public FlashWin() { CreateHandle(new System.Windows.Forms.CreateParams { Caption = "DeskGlide alerts" }); RegisterShellHookWindow(Handle); }
  protected override void WndProc(ref System.Windows.Forms.Message m) {
    if (m.Msg == Msg && (m.WParam.ToInt64() & 0xFFFF) == 0x8006 && Flashed.Count < 50) Flashed.Enqueue(m.LParam);   // HSHELL_FLASH
    base.WndProc(ref m);
  }
}

// The notifications on screen, by app. An app outside the Store can't ask Windows for them, but Windows' accessibility tree
// names each part of the pop-up: only "SenderName", the app, is read, never the title or the text.
static class Toasts {
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr p, int flags, StringBuilder s, ref int n);

  public static List<(string Id, string App)> Showing() {
    var o = new List<(string, string)>(); IntPtr h = IntPtr.Zero;
    while ((h = FindWindowExW(IntPtr.Zero, h, "Windows.UI.Core.CoreWindow", null)) != IntPtr.Zero) {
      if (!Path.GetFileName(ExeOf(h)).Equals("ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase)) continue;
      var root = AutomationElement.FromHandle(h);
      var ask = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
      ask.Add(AutomationElement.NameProperty); ask.Add(AutomationElement.RuntimeIdProperty);
      using (ask.Activate())
        foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "SenderName")))
          o.Add((string.Join(".", e.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty) as int[] ?? new int[0]), e.Cached.Name));
    }
    return o;
  }
  static string ExeOf(IntPtr h) {
    GetWindowThreadProcessId(h, out int pid); IntPtr p = OpenProcess(0x1000, false, pid);   // QUERY_LIMITED_INFORMATION: works for admin apps too
    if (p == IntPtr.Zero) return "";
    try { var s = new StringBuilder(1024); int n = s.Capacity; return QueryFullProcessImageNameW(p, 0, s, ref n) ? s.ToString() : ""; } finally { CloseHandle(p); }
  }
  // The app a window belongs to, by its program's own name; not by the window's title, which can show a document or a chat
  public static string AppOf(IntPtr h) {
    string exe = ExeOf(h); if (exe == "" || Path.GetFileName(exe).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return "";
    string d = null; try { d = FileVersionInfo.GetVersionInfo(exe).FileDescription; } catch { }
    return string.IsNullOrWhiteSpace(d) ? Path.GetFileNameWithoutExtension(exe) : d;
  }
}

public partial class AppCore {
  public event Action<string, string> Alerted;   // an app on the other PC wants attention: the app, that PC
  FlashWin flash; bool watching; int scanning; DateTime scanAt = DateTime.MinValue; HashSet<string> showing;
  volatile List<(string Id, string App)> scanned;

  void PollAlerts(DateTime now, bool online) {   // twice a second
    bool watch = Rules.AlertWatch(C, S, online);
    if (watch != watching) { watching = watch; showing = null; scanned = null; flash?.Flashed.Clear(); }
    if (!watch) { flash?.Flashed.Clear(); return; }
    flash ??= new FlashWin();
    while (flash.Flashed.Count > 0) Notice(Toasts.AppOf(flash.Flashed.Dequeue()), now);
    var got = scanned; scanned = null;
    if (got != null) {
      if (showing != null) foreach (var (id, app) in got) if (!showing.Contains(id)) Notice(app, now);
      showing = got.Select(x => x.Id).ToHashSet();   // the first look only learns what was on screen already: it was seen
    }
    // ponytail: asked once a second, off this thread (the shell can be slow to answer); a pop-up stays at least 5 s
    if (now >= scanAt && Interlocked.CompareExchange(ref scanning, 1, 0) == 0) {
      scanAt = now.AddSeconds(1);
      Task.Run(() => { try { scanned = Toasts.Showing(); } catch { } finally { Volatile.Write(ref scanning, 0); } });
    }
  }
  void Notice(string app, DateTime now) {
    app = Rules.AppName(app); if (!Rules.AlertDue(S, app, now)) return;
    S.AlertedAt[app] = now; S.AlertOut = new AppAlert { T = Math.Max(Ps.NowMs, (S.AlertOut?.T ?? 0) + 1), App = app };
    Say("Alert sent to " + PeerLabel + ".");   // not which app: the log can end up in a bug report
    SendState();   // and again with the next ones for 15 s. ponytail: two apps within 2 s share the slot, the first is sent once
  }
  // From the other PC's state message: each alert and media key once
  void TakeExtras(JsonObject m, string from) {
    var a = AppAlert.From(m["al"]);
    if (a != null && a.T > S.AlertSeen) { S.AlertSeen = a.T; if (C.Alerts && S.Active == "me") { Say("Alert from " + from + "."); Alerted?.Invoke(a.App, from); } }
    var k = MediaCmd.From(m["mk"]);
    if (k != null && k.T > S.MediaSeen) { S.MediaSeen = k.T; MediaHere(k.C); }
    if (Ps.Bool(m["wp"])) { if (S.PeerWants < DateTime.UtcNow) readAt = DateTime.MinValue; S.PeerWants = DateTime.UtcNow.AddSeconds(5); } else S.PeerWants = DateTime.MinValue;   // it says so every 2 s
    if (S.Panel && NowPlaying.From(m["np"]) is { } np) S.PeerNow = np;
    S.PeerHanded = Ps.Bool(m["dh"]); S.PeerReady = Ps.Str(m["dw"]);   // a file drag through the admin service (Drag.cs)
    S.PeerIdle = Ps.Int(m["ui"]);   // an older version doesn't say: in use
    if (m["lw"] is JsonObject lw && Rules.TakeLook(C, Ps.IntMap(lw))) SaveConfig();
    bool stay = Ps.Bool(m["sy"]);
    if (stay != S.PeerStay) { S.PeerStay = stay; if (S.Active == "me") Say(stay ? "The mouse stays on this PC. Press the same keys again to let it cross." : "The mouse can cross again.", "info"); }
  }
  [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);
  void PressMedia(int vk) {
    keybd_event((byte)vk, 0, 1, (IntPtr)Link.OwnTag); keybd_event((byte)vk, 0, 3, (IntPtr)Link.OwnTag);   // tagged: Link's hooks let it through
  }

  // ---------- from the window, the tray and the hotkeys ----------
  public bool CanMedia { get { return PeerOnline && S.PeerCx.Contains("media"); } }
  public void Media(string cmd) {   // play or pause, next, previous: on the other PC
    if (Rules.MediaVk(cmd) == 0) return;
    if (!CanMedia) { Say(!Paired ? "Pair your PCs first." : PeerOnline ? PeerLabel + " needs this DeskGlide version for that. Update it there." : PeerLabel + " isn't connected.", "info"); return; }
    S.MediaOut = new MediaCmd { T = Math.Max(Ps.NowMs, (S.MediaOut?.T ?? 0) + 1), C = cmd }; SendState();
  }
  public void SetAlerts(bool on) { if (C.Alerts != on) { C.Alerts = on; SaveConfig(); } }   // sending and showing them; this PC only, not synced
  // The keyboard and mouse to the other PC, as if they had crossed the edge (an alert was clicked)
  public void GoToPeer() {
    var l = S.Link;
    if (l != null && l.Up && l.Sender) l.Go = true;
    else if (l != null && l.Up && l.Controlled) l.Panic();   // they came from there: give them back
    else if (Rules.SvcOn(S.Svc) && S.Svc["controlled"] == "1") SvcPipe.Call(SvcPipe.Name, "panic", 500, true);
    else ShowPc("peer");
  }
  // Keep the mouse on the PC it is on now. The keyboard PC decides, as with every crossing. Not saved: a restart lets it cross.
  public bool CanStay { get { return S.Link != null && S.Link.Sender; } }
  public void SetStay(bool on) {
    if (!CanStay) { Say(C.Link && C.KmHost != "" && !Ps.Eq(C.KmHost, Name) ? "Do that on " + C.KmHost + ": its keyboard and mouse are the shared ones." : "Turn on keyboard and mouse sharing first.", "info"); return; }
    S.Link.Stay = on; FollowStay(S.Link);
  }
  void FollowStay(Link l) {
    if (!l.Sender) l.Stay = false;
    if (l.Stay == S.Stay) return;
    S.Stay = l.Stay;
    string pc = S.Active == "peer" ? PeerLabel : "this PC", kind = S.Active == "peer" ? "" : "info";   // the other PC shows it, if that is where the user looks
    Say(S.Stay ? "The mouse stays on " + pc + ". Press " + C.HotkeyStay + " to let it cross again." : "The mouse can cross again.", kind);
    SendState();
  }
}
