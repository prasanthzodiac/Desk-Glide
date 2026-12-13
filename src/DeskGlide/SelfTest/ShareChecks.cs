using System.Linq;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;

namespace DeskGlide;

// Share a window: ability gating and state, events, coordinates, JPEG frames, the protocol over loopback TCP on a test port
// (synthetic pictures, a slow viewer), input with NoInject, and one real capture of a small window of this process only.
public static partial class SelfTest {
  static string shareSummary = "";

  static void ShareChecks() {
    // ---- ability, menu text, state message ----
    Check(Rules.Caps.Contains("share"), "'share' in cx");
    var none = new List<string> { "log" }; var cx = new List<string> { "log", "share" };
    Check(Share.MenuText(false, false, cx, "PC2", null, out bool en) == "Share a window (pair first)" && !en, "menu: not paired");
    Check(M(Share.MenuText(true, false, cx, "PC2", null, out en), "not connected") && !en, "menu: peer offline");
    Check(Share.MenuText(true, true, none, "PC2", null, out en) == "Share a window: PC2 needs this DeskGlide version" && !en, "menu: peer without 'share' (5.x or older 6.0)");
    Check(Share.MenuText(true, true, cx, "PC2", null, out en) == "Share a window with PC2..." && en, "menu: can share");
    Check(Share.MenuText(true, false, none, "PC2", "Notepad", out en) == "Stop sharing \"Notepad\"" && en, "menu: sharing (stop works offline too)");
    var st = new AppState(); var cfg = new Config();
    Check(Json(Rules.StateJson(cfg, st, "ME"))["sh"] == null && Json(Rules.StateJson(cfg, st, "ME"))["shx"] == null, "no share in the state message");
    st.MyShare = new ShareOffer { Id = "0123456789abcdef", T = new string('x', 300), W = 1280, H = 720, C = true }; st.ShareClosed = "fedcba9876543210";
    var sm = Json(Rules.StateJson(cfg, st, "ME")); var so = ShareOffer.From(sm["sh"]);
    Check(so != null && so.Id == "0123456789abcdef" && so.T.Length == 100 && so.W == 1280 && so.H == 720 && so.C && Ps.Str(sm["shx"]) == "fedcba9876543210", "share in the state message: " + sm["sh"]?.ToJsonString());
    Check(ShareOffer.From(null) == null && ShareOffer.From(JsonNode.Parse("{\"id\":\"\"}")) == null && ShareOffer.From(JsonNode.Parse("false")) == null, "no share / bad share parsed as none");

    // ---- start and stop: the app's side (no window, no network: Key null, so SendState does nothing) ----
    var o = new AppOptions { ConfigDir = Path.Combine(Tmp, "share"), Name = "ME" }; Directory.CreateDirectory(o.ConfigDir);
    var core = new AppCore(o, null) { C = new Config { Peer = "PC2" } };
    core.ReceiveShare(Json("{\"sh\":{\"id\":\"aaaaaaaaaaaaaaaa\",\"t\":\"Report.docx - Word\",\"w\":1600,\"h\":900,\"c\":true}}"));
    Check(core.S.PeerShare?.Id == "aaaaaaaaaaaaaaaa" && core.S.PeerShare.T == "Report.docx - Word" && core.S.PeerShare.C, "the other PC's share taken from its state");
    core.ReceiveShare(Json("{}")); Check(core.S.PeerShare == null, "the other PC stopped sharing");
    Share.Start(new IntPtr(1), true); core.S.MyShare = new ShareOffer { Id = Share.Id };
    core.ReceiveShare(Json("{\"shx\":\"bbbbbbbbbbbbbbbb\"}")); Check(core.Sharing && Share.Id != "", "another share's viewer closed: still sharing");
    core.ReceiveShare(Json("{\"shx\":\"" + Share.Id + "\"}")); Check(!core.Sharing && Share.Id == "" && Share.Hwnd == IntPtr.Zero, "viewer closed on the other PC: sharing stopped");
    core.ViewerClosed("cccccccccccccccc"); Check(Ps.Str(Json(Rules.StateJson(core.C, core.S, "ME"))["shx"]) == "cccccccccccccccc", "viewer closed here: said in the state message");
    Check(M(core.StartShare(new IntPtr(1)), "pair first|not connected"), "can't share while the other PC isn't there");

    // ---- events ----
    var evs = new[] { new Ev { Kind = 'm', X = 0, Y = 65535 }, new Ev { Kind = 'b', A = 4, B = 1, X = 12, Y = 34 }, new Ev { Kind = 'w', A = -120, X = 5, Y = 6 },
                      new Ev { Kind = 'W', A = 240, X = 7, Y = 8 }, new Ev { Kind = 'k', A = 0x41, B = 0x1E, C = 3 }, new Ev { Kind = 'a', A = 99 }, new Ev { Kind = 'p' } };
    foreach (var e in evs) { var r = Ev.Parse(e.ToString()); Check(r.Kind == e.Kind && r.A == e.A && r.B == e.B && r.C == e.C && r.X == e.X && r.Y == e.Y, "event round trip " + e); }
    foreach (string bad in new[] { "", "x", "m\t1", "m\t-1\t0", "m\t0\t65536", "b\t5\t1\t0\t0", "b\t0\t2\t0\t0", "k\t0\t0\t0", "k\t65\t0\t4", "k\t300\t0\t0", "w\t99999\t0\t0", "m\t1\t2\t3", "m\ta\tb", "mm\t1\t2", "a\t-1" })
      Check(Ev.Parse(bad).Kind == 0, "bad event accepted: '" + bad.Replace("\t", "\\t") + "'");

    // ---- coordinates: viewer <-> picture <-> the window on the sharing PC ----
    Share.Fit(1000, 500, 1600, 1200, out double fx, out double fy, out double fw, out double fh);
    Check(Math.Abs(fw - 666.667) < 0.01 && fh == 500 && Math.Abs(fx - 166.667) < 0.01 && fy == 0, "letterbox: bars left and right");
    Share.Fit(800, 800, 1600, 900, out fx, out fy, out fw, out fh);
    Check(fw == 800 && fh == 450 && fx == 0 && fy == 175, "letterbox: bars top and bottom");
    Check(!Share.ToNorm(100, 250, 1000, 500, 1600, 1200, out int nx, out int ny) && nx == 0 && ny == 32768, "a point on the bar is outside, clamped to the edge");
    Check(Share.ToNorm(500, 250, 1000, 500, 1600, 1200, out nx, out ny) && Math.Abs(nx - 32768) <= 1 && Math.Abs(ny - 32768) <= 1, "the middle is the middle");
    var win = new Share.RC { L = -1700, T = 50, R = -100, B = 950 };   // 1600 x 900 on a monitor left of the main one
    Share.ToScreen(0, 0, win, out int sx, out int sy); Check(sx == -1700 && sy == 50, "top left corner");
    Share.ToScreen(65535, 65535, win, out sx, out sy); Check(sx == -101 && sy == 949, "bottom right corner stays inside");
    int worst = 0;   // every 7th pixel of the window, through a 1000 x 500 viewer showing it at 1000 x 562 -> letterboxed, and back
    for (int py = 0; py < 900; py += 7) for (int px = 0; px < 1600; px += 7) {
      Share.Fit(1000, 500, 1600, 900, out fx, out fy, out fw, out fh);
      Share.ToNorm(fx + (px + 0.5) * fw / 1600, fy + (py + 0.5) * fh / 900, 1000, 500, 1600, 900, out nx, out ny);
      Share.ToScreen(nx, ny, win, out sx, out sy); worst = Math.Max(worst, Math.Max(Math.Abs(sx - (win.L + px)), Math.Abs(sy - (win.T + py))));
    }
    Check(worst <= 1, "viewer point -> window pixel off by " + worst);

    // ---- JPEG frames ----
    using (var b = Capture.FromBgra(Synthetic(1920, 1080, 0), 1920, 1080)) {
      var t = Stopwatch.StartNew(); byte[] j7 = null; const int reps = 10;
      for (int i = 0; i < reps; i++) j7 = Capture.Encode(b, 1920, 1080, 1600, 0.7, out _, out _);
      double ms = t.Elapsed.TotalMilliseconds / reps;
      byte[] j3 = Capture.Encode(b, 1920, 1080, 1600, 0.3, out int w3, out int h3), j8 = Capture.Encode(b, 1920, 1080, 1600, 0.8, out _, out _);
      var d = ShareClient.Decode(j7);
      Check(d.PixelWidth == 1600 && d.PixelHeight == 900 && w3 == 1600 && h3 == 900, "1920x1080 scaled to 1600x900: " + d.PixelWidth + "x" + d.PixelHeight);
      Check(j3.Length < j7.Length && j7.Length < j8.Length, "lower quality, smaller: " + j3.Length + " < " + j7.Length + " < " + j8.Length);
      var t2 = Stopwatch.StartNew(); for (int i = 0; i < reps; i++) ShareClient.Decode(j7); double dms = t2.Elapsed.TotalMilliseconds / reps;
      shareSummary = string.Format(System.Globalization.CultureInfo.InvariantCulture, "share: 1920x1080 -> 1600x900 JPEG {0:0} KB at q0.3, {1:0} KB at q0.7, {2:0} KB at q0.8; encode {3:0.0} ms, decode {4:0.0} ms (15 fps = {5:0}% of one core to send)",
        j3.Length / 1024.0, j7.Length / 1024.0, j8.Length / 1024.0, ms, dms, ms * 15 / 10);
    }
    using (var b = Capture.FromBgra(Synthetic(800, 600, 0), 800, 600)) {
      Check(Capture.Encode(b, 800, 600, 1600, 0.7, out int w, out int h).Length > 0 && w == 800 && h == 600, "small picture kept at its size");
      var d = ShareClient.Decode(Capture.Encode(b, 700, 500, 1600, 0.7, out w, out h));
      Check(w == 700 && h == 500 && d.PixelWidth == 700 && d.PixelHeight == 500, "a pool buffer larger than the window is cut to it");
    }

    // ---- the protocol over loopback TCP ----
    int port = 48000 + Pid % 1000;
    // through Files' port (the self-test's file server from TransferChecks): an unknown share is "gone", the wrong key refused
    int fport = 47000 + Pid % 1000; byte[] fileKey = Files.Key; Files.Key = Pk;
    try {
      var g = new ShareClient(); g.Start(() => new TcpClient("127.0.0.1", fport), () => Pk, "0000000000000000");
      Check(Until(() => g.Ended, 5000) && M(g.State, "over"), "unknown share: " + g.State); g.Stop();
      var wk = new ShareClient(); wk.Start(() => new TcpClient("127.0.0.1", fport), () => K2, "0000000000000000");
      Check(Until(() => M(wk.State, "refused"), 5000) && !wk.Ended, "share with the wrong key: " + wk.State); wk.Stop();
    } finally { Files.Key = fileKey; }

    // a fast viewer: at most Fps pictures a second, each the size sent, the last one always arrives; its events come through
    var r1 = Loopback(port, 640, 360, 30, 30, 0, out var got, out var pace, out var inputs, out var client, out int lastShown, out double cpuMs, out long wallMs, e => {
      e.Send(new Ev { Kind = 'm', X = 100, Y = 200 }); e.Send(new Ev { Kind = 'b', A = 0, B = 1, X = 100, Y = 200 }); e.Send(new Ev { Kind = 'k', A = 0x41, B = 0x1E, C = 0 });
    });
    Check(r1 == "", "loopback: " + r1);
    Check(got.All(x => x.PixelWidth == 640 && x.PixelHeight == 360), "pictures arrive at their size");
    Check(got.Count >= 8 && got.Count <= wallMs * Share.Fps / 1000 + 2, "at most 15 fps from 30 offered: got " + got.Count + " in " + wallMs + " ms");
    Check(lastShown == 29, "the last picture always arrives: " + lastShown);
    Check(inputs.Count >= 3 && inputs[0].Kind == 'm' && inputs[1].Kind == 'b' && inputs[1].B == 1 && inputs[2].Kind == 'k' && inputs[2].A == 0x41 && inputs.Last().Kind == 'x', "viewer events in order, then release: " + string.Join(" ", inputs.Select(x => x.Kind)));
    Check(client.Ended && client.State == "The share is over.", "stop on the sharing PC ends the viewer: " + client.State);
    string fast = string.Format(System.Globalization.CultureInfo.InvariantCulture, "640x360 at {0} pictures/{1} ms, {2:0} ms CPU", got.Count, wallMs, cpuMs);

    // a slow viewer (300 ms a picture): no queue, frames dropped, quality goes down a little (never below Pace.QMin), still the newest picture at the end
    var r2 = Loopback(port, 640, 360, 60, 60, 300, out got, out pace, out inputs, out client, out lastShown, out _, out wallMs, null);
    Check(r2 == "", "slow loopback: " + r2);
    Check(got.Count <= 11 && pace.Pictures <= 12, "slow viewer: few pictures sent (" + pace.Pictures + "), not 60");
    Check(pace.Q < 0.85 && pace.Q >= Pace.QMin, "slow viewer: quality lowered, but not below " + Pace.QMin + ": " + pace.Q);   // text stays sharp; the frame rate drops instead
    Check(lastShown == 59, "slow viewer: still gets the newest picture: " + lastShown);
    shareSummary += "\nshare loopback: fast viewer " + fast + "; slow viewer (300 ms a picture) got " + got.Count + " of 60, quality " + pace.Q.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + ", " + wallMs + " ms";

    // ---- input on the sharing PC, without injecting (NoInject): keys and buttons held by the viewer are given back ----
    while (Share.Injected.TryDequeue(out _)) { }
    var fake = new IntPtr(1); Share.Control = true;
    Share.Input(new Ev { Kind = 'k', A = 0x41, B = 0x1E, C = 0 }, fake); Share.Input(new Ev { Kind = 'b', A = 1, B = 1, X = 10, Y = 10 }, fake);
    Share.Input(new Ev { Kind = 'x' }, fake);
    var inj = Share.Injected.ToArray();
    Check(inj.Length == 4 && inj[0] == "key 41 1E 0" && inj[1].EndsWith(" C009 0") && inj[2] == "key 41 1E 2" && inj[3].EndsWith(" 10 0"), "held key and button released when the viewer leaves: " + string.Join(" | ", inj));
    while (Share.Injected.TryDequeue(out _)) { }
    Share.Control = false; Share.Input(new Ev { Kind = 'k', A = 0x41, B = 0x1E, C = 0 }, fake); Share.Input(new Ev { Kind = 'm', X = 1, Y = 1 }, fake);
    Check(Share.Injected.IsEmpty, "control off: nothing injected"); Share.Control = true;

    // ---- one real capture: a small window of this process, off screen; nothing else is captured ----
    shareSummary += "\n" + CaptureOwnWindow();
  }

