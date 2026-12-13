using System.Linq;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;

namespace DeskGlide;

// Share a window (DeskGlide 6, 'share' in cx): one window of the sharing PC, live in a window on the viewing PC, usable there
// with its mouse and keyboard. The monitor doesn't switch.
//
// The sharing PC announces the window in its state message ('sh' = { id, t = title, w, h, c = the viewer may control it });
// the viewing PC opens a viewer, which connects to the file port (TCP, control port + 1) like a file transfer: same nonces,
// same session key (Dg.SessionKey "files"), same frames (Files.WriteFrame: AES-CBC + HMAC, direction and sequence in the
// MAC), and the same reverse connection when a firewall blocks connections in. Its request is "share:<id>". Then:
//   sharing -> viewer ('S' frames): "ok"; per picture "jpg\t<seq>\t<bytes>\t<w>\t<h>" and the JPEG in frames of up to 64 KB;
//     "p" (still alive) after 3 s without a picture; "end" when the share stopped. A wrong or old id gets "gone".
//   viewer -> sharing ('R' frames), one event each: "a\t<seq>" (picture shown), "p" (alive, every 3 s),
//     "m\t<x>\t<y>" move, "b\t<button 0-4>\t<1 down, 0 up>\t<x>\t<y>", "w\t<delta>\t<x>\t<y>" wheel, "W\t..." sideways wheel,
//     "k\t<vk>\t<scan code>\t<flags: 1 extended, 2 up>". x and y are 0..65535 across the picture (= the window).
// The viewer closing (or its Stop) goes in the viewing PC's state message: 'shx' = the id it closed. Either PC stops a share.
// Flow: at most 2 pictures unacknowledged and at most Fps per second; while the viewer lags, newer frames replace older ones
// on the sharing PC (dropped, never queued), and the JPEG quality follows how long the viewer takes to acknowledge.
public static class Share {
  public const string Cap = "share";
  public static int MaxSide = 2560, Fps = 15;              // ponytail: constants for now; a setting when someone needs sharper or smoother
  // ---- the sharing PC ----
  public static volatile string Id = "";                   // the window shared now ("" = none), as announced in 'sh'
  public static IntPtr Hwnd;
  public static volatile bool Control = true;              // "Let <peer> control this window"
  public static volatile string Stats = "";                // "15 fps, 1800 kbit/s" while a viewer is connected
  public static volatile bool Watching;                    // a viewer is connected now
  public static readonly ConcurrentQueue<string> Injected = new();   // with Link.NoInject (the self-test): what would have been injected
  static int gen;                                          // the newest session; an older one (the viewer reconnected) ends

  public static void Start(IntPtr hwnd, bool control) { Hwnd = hwnd; Control = control; Id = Dg.Hex(Dg.Random(8)); }
  public static void Stop() { Id = ""; Hwnd = IntPtr.Zero; }
  public static bool Alive { get { return Hwnd != IntPtr.Zero && IsWindow(Hwnd); } }

  // What the "Share a window" menu item and button say, and whether they do anything (sharing: they stop it)
  public static string MenuText(bool paired, bool online, List<string> peerCx, string peer, string sharing, out bool enabled) {
    enabled = sharing != null || (paired && online && peerCx.Contains(Cap));
    if (sharing != null) return "Stop sharing \"" + Short(sharing, 40) + "\"";
    if (!paired) return "Share a window (pair first)";
    if (!online) return "Share a window with " + peer + " (not connected)";
    if (!peerCx.Contains(Cap)) return "Share a window: " + peer + " needs this DeskGlide version";
    return "Share a window with " + peer + "...";
  }
  public static string Short(string s, int n) { s ??= ""; return s.Length > n ? s.Substring(0, n - 1) + "…" : s; }

  // Files.ServeStream hands over "share:<id>" here, after the handshake: the session runs on that connection's thread.
  internal static void Serve(Stream s, byte[] k, string id, long rx, long tx) {
    IntPtr h = Hwnd;
    if (id == "" || id != Id || !Alive) { Text(s, k, ref tx, "gone"); return; }
    Capture cap;
    try { cap = Capture.Start(h); } catch (Exception e) { Text(s, k, ref tx, "end\t" + e.Message); return; }
    int mine = Interlocked.Increment(ref gen);
    var pace = new Pace(); Watching = true;
    try {
      using (cap) Session(s, k, rx, tx, cap.Next, () => mine == gen && id == Id && !cap.Closed, e => Input(e, h), pace, () => Stats = pace.Text(Ms));
    } finally { if (mine == gen) { Watching = false; Stats = ""; } }
  }