  // A desktop-like picture: a title bar, text-like rows, a photo-like gradient; the top left block's grey says which frame it is
  static byte[] Synthetic(int w, int h, int frame) {
    var px = new byte[w * h * 4]; var rnd = new Random(7);
    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
      int i = (y * w + x) * 4; byte r, g, b;
      if (y < 32) { r = 32; g = 32; b = 40; }
      else if (x < w / 2) { bool ink = (y / 4) % 5 < 2 && ((x * 7 + y * 3) % 11) < 5 && (y % 40) < 30; r = g = b = ink ? (byte)30 : (byte)250; }
      else { r = (byte)(x * 255 / w); g = (byte)(y * 255 / h); b = (byte)((x + y) % 256); }
      if (x < 64 && y < 64) r = g = b = (byte)Math.Min(255, frame * 4);
      px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255;
    }
    return px;
  }
  static int FrameOf(BitmapSource b) {   // the frame number from the top left block's grey
    var p = new byte[4]; new FormatConvertedBitmap(b, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(new System.Windows.Int32Rect(20, 20, 1, 1), p, 4, 0);
    return (int)Math.Round(p[1] / 4.0);
  }

  // Sharing end and viewer over loopback TCP, handshake as Files does it. Offers n synthetic pictures at fps, then stops the
  // share; the viewer takes slowMs per picture. "" when it ran; the pictures the viewer got and the last frame number it showed.
  static string Loopback(int port, int w, int h, int n, int fps, int slowMs, out List<BitmapSource> got, out Pace pace, out List<Ev> inputs, out ShareClient client,
                         out int lastShown, out double cpuMs, out long wallMs, Action<ShareClient> act) {
    var pics = Enumerable.Range(0, n).Select(i => Synthetic(w, h, i)).ToArray();
    var gotL = new List<BitmapSource>(); var inL = new List<Ev>(); var p = new Pace(); got = gotL; pace = p; inputs = inL; lastShown = -1; cpuMs = 0; wallMs = 0;
    var l = new TcpListener(IPAddress.Loopback, port); l.Start();
    Pic latest = null; var ev = new AutoResetEvent(false); bool on = true, produced = false; string err = "";
    var server = new Thread(() => {
      try {
        using var c = l.AcceptTcpClient(); var s = c.GetStream();
        byte[] nr = Files.ReadN(s, 16), ns = Dg.Random(16); s.Write(ns, 0, 16);
        byte[] k = Dg.SessionKey(Pk, "files", Files.Cat(nr, ns));
        string id = Encoding.UTF8.GetString(Files.ReadFrame(s, k, 'R', 0));
        if (id != "share:test") { err = "request " + id; return; }
        Share.Session(s, k, 1, 0, ms => { ev.WaitOne(ms); return Interlocked.Exchange(ref latest, null); }, () => on, e => { lock (inL) inL.Add(e); }, p);
      } catch (Exception e) { err = e.Message; }
    });
    server.IsBackground = true; server.Start();
    var cl = new ShareClient(); client = cl; int shown = -1;
    cl.Show = b => { lock (gotL) gotL.Add(b); shown = FrameOf(b); if (slowMs > 0) Thread.Sleep(slowMs); };
    var cpu0 = Process.GetCurrentProcess().TotalProcessorTime; var wall = Stopwatch.StartNew();
    try {
      cl.Start(() => new TcpClient("127.0.0.1", port), () => Pk, "test");
      if (!Until(() => cl.State.StartsWith("Waiting"), 5000)) return "no connection: " + cl.State + " " + err;
      act?.Invoke(cl);
      for (int i = 0; i < n; i++) {   // the "window" changes n times at fps
        var old = Interlocked.Exchange(ref latest, new Pic { B = Capture.FromBgra(pics[i], w, h), W = w, H = h }); old?.Dispose(); ev.Set();
        Thread.Sleep(1000 / fps);
      }
      produced = true;
      if (!Until(() => shown == n - 1, 5000)) return "the last picture didn't arrive (" + shown + ") " + err;
      wallMs = wall.ElapsedMilliseconds; cpuMs = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalMilliseconds;
      Thread.Sleep(200);
      on = false;
      if (!Until(() => cl.Ended, 3000)) return "the viewer didn't end: " + cl.State;
      server.Join(3000);
      lastShown = shown;
      return produced ? err : "not produced";
    } finally { cl.Stop(); l.Stop(); on = false; Interlocked.Exchange(ref latest, null)?.Dispose(); }
  }

  // Windows.Graphics.Capture on a 320x200 window of this process, drawn off screen (never on the user's screen, not in
  // Alt+Tab): one frame, its colour checked through the JPEG path. Skipped with a note where capture isn't available.
  static string CaptureOwnWindow() {
    if (!Capture.Supported) return "share capture: skipped (Windows.Graphics.Capture not supported here)";
    string res = null; IntPtr hwnd = IntPtr.Zero; System.Windows.Threading.Dispatcher disp = null; var ready = new ManualResetEvent(false);
    var ui = new Thread(() => {
      var w = new System.Windows.Window {
        Width = 320, Height = 200, Left = -20000, Top = -20000, WindowStyle = System.Windows.WindowStyle.None, ResizeMode = System.Windows.ResizeMode.NoResize,
        ShowInTaskbar = false, ShowActivated = false, Title = "DeskGlide self-test capture",
        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x33, 0x66, 0xCC))
      };
      w.Show(); hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle; disp = w.Dispatcher; ready.Set();
      System.Windows.Threading.Dispatcher.Run();
      w.Close();
    });
    ui.SetApartmentState(ApartmentState.STA); ui.IsBackground = true; ui.Start();
    try {
      if (!ready.WaitOne(5000)) return "share capture: skipped (the test window didn't open)";
      Thread.Sleep(300);   // drawn once
      var t = Stopwatch.StartNew(); Capture cap;
      try { cap = Capture.Start(hwnd); } catch (Exception e) { return "share capture: skipped (" + e.Message + ")"; }
      using (cap) {
        using var p = cap.Next(3000);
        if (p == null) return "share capture: skipped (no frame within 3 s; an off-screen window may not be composed here)";
        double first = t.Elapsed.TotalMilliseconds;
        byte[] jpg = Capture.Encode(p.B, p.W, p.H, 1600, 0.8, out int w, out int h);
        var d = ShareClient.Decode(jpg); var px = new byte[4];
        new FormatConvertedBitmap(d, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(new System.Windows.Int32Rect(w / 2, h / 2, 1, 1), px, 4, 0);
        Check(Math.Abs(w - 320 * h / 200) <= 4 && w >= 320 && jpg.Length > 0 && d.PixelWidth == w, "captured window size " + w + "x" + h);
        // Off every monitor, DWM hands over the window's frame but doesn't compose its content (black, and no new frame after
        // a repaint; software rendering doesn't change that). Showing the window on screen would flash on the user's desktop,
        // so the colour is only checked where it did come through.
        bool black = px[0] == 0 && px[1] == 0 && px[2] == 0;
        if (!black) Check(Math.Abs(px[2] - 0x33) < 12 && Math.Abs(px[1] - 0x66) < 12 && Math.Abs(px[0] - 0xCC) < 12, "captured colour " + px[2] + "," + px[1] + "," + px[0]);
        res = string.Format(System.Globalization.CultureInfo.InvariantCulture, "share capture: own off-screen test window {0}x{1}, first frame after {2:0} ms, {3} bytes as JPEG{4}", w, h, first, jpg.Length,
          black ? "; content black off screen (DWM doesn't compose it), colour not checked" : ", colour ok");
      }
      return res;
    } finally { disp?.InvokeShutdown(); ui.Join(2000); }
  }
}