  // One viewer: pictures out on this thread, its events in on another. next: the newest picture, or null if none within ms.
  internal static void Session(Stream s, byte[] k, long rx, long tx, Func<int, Pic> next, Func<bool> on, Action<Ev> input, Pace pace, Action tick = null) {
    s.ReadTimeout = 15000;   // the viewer says "p" every 3 s
    bool dead = false;
    Text(s, k, ref tx, "ok");
    var reader = new Thread(() => {
      try {
        while (true) {
          var e = Ev.Parse(Encoding.UTF8.GetString(Files.ReadFrame(s, k, 'R', rx++)));
          if (e.Kind == 'a') pace.Acked(e.A, Ms);
          else if (e.Kind != 'p' && e.Kind != 0) input(e);
        }
      } catch { } finally { dead = true; }
    });
    reader.IsBackground = true; reader.Start();
    long seq = 0, quiet = Ms;
    try {
      while (!dead && on()) {
        tick?.Invoke();
        int wait = pace.Wait(Ms);
        if (wait > 0) { Thread.Sleep(Math.Min(wait, 20)); continue; }
        using var p = next(250);
        if (p == null) { if (Ms - quiet > 3000) { Text(s, k, ref tx, "p"); quiet = Ms; } continue; }
        byte[] jpg = Capture.Encode(p.B, p.W, p.H, MaxSide, pace.Q, out int w, out int h);
        long at = Ms;
        Text(s, k, ref tx, "jpg\t" + seq + "\t" + jpg.Length + "\t" + w + "\t" + h);
        for (int o = 0; o < jpg.Length; o += 65536) Files.WriteFrame(s, k, 'S', tx++, jpg, o, Math.Min(65536, jpg.Length - o));
        pace.Sent(seq++, at, jpg.Length); quiet = Ms;
      }
      if (!dead) { Text(s, k, ref tx, "end"); reader.Join(2000); }   // the viewer closes first: closing with its acks unread would reset the connection and could lose "end"
    } catch (IOException) { } catch (ObjectDisposedException) { }
    finally { input(new Ev { Kind = 'x' }); }   // gives back every key and button the viewer held
  }
  static void Text(Stream s, byte[] k, ref long tx, string t) { var b = Encoding.UTF8.GetBytes(t); Files.WriteFrame(s, k, 'S', tx++, b, 0, b.Length); }
  internal static long Ms { get { return Environment.TickCount64; } }

  // ---------- input from the viewer, into the shared window ----------
  // SendInput, after bringing the window to the front: works for every normal app (Win32, WPF, Chromium, UWP), unlike posted
  // mouse messages, which many apps ignore. Limits: a window of an app running as admin ignores it (UIPI; the admin control
  // service isn't used here); a window always on top of it gets clicks aimed at the part it covers; the pointer really moves
  // on the sharing PC. Moves only while the window is in front (or a button is held), so hovering in the viewer doesn't
  // disturb other windows. Tagged like DeskGlide Link's own input, so Link's hooks let it through.
  static readonly HashSet<int> heldKeys = new(); static int heldButtons;
  internal static void Input(Ev e, IntPtr h) {
    Dpi();   // on the injecting thread (the session's reader): window bounds and SendInput both in physical pixels
    lock (heldKeys) {
      if (e.Kind == 'x') {
        foreach (int k in heldKeys.ToArray()) Key(k & 0xFF, (k >> 8) & 0xFF, 2 | (k >> 16));
        for (int b = 0; b < 5; b++) if ((heldButtons & (1 << b)) != 0) Mouse(0, 0, b, false, 0, 0, false);
        heldKeys.Clear(); heldButtons = 0; return;
      }
      if (!Control || h == IntPtr.Zero) return;
      if (e.Kind == 'k') {
        Front(h); bool up = (e.C & 2) != 0; int id = e.A | (e.B << 8) | ((e.C & 1) << 16);
        if (up) heldKeys.Remove(id); else heldKeys.Add(id);
        Key(e.A, e.B, e.C); return;
      }
      Bounds(h, out var r); ToScreen(e.X, e.Y, r, out int x, out int y);
      switch (e.Kind) {
        case 'm': if (heldButtons != 0 || GetForegroundWindow() == h) Mouse(x, y, -1, false, 0, 0, true); break;
        case 'b':
          if (e.A < 0 || e.A > 4) return;
          if (e.B == 1) { Front(h); heldButtons |= 1 << e.A; } else heldButtons &= ~(1 << e.A);
          Mouse(x, y, e.A, e.B == 1, 0, 0, true); break;
        case 'w': case 'W': if (GetForegroundWindow() != h) Front(h); Mouse(x, y, -1, false, e.A, e.Kind == 'W' ? 0x1000u : 0x800u, true); break;
      }
    }
  }
  static void Front(IntPtr h) {
    if (Link.NoInject || GetForegroundWindow() == h) return;
    if (IsIconic(h)) ShowWindow(h, 9);   // SW_RESTORE
    if (SetForegroundWindow(h) && GetForegroundWindow() == h) return;
    // Windows only lets the app the user last used change the foreground window: borrow its input queue for the call
    uint fg = GetWindowThreadProcessId(GetForegroundWindow(), out _), me = GetCurrentThreadId();
    bool att = fg != 0 && fg != me && AttachThreadInput(me, fg, true);
    BringWindowToTop(h); SetForegroundWindow(h);
    if (att) AttachThreadInput(me, fg, false);
  }
  const long OwnTag = 0x44474C4B;   // "DGLK", Link's dwExtraInfo
  static readonly uint[] BtnDown = { 2, 8, 0x20, 0x80, 0x80 }, BtnUp = { 4, 0x10, 0x40, 0x100, 0x100 };
  static void Mouse(int x, int y, int button, bool down, int wheel, uint wheelFlag, bool at) {
    uint fl = at ? 0x8000u | 0x4000u | 1u : 0u, data = 0;   // ABSOLUTE | VIRTUALDESK | MOVE
    if (button >= 0) { fl |= down ? BtnDown[button] : BtnUp[button]; data = button == 3 ? 1u : button == 4 ? 2u : 0u; }
    if (wheelFlag != 0) { fl |= wheelFlag; data = (uint)wheel; }
    if (Link.NoInject) { if (Injected.Count < 10000) Injected.Enqueue("mouse " + x + "," + y + " " + fl.ToString("X") + " " + (int)data); return; }
    var i = new INPUT { type = 0 };
    i.u.m.dx = at ? Geo.Norm(x, GetSystemMetrics(76), GetSystemMetrics(78)) : 0; i.u.m.dy = at ? Geo.Norm(y, GetSystemMetrics(77), GetSystemMetrics(79)) : 0;
    i.u.m.data = data; i.u.m.flags = fl; i.u.m.extra = (IntPtr)OwnTag;
    SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
  }
  static void Key(int vk, int sc, int flags) {
    if (Link.NoInject) { if (Injected.Count < 10000) Injected.Enqueue("key " + vk.ToString("X2") + " " + sc.ToString("X2") + " " + flags); return; }
    if (sc == 0) sc = (int)MapVirtualKey((uint)vk, 0);
    var i = new INPUT { type = 1 }; i.u.k.vk = (ushort)vk; i.u.k.sc = (ushort)sc; i.u.k.flags = (uint)(flags & 3); i.u.k.extra = (IntPtr)OwnTag;   // EXTENDEDKEY, KEYUP
    SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
  }

  // ---------- coordinates ----------
  // What the capture shows: the window's visible bounds (title bar and borders too, without the invisible resize margins of
  // Windows 10/11), in physical pixels. So the viewer can use the window's own title bar and buttons.
  public static bool Bounds(IntPtr h, out RC r) {
    if (DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf<RC>()) == 0) return true;   // DWMWA_EXTENDED_FRAME_BOUNDS
    return GetWindowRect(h, out r);
  }
  // The picture's place in a view of vw x vh: as large as fits, centered, bars on the sides or top and bottom (letterbox)
  public static void Fit(double vw, double vh, int iw, int ih, out double x, out double y, out double w, out double h) {
    double f = iw <= 0 || ih <= 0 ? 0 : Math.Min(vw / iw, vh / ih);
    w = iw * f; h = ih * f; x = (vw - w) / 2; y = (vh - h) / 2;
  }
  // A point in the view -> 0..65535 across the picture, clamped to its edge (a drag that leaves it); false if it was outside
  public static bool ToNorm(double px, double py, double vw, double vh, int iw, int ih, out int nx, out int ny) {
    Fit(vw, vh, iw, ih, out double x, out double y, out double w, out double h);
    double fx = w > 0 ? (px - x) / w : 0, fy = h > 0 ? (py - y) / h : 0;
    nx = (int)Math.Round(Math.Clamp(fx, 0, 1) * 65535); ny = (int)Math.Round(Math.Clamp(fy, 0, 1) * 65535);
    return fx >= 0 && fx <= 1 && fy >= 0 && fy <= 1;
  }
  // 0..65535 across the window -> the pixel on the sharing PC's screen (pixel centres, like Geo.Norm, so 0 and 65535 land inside)
  public static void ToScreen(int nx, int ny, RC r, out int x, out int y) {
    int w = Math.Max(1, r.R - r.L), h = Math.Max(1, r.B - r.T);
    x = r.L + (int)Math.Min(w - 1, (long)Math.Clamp(nx, 0, 65535) * w / 65536); y = r.T + (int)Math.Min(h - 1, (long)Math.Clamp(ny, 0, 65535) * h / 65536);
  }

  // ---------- windows to pick from ----------
  // The windows Alt+Tab would show: visible, titled, not cloaked (other virtual desktops, suspended Store apps), not tool
  // windows, not owned; DeskGlide's own left out (a viewer sharing itself would be a hall of mirrors).
  public static List<WinInfo> Windows() {
    var l = new List<WinInfo>(); int me = Environment.ProcessId;
    EnumWindows((h, p) => {
      if (!IsWindowVisible(h) || GetWindow(h, 4) != IntPtr.Zero) return true;   // GW_OWNER
      if ((GetWindowLongPtr(h, -20).ToInt64() & 0x80) != 0) return true;         // WS_EX_TOOLWINDOW
      if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;   // DWMWA_CLOAKED
      GetWindowThreadProcessId(h, out uint pid); if (pid == me) return true;
      string t = Title(h); if (t == "") return true;
      string proc = ""; try { using var pr = Process.GetProcessById((int)pid); proc = pr.ProcessName; } catch { }
      l.Add(new WinInfo { Hwnd = h, Title = t, Process = proc });
      return true;
    }, IntPtr.Zero);
    return l;
  }
  public static string Title(IntPtr h) { var b = new StringBuilder(256); GetWindowText(h, b, b.Capacity); return b.ToString().Trim(); }
  // The window's icon (small), or zero. SendMessageTimeout: a hung app mustn't hang the picker.
  public static IntPtr Icon(IntPtr h) {
    if (SendMessageTimeout(h, 0x7F, (IntPtr)2, IntPtr.Zero, 2, 100, out IntPtr ic) != IntPtr.Zero && ic != IntPtr.Zero) return ic;   // WM_GETICON, ICON_SMALL2
    if (SendMessageTimeout(h, 0x7F, (IntPtr)0, IntPtr.Zero, 2, 100, out ic) != IntPtr.Zero && ic != IntPtr.Zero) return ic;
    return GetClassLongPtr(h, -34);   // GCLP_HICONSM
  }
  public static void Size(IntPtr h, out int w, out int ht) { Bounds(h, out var r); w = r.R - r.L; ht = r.B - r.T; }

  static void Dpi() { try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { } }   // PER_MONITOR_AWARE_V2

  [StructLayout(LayoutKind.Sequential)] public struct RC { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] struct MOUSEIN { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct KEYIN { public ushort vk, sc; public uint flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEIN m; [FieldOffset(0)] public KEYIN k; }
  [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
  delegate bool EnumProc(IntPtr h, IntPtr p);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr p);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
  [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
  [DllImport("user32.dll")] static extern IntPtr GetClassLongPtr(IntPtr h, int i);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder b, int n);
  [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RC r, int size);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
  [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool attach);
  [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
  [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
  [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
  [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] i, int size);
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
}

public class WinInfo { public IntPtr Hwnd; public string Title, Process; }

// The share as announced in the state message ('sh')
public class ShareOffer {
  public string Id = "", T = ""; public int W, H; public bool C;
  public JsonObject Json() { return new JsonObject { ["id"] = Id, ["t"] = Share.Short(T, 100), ["w"] = W, ["h"] = H, ["c"] = C }; }
  public static ShareOffer From(JsonNode n) {
    if (!Ps.Bool(n) || n is not JsonObject o || Ps.Str(o["id"]) == "") return null;
    return new ShareOffer { Id = Ps.Str(o["id"]), T = Ps.Str(o["t"]), W = Ps.Int(o["w"]), H = Ps.Int(o["h"]), C = Ps.Bool(o["c"]) };
  }
}

// An event from the viewer (the wire format above). Kind 0 = not understood (ignored); 'x' = the session ended (never sent).
public struct Ev {
  public char Kind; public int A, B, C, X, Y;
  public override string ToString() {
    switch (Kind) {
      case 'm': return "m\t" + X + "\t" + Y;
      case 'b': return "b\t" + A + "\t" + B + "\t" + X + "\t" + Y;
      case 'w': case 'W': return Kind + "\t" + A + "\t" + X + "\t" + Y;
      case 'k': return "k\t" + A + "\t" + B + "\t" + C;
      case 'a': return "a\t" + A;
      default: return "p";
    }
  }
  public static Ev Parse(string s) {
    var a = (s ?? "").Split('\t'); var e = new Ev();
    if (a[0].Length != 1) return e;
    var n = new int[a.Length - 1];
    for (int i = 1; i < a.Length; i++) if (!int.TryParse(a[i], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out n[i - 1])) return e;
    bool xy(int i) { return n[i] >= 0 && n[i] <= 65535 && n[i + 1] >= 0 && n[i + 1] <= 65535; }
    switch (a[0][0]) {
      case 'm': if (n.Length == 2 && xy(0)) e = new Ev { Kind = 'm', X = n[0], Y = n[1] }; break;
      case 'b': if (n.Length == 4 && n[0] >= 0 && n[0] <= 4 && (n[1] == 0 || n[1] == 1) && xy(2)) e = new Ev { Kind = 'b', A = n[0], B = n[1], X = n[2], Y = n[3] }; break;
      case 'w': case 'W': if (n.Length == 3 && Math.Abs(n[0]) <= 12000 && xy(1)) e = new Ev { Kind = a[0][0], A = n[0], X = n[1], Y = n[2] }; break;
      case 'k': if (n.Length == 3 && n[0] > 0 && n[0] < 256 && n[1] >= 0 && n[1] < 256 && (n[2] & ~3) == 0) e = new Ev { Kind = 'k', A = n[0], B = n[1], C = n[2] }; break;
      case 'a': if (n.Length == 1 && n[0] >= 0) e = new Ev { Kind = 'a', A = n[0] }; break;
      case 'p': if (n.Length == 0) e = new Ev { Kind = 'p' }; break;
    }
    return e;
  }
}

// Pacing on the sharing PC: at most Fps pictures a second and MaxInFlight not yet acknowledged; the JPEG quality goes down
// quickly when a picture takes long to be acknowledged (slow network or viewer) and back up slowly when it's quick.
// ponytail: quality only; on a very slow link a smaller picture would help more (halve MaxSide when Q sits at QMin)
public sealed class Pace {
  public const double QMin = 0.6, QMax = 0.9;   // text must stay sharp: on a slow link the frame rate drops, not the quality below 0.6
  public int Fps = Share.Fps, MaxInFlight = 3; public double Q = 0.85;
  public int Pictures, Acks; public long Rtt = -1;
  readonly Dictionary<long, long> out_ = new(); long last = long.MinValue / 2;
  readonly Meter meter = new();
  public int InFlight { get { lock (out_) return out_.Count; } }
  public int Wait(long now) {   // ms until the next picture may go
    lock (out_) {
      foreach (var kv in out_.Where(kv => now - kv.Value > 5000).ToList()) out_.Remove(kv.Key);   // never acknowledged (lost): don't stall forever
      if (out_.Count >= MaxInFlight) return 5;
      long d = last + 1000 / Math.Max(1, Fps) - now; return d > 0 ? (int)d : 0;
    }
  }
  public void Sent(long seq, long at, int bytes) { lock (out_) { out_[seq] = at; last = at; Pictures++; meter.Add(at, bytes); } }
  public void Acked(long seq, long now) {
    lock (out_) {
      if (!out_.Remove(seq, out long at)) return;
      Acks++; Rtt = now - at;
      if (Rtt > 400) Q = Math.Max(QMin, Q - 0.05); else if (Rtt < 150) Q = Math.Min(QMax, Q + 0.02);
    }
  }
  public string Text(long now) { lock (out_) return meter.Text(now); }
}

// Pictures and bytes over the last 2 seconds, for "15 fps, 1800 kbit/s"
public sealed class Meter {
  readonly Queue<(long t, int n)> q = new();
  public void Add(long now, int bytes) { lock (q) { q.Enqueue((now, bytes)); Trim(now); } }
  void Trim(long now) { while (q.Count > 0 && now - q.Peek().t > 2000) q.Dequeue(); }
  public double Fps(long now) { lock (q) { Trim(now); return q.Count / 2.0; } }
  public double Kbps(long now) { lock (q) { Trim(now); return q.Sum(x => (long)x.n) * 8 / 2000.0; } }
  public string Text(long now) { return string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0} fps, {1:0} kbit/s", Fps(now), Kbps(now)); }
}

// The viewing PC's end of a share: connects (again, every 2 s, while the share lasts), shows each picture, acknowledges it,
// and sends the viewer's events. Events go through a queue to their own thread, so a stalled network never blocks the UI.
public sealed class ShareClient {
  public volatile string State = "Connecting...";
  public volatile bool Ended;                       // the share is over (stopped on the sharing PC, or its window closed)
  public Action<BitmapSource> Show;                 // a decoded, frozen picture (on the client's thread)
  public readonly Meter Meter = new();
  public int Shown;
  readonly BlockingCollection<string> outq = new(256);
  volatile bool stop; volatile TcpClient cur;

  public void Start(Func<TcpClient> open, Func<byte[]> key, string id) {
    var t = new Thread(() => {
      while (!stop && !Ended) {
        try { Run(open, key(), id); }
        catch (Exception e) { if (!stop) State = "Reconnecting... (" + e.Message + ")"; }
        for (int i = 0; i < 20 && !stop && !Ended; i++) Thread.Sleep(100);
      }
    });
    t.IsBackground = true; t.Start();
  }
  public void Send(Ev e) { if (!stop) outq.TryAdd(e.ToString()); }   // full (the network stalled): dropped
  public void Stop() { stop = true; try { cur?.Close(); } catch { } }

  void Run(Func<TcpClient> open, byte[] key, string id) {
    using var c = open(); cur = c; if (stop) return;
    c.ReceiveTimeout = 15000; c.SendTimeout = 10000; c.NoDelay = true; var s = c.GetStream();
    byte[] nr = Dg.Random(16); s.Write(nr, 0, 16); byte[] ns = Files.ReadN(s, 16);
    byte[] k = Dg.SessionKey(key, "files", Files.Cat(nr, ns)); long rx = 0;
    byte[] rq = Encoding.UTF8.GetBytes("share:" + id); Files.WriteFrame(s, k, 'R', 0, rq, 0, rq.Length);
    string h;
    try { h = Read(s, k, ref rx); } catch (IOException) { throw new IOException("the other PC refused: not paired with this one, or an older DeskGlide"); }
    if (h == "gone" || h.StartsWith("end")) { Ended = true; State = h == "gone" ? "The share is over." : "Stopped: " + h; return; }
    if (h != "ok") throw new IOException("unexpected answer");
    while (outq.TryTake(out _)) { }   // events from before a reconnect are stale
    State = "Waiting for the first picture...";
    var w = new Thread(() => {   // events out, and "p" when there's nothing to say for 3 s
      long tx = 1;
      try {
        while (!stop && c.Connected) {
          string m = outq.TryTake(out var x, 3000) ? x : "p";
          var b = Encoding.UTF8.GetBytes(m); Files.WriteFrame(s, k, 'R', tx++, b, 0, b.Length);
        }
      } catch { }   // the reader sees the connection end (or its timeout) and reconnects
    });
    w.IsBackground = true; w.Start();
    try {
      while (!stop) {
        string hd = Read(s, k, ref rx);
        if (hd == "p") continue;
        if (hd.StartsWith("end")) { Ended = true; State = "The share is over."; return; }
        var a = hd.Split('\t');
        if (a.Length != 5 || a[0] != "jpg" || !int.TryParse(a[1], out int seq) || !int.TryParse(a[2], out int n) || n <= 0 || n > 16 << 20) throw new IOException("bad picture");
        var jpg = new byte[n]; int got = 0;
        while (got < n) {
          byte[] b = Files.ReadFrame(s, k, 'S', rx++);
          if (b.Length == 0 || got + b.Length > n) throw new IOException("bad picture");
          Buffer.BlockCopy(b, 0, jpg, got, b.Length); got += b.Length;
        }
        var bmp = Decode(jpg);
        Meter.Add(Share.Ms, n); Shown++; State = "";
        Show?.Invoke(bmp);
        outq.TryAdd("a\t" + seq);   // after it was handed over: a viewer that can't keep up slows the sender down
      }
    } finally { try { c.Close(); } catch { } cur = null; }
  }
  string Read(Stream s, byte[] k, ref long rx) { return Encoding.UTF8.GetString(Files.ReadFrame(s, k, 'S', rx++)); }
  public static BitmapSource Decode(byte[] jpg) {
    var f = BitmapDecoder.Create(new MemoryStream(jpg), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
    f.Freeze(); return f;
  }
}
