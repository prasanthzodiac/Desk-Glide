namespace DeskGlide;

// The engine: one per PC, on its own threads. DeskGlide.ps1 sets the fields below and reads Up/Active/Controlled.
public class Link {
  // ---- set by DeskGlide.ps1 (or the self-test) ----
  public volatile byte[] Key;                 // the pairing key
  public volatile IPAddress Peer;             // from discovery; then wherever the other PC's authenticated packets come from
  public volatile bool Sender;                // the keyboard and mouse are plugged into this PC
  public volatile char Dir = 'r';             // the side of this PC where the other PC is
  public volatile int Speed = 100, Dead = 8;  // pointer speed on the other PC (percent); corner dead zone (pixels)
  public volatile bool Game, LockSync;
  public volatile int PanicMods = 3, PanicVk = 0x13;   // RegisterHotKey style; Ctrl+Alt+Pause
  public volatile int StayMods, StayVk;       // the key that turns Stay on and off while the keyboard is on the other PC (here Windows' hotkey does)
  public volatile bool Stay;                  // keyboard PC: the pointer stays on the PC it is on, no crossing either way; the panic key ends it
  public volatile bool Go;                    // keyboard PC: cross to the other PC now, without the edge (an alert was clicked); cleared here
  public string Name = "";
  public static volatile bool NoInject;       // -NoInject: no hooks, no Raw Input, no SendInput; what would be injected goes to Injected
  public volatile bool DualPath = true;       // send on a second adapter too when the other PC is reachable through two
  public volatile int DropPct, JitterMs;      // self-test: lose this share of sent packets; delay each by 0..JitterMs (in order)
  public volatile bool TestBlocked;           // self-test: "a game holds the pointer here"
  // DeskGlide's SYSTEM service (DeskGlideService.cs): input goes to its helper on the input desktop instead of SendInput here.
  // 1 key (vk, sc, flags), 2 mouse (x, y, data, flags; x and y in pixels when ABSOLUTE), 3 lock this PC
  public Action<int, int, int, int, int> Out;
  public Action Sas;                          // the service: Ctrl+Alt+End from the other PC presses Ctrl+Alt+Del here
  public int Refused;                         // hellos over the rate limit, dropped unchecked
  // ---- read by DeskGlide.ps1 ----
  public volatile bool Up, Active, Controlled, Uipi, Wireless;   // Active: this PC's keyboard and mouse drive the other PC; Controlled: the reverse
  public volatile string VersionMsg = "", InjectError = "";
  public volatile bool EdgeBump;              // the pointer pushed at the edge toward the other PC while it was away: the app wakes it, then clears this
  // Dragging files across the edge (App/Drag.cs). DragOut, set by the app on the keyboard PC: its edge catcher holds a file
  // drag, so once control is on the other PC the left button is let go here (on the catcher: nothing is dropped) and the other
  // PC carries on with its own drag (the other way, 'L' releasing the held button does the same). LeftUp, while controlled:
  // the left button was let go on the keyboard PC since control came here.
  public volatile bool DragOut, LeftUp;
  public bool LeftHeld { get { return phys[1]; } }      // keyboard PC: the left button is physically down
  public Mon[] Local { get { return local; } }          // this PC's monitors, physical pixels
  public double Loss;                         // percent
  public double Rtt { get { return est.Srtt; } }       // ms, smoothed; -1 = not measured yet
  public double Jitter { get { return est.Var; } }     // ms, the round trip's variation
  public int InjectFails, Stale, Jumps;       // Jumps: mouse positions lost that the history in the next packet couldn't fill
  public volatile int RawKb, RawMs, HookKb, HookMs;   // real (not injected) input seen by Raw Input and by the hooks
  public readonly ConcurrentQueue<string> Log = new ConcurrentQueue<string>(), Injected = new ConcurrentQueue<string>();
  public readonly ConcurrentQueue<long> Fed = new ConcurrentQueue<long>();
  public bool HasRemote { get { var r = remote; return r != null && r.Length > 0; } }
  public static long NowUs { get { return (long)(clock.Elapsed.TotalMilliseconds * 1000); } }
  public int Queued { get { return evq.Count; } }
  public IPAddress SecondPath { get { return Peer2; } }
  public string Pointer { get { return Geo.F(mx) + "," + Geo.F(my); } }   // self-test: where the sender has the pointer on the other PC

  internal const long OwnTag = 0x44474C4B;   // dwExtraInfo of DeskGlide's own input: "DGLK"
  const int Resume = 10000;         // a session dropped for less than this resumes as it was: same keys, same sequence numbers
  static readonly Stopwatch clock = Stopwatch.StartNew();
  static long Ms { get { return clock.ElapsedMilliseconds; } }
  static uint Us { get { return (uint)NowUs; } }
  readonly object gate = new object(), injGate = new object();
  struct Ev { public int Kind, A, B, C, D; }
  readonly ConcurrentQueue<Ev> evq = new ConcurrentQueue<Ev>();
  readonly AutoResetEvent wake = new AutoResetEvent(false);
  readonly ManualResetEvent winReady = new ManualResetEvent(false);
  readonly Random rnd = new Random();
  Socket sock; int peerPort; volatile bool running, kick, lockEvt, endPending, panic, peerEnded; Thread net, pump, msgs; Win win; IntPtr rawBuf;
  byte[] myNonce = Dg.Random(8), peerNonce, sessKey, helloKey, helloKeyFor; long lastHelloT; volatile string peerName = "the other PC";
  readonly HashSet<long> used = new HashSet<long>();   // the other PC's nonces already paired with myNonce: see Hello
  Conn conn = new Conn(); Reliable rel = new Reliable(); LossMeter loss = new LossMeter(); RttEst est = new RttEst();
  uint hbSeq, mSeq, rxMSeq, rxHb, peerT, peerTAt, flushedUs;
  volatile Mon[] local = new Mon[0], remote; bool fixedMons; long monsAt = -100000, uipiAt, deskAt, errAt = -100000, lockedAt = -100000;
  double mx, my, cx, cy; bool dirty, relMode, rawOn, timer1, dragUp; Coalescer co = new Coalescer(); int sumX, sumY, mods, localDpi = 96;   // sender
  readonly bool[] phys = new bool[256]; volatile bool remoteGame; volatile int remoteX, remoteY;
  HookWatch hwKb, hwMs; long fwdAt, idleAt = -100000, hookNoteAt = -100000, hookFixAt = -100000; int hookFixes;
  readonly int[] hx = new int[Hist], hy = new int[Hist]; int hn, mTail; byte[] lastM; long lastMAt;   // the sender's last positions
  const int Hist = 8;   // positions per mouse packet: the newest and the 7 before it (1 ms pacing: covers 7 lost in a row)
  readonly Held held = new Held(); int lastX = int.MinValue, lastY, rxSumX, rxSumY; bool rxRel, rxFresh; uint exec; IPAddress ifFor;   // receiver
  volatile IPAddress Peer2; Socket sock2; volatile IPAddress[] peerAddrs; IPAddress[] myAddrs = new IPAddress[0]; int firstIf = -1; long addrsAt = -100000;
  IntPtr qos; long lastDue, outageUntil; Thread delayer;
  const int MaxHellos = 20; long helloWin; int hellos;   // hellos checked per second (normally at most a few)
  class Delayed { public long Due; public byte[] P; public Socket S; public IPEndPoint To; }
  readonly ConcurrentQueue<Delayed> delayq = new ConcurrentQueue<Delayed>();

  // ---------- start / stop ----------
  public void Start(int port, int peerPort) {
    this.peerPort = peerPort; running = true;
    sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    sock.ExclusiveAddressUse = true;   // no other program can bind this port on a more specific address and read the input
    sock.Bind(new IPEndPoint(IPAddress.Any, port));
    try { sock.IOControl(-1744830452, new byte[4], null); } catch {}   // SIO_UDP_CONNRESET off: ignore "port unreachable"
    sock.SendBufferSize = sock.ReceiveBufferSize = 1 << 20;   // a Wi-Fi stall doesn't overflow them
    try { var v = new QOS_VERSION { Major = 1 }; if (!QOSCreateHandle(ref v, out qos)) qos = IntPtr.Zero; } catch { qos = IntPtr.Zero; }
    NoTimerThrottling();
    msgs = Run(MsgLoop); winReady.WaitOne(3000);
    net = Run(NetLoop); pump = Run(PumpLoop);
    NetworkChange.NetworkAddressChanged += OnNetChange;
  }
  public void Stop() {   // gives control back and releases every key first
    NetworkChange.NetworkAddressChanged -= OnNetChange;
    running = false; wake.Set();
    if (pump != null) pump.Join(3000);
    try { sock.Close(); } catch {}
    try { if (sock2 != null) sock2.Close(); } catch {}
    if (net != null) net.Join(3000);
    if (msgs != null) msgs.Join(3000);
    if (qos != IntPtr.Zero) { QOSCloseHandle(qos); qos = IntPtr.Zero; }
  }
  public void Outage(int ms) { outageUntil = Ms + ms; }   // self-test: send nothing for this long
  public void Panic() { panic = true; wake.Set(); }   // the panic hotkey while this PC has control: release anything stuck
  public void FeedMouse(int dx, int dy, int buttons, int wheel) { Fed.Enqueue(NowUs); Enq(0, dx, dy, buttons, wheel); }   // self-test: Raw Input usButtonFlags / usButtonData
  public void FeedKey(int vk, int sc, int flags, int time) { Fed.Enqueue(NowUs); Enq(1, vk, sc, flags, time); }        // self-test: KBDLLHOOKSTRUCT fields
  public void SetLocal(Mon[] ms) { local = ms; fixedMons = true; }   // self-test: this PC's monitors
  public void SetCursor(int x, int y) { cx = x + 0.5; cy = y + 0.5; }   // self-test: this PC's pointer
  // The left button here, pressed for a drag from the other PC (App/Drag.cs): injected while controlled (released like any held
  // button); on the keyboard PC, after the pointer came back with the button still physically held (Windows here saw no press)
  public void Press(bool down) {
    if (Controlled) { InjButton(0, down, true); return; }
    if (NoInject) Would("button 0 " + (down ? "down" : "up")); else SendMouse(0, 0, 0, down ? BtnDown[0] : BtnUp[0]);
  }
  // Keyboard PC: the left button, held since before the crossing, pressed on the other PC too (its app has a file drag to start there)
  public void PressThere() { Enq(2, 0, 0, 0, 0); }
  void Enq(int kind, int a, int b, int c, int d) { evq.Enqueue(new Ev { Kind = kind, A = a, B = b, C = c, D = d }); wake.Set(); }
  static Thread Run(ThreadStart f) { var t = new Thread(f); t.IsBackground = true; t.Start(); return t; }
  void Note(string s) { if (Log.Count < 500) Log.Enqueue(s); }
  void Would(string s) { if (Injected.Count < 100000) Injected.Enqueue(NowUs + "|" + s); }
  void OnNetChange(object s, EventArgs e) { kick = true; wake.Set(); }
  // PerMonitorV2 on this thread: monitor rects, the cursor and SendInput all in physical pixels (each Link thread calls it first)
  void Dpi() {
    bool ok; try { ok = SetThreadDpiAwarenessContext(new IntPtr(-4)) != IntPtr.Zero; } catch { ok = false; }
    if (!ok && !NoInject) Note("can't switch to per-monitor DPI: positions may be off on a scaled screen");
  }

  // ---------- the pump: input events, mouse coalescing, heartbeats, resends, reconnects ----------
  void PumpLoop() {
    Dpi(); DateTime wall = DateTime.UtcNow;
    while (running) {
      wake.WaitOne(dirty || rel.Pending > 0 || (lastM != null && mTail < 2) ? 1 : 20);
      try {
        if ((DateTime.UtcNow - wall).TotalSeconds > 3) Kick("this PC woke up");   // the loop runs every 20 ms, so a gap means sleep
        wall = DateTime.UtcNow;
        if (kick) { kick = false; ifFor = null; addrsAt = -100000; Kick("the network changed"); }
        if (endPending) { endPending = false; EndControl(peerName + " started a new session"); }
        if (go()) { int x, y; Stay = false; Cursor(out x, out y); Enter(0.5, x, y); }
        if (panic) { panic = false; Stay = false; if (Active) Return(-1, true, "panic key"); else { if (Controlled) EndControl("panic key"); ReleaseLocal(); } }
        if (peerEnded) { peerEnded = false; Return(-1, true, peerName + " ended it"); }
        if (lockEvt) { lockEvt = false; if (Active) Return(-1, true, "this PC locked"); if (LockSync && Up && Ms - lockedAt > 3000) { Rel(new[] { (byte)'X' }); Note("this PC locked: locking " + peerName + " too"); } }
        Ev e; while (evq.TryDequeue(out e)) Process(e);
        if (dirty && Us - flushedUs >= 1000) Flush();   // at most one mouse packet per millisecond
        Periodic(Ms);
      } catch (Exception x) { Note("error: " + x.Message); }
    }
    try { if (Active) Return(-1, true, "DeskGlide stopped"); EndControl("DeskGlide stopped"); Exec(true); if (timer1) { timeEndPeriod(1); timer1 = false; } } catch {}
    if (win != null) PostMessage(win.Handle, 0x8003, IntPtr.Zero, IntPtr.Zero);
  }
  bool go() { if (!Go) return false; Go = false; return !Active && Sender && Up && HasRemote; }
  void Periodic(long now) {
    if (!fixedMons && now - monsAt >= (Controlled ? 250 : 2000)) { monsAt = now; local = ReadMons(); }   // fresh while injecting: a monitor coming back moves the desktop
    bool wantRaw = Sender && !NoInject;
    if (wantRaw != rawOn && win != null) { rawOn = wantRaw; PostMessage(win.Handle, 0x8002, (IntPtr)(wantRaw ? 1 : 0), IntPtr.Zero); }
    if (!Sender && Active) Return(-1, true, "this PC is no longer the keyboard PC");
    if (Controlled && !NoInject && Out == null && now - uipiAt >= 500) { uipiAt = now; Uipi = ElevatedFront(); }   // the service's helper runs as SYSTEM: no UIPI
    byte[] key = Key; IPAddress peer = Peer;
    if (key == null) return;
    // by content, not reference: PowerShell hands over a fresh copy of the same key on every poll
    if (!Same(key, helloKeyFor)) { lock (gate) { helloKey = Dg.SessionKey(key, "link hello", LinkProto.Empty); helloKeyFor = key; } NewSession("a new pairing"); }
    if (peer != null && !peer.Equals(ifFor)) { ifFor = peer; SetIf(peer); }
    if (now - addrsAt >= 5000) { addrsAt = now; Paths(); }
    int f; lock (gate) { conn.Slack = est.Rto; conn.Fast = Active || Controlled; f = conn.Tick(now); Up = conn.Up; }
    if ((f & 4) != 0) { Note("lost " + peerName + ": nothing for 1.5 s"); EndControl("connection lost"); }
    if (!Up && peerNonce != null && now - conn.LastRx > Resume) NewSession("no answer for 10 s");   // too long to resume: a fresh session
    if ((f & 1) != 0) SendHello();
    if ((f & 2) != 0) SendBeat();
    lock (gate) foreach (var it in rel.Due(now, est.Rto)) SendRel(it);
    if (lastM != null && mTail < 2 && now - lastMAt >= (mTail == 0 ? 10 : 40)) { mTail++; SendSession(lastM); }   // the mouse stopped: its last packet once or twice more
    if (Active && DragOut && !dragUp) { dragUp = true; if (!NoInject && Down(1)) SendMouse(0, 0, 0, BtnUp[0]); }   // tagged: the hook lets it through
    if (Active) {
      bool wantRel = Game && remoteGame;
      if (wantRel != relMode) { Flush(); relMode = wantRel; co = new Coalescer(); hn = 0; if (!wantRel) { mx = remoteX + 0.5; my = remoteY + 0.5; } Note(wantRel ? "game mode: sending raw movement" : "game mode off"); }
      if (!NoInject && hwKb != null) {
        bool k = hwKb.Tick(RawKb, HookKb, now), m = hwMs.Tick(RawMs, HookMs, now);
        if (k || m) {   // reinstalled at once: a longer grace would send that much more typing to this PC instead of the other.
          // But a hook merely late under CPU load trips the watch once too, and logging each of those filled the log; so log
          // only when it went missing again within HookWatch.Repeat of the last reinstall: then something keeps removing it.
          Hooks(true); hookFixes++; bool again = now - hookFixAt < HookWatch.Repeat; hookFixAt = now;
          if (again && now - hookNoteAt >= 60000) { hookNoteAt = now; Note("the input hook stopped answering; installed it again" + (hookFixes > 1 ? " (" + hookFixes + " times so far)" : "")); }
        }
      }
      if (!NoInject && now - deskAt >= 250) {   // Ctrl+Alt+Del, UAC or the lock screen here: the hooks miss key-ups, so release everything
        deskAt = now; IntPtr d = OpenInputDesktop(0, false, 1);
        if (d == IntPtr.Zero) Return(-1, true, "this PC switched to its secure desktop"); else CloseDesktop(d);
      }
    }
    Exec(false);
    bool fine = Active || Controlled;   // both sides: the sender's 1 ms pacing, the receiver's acks and resends
    if (fine != timer1) { if (fine) timeBeginPeriod(1); else timeEndPeriod(1); timer1 = fine; }   // 1 ms waits only while in use
  }
  // Windows 11 ignores timeBeginPeriod for processes with no visible window (DeskGlide lives in the tray),
  // so every 1 ms wait became a 15.6 ms tick (loopback p99 15 ms). Opt out of that throttling, and of EcoQoS.
  [StructLayout(LayoutKind.Sequential)] struct POWER_THROTTLING { public uint Version, ControlMask, StateMask; }
  [DllImport("kernel32.dll")] static extern bool SetProcessInformation(IntPtr process, int infoClass, ref POWER_THROTTLING info, int size);
  [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
  static void NoTimerThrottling() {
    try {   // ProcessPowerThrottling = 4; EXECUTION_SPEED 0x1 | IGNORE_TIMER_RESOLUTION 0x4 controlled, state 0 = never throttle
      var s = new POWER_THROTTLING { Version = 1, ControlMask = 0x1 | 0x4, StateMask = 0 };
      SetProcessInformation(GetCurrentProcess(), 4, ref s, Marshal.SizeOf(typeof(POWER_THROTTLING)));
    } catch {}   // older Windows: nothing to opt out of
  }
  void Kick(string why) { bool down; lock (gate) { conn.Kick(Ms); down = !conn.Up; } if (down && Key != null) Note("reconnecting: " + why); }
  void NewSession(string why) {   // a fresh nonce makes both PCs start a new session: no stale keys survive
    bool was = Up; EndControl("connection lost: " + why);
    lock (gate) { myNonce = Dg.Random(8); used.Clear(); peerNonce = null; sessKey = null; rel = new Reliable(); conn = new Conn(); conn.Kick(Ms); Up = false; rxMSeq = 0; rxHb = 0; est = new RttEst(); loss = new LossMeter(); }
    if (was) Note("lost " + peerName + ": " + why);
  }
  void EndControl(string why) {   // leave or loss: control comes back here, everything held is released on this side
    if (Active) Return(-1, true, why);   // the 'L' waits in the stream if the link is down: a resumed session ends control there too
    if (Controlled) {
      Controlled = false; ReleaseAll(); Note(peerName + " no longer controls this PC (" + why + ")");   // first: a drag here sees control gone, not a drop
      Rel(new[] { (byte)'L' });   // tell the keyboard PC, or it goes on sending everything typed there to nobody
    }
  }
  // The sender stays awake while input goes to the other PC (Awake). GetLastInputInfo and the low-level hooks: not measured
  // here (that needs a swallowing hook on a live desktop); Synergy-style servers are known to fall asleep while their input is
  // swallowed, so the sender holds ES_SYSTEM_REQUIRED itself either way. The receiver holds nothing: its injected input resets
  // its idle timer, so its sleep and screen-off timers follow the use.
  void Exec(bool off) {
    uint want = !off && Awake.Want(Active, fwdAt, Ms) ? 1u : 0u;
    if (NoInject) return;
    if (want != 0 && fwdAt - idleAt >= 10000) { idleAt = fwdAt; SetThreadExecutionState(1); }   // and Windows' sleep timer counts from the last forwarded input
    if (want == exec) return; exec = want;
    SetThreadExecutionState(0x80000000u | want);   // ES_CONTINUOUS (| ES_SYSTEM_REQUIRED)
  }

  // ---------- sender: input events ----------
  static readonly int[] RawDown = { 1, 4, 0x10, 0x40, 0x100 }, RawUp = { 2, 8, 0x20, 0x80, 0x200 }, BtnVk = { 1, 2, 4, 5, 6 };   // L R M X1 X2
  void Process(Ev e) {
    if (e.Kind == 1) { if (Active) KeyOut(e.A, e.B, e.C); return; }
    if (e.Kind == 2) { if (Active && phys[1]) { Flush(); Button(0, true); } return; }   // let go meanwhile: nothing to press
    int dx = e.A, dy = e.B, bf = e.C;
    for (int b = 0; b < 5; b++) { if ((bf & RawDown[b]) != 0) phys[BtnVk[b]] = true; if ((bf & RawUp[b]) != 0) phys[BtnVk[b]] = false; }
    if (!Active) {
      if (NoInject) Geo.Move(local, ref cx, ref cy, dx, dy, '\0', 0);   // the self-test's pointer
      if ((dx != 0 || dy != 0) && Sender && Up && HasRemote && !Blocked()) {
        int x, y; Cursor(out x, out y); double f = Geo.Leave(local, x, y, dx, dy, Dir, Dead);
        if (!Recoil(f, x, y, dx, dy) && f >= 0 && !Stay) Enter(f, x, y);
      } else if ((dx != 0 || dy != 0) && Sender && !Up && !Stay) { int x, y; Cursor(out x, out y); if (Geo.Leave(local, x, y, dx, dy, Dir, Dead) >= 0) EdgeBump = true; }
      return;
    }
    fwdAt = Ms;
    if (dx != 0 || dy != 0) {
      double s = Geo.Scale(Speed, localDpi, Geo.DpiAt(remote, mx, my));
      if (relMode) co.Add(dx * s, dy * s);
      else { double f = Geo.Move(remote, ref mx, ref my, dx * s, dy * s, Geo.Opp(Dir), Dead); if (!Recoil(f, mx, my, dx * s, dy * s) && f >= 0 && !Stay) { dirty = true; Flush(); Return(f, true, "the pointer crossed the edge back"); return; } }
      dirty = true;
    }
    for (int b = 0; b < 5; b++) {
      if ((bf & (RawDown[b] | RawUp[b])) == 0) continue;
      Flush();   // the pointer gets there before the click
      Button(b, (bf & RawDown[b]) != 0);
    }
    if ((bf & 0x400) != 0) Wheel(false, e.D);   // raw deltas, small ones too (precision touchpads, free-spinning wheels)
    if ((bf & 0x800) != 0) Wheel(true, e.D);
  }
  void Button(int b, bool down) {
    var d = new byte[12]; d[0] = (byte)'B'; d[1] = (byte)b; d[2] = (byte)(down ? 1 : 0); d[3] = (byte)(relMode ? 1 : 0);
    Put(d, 4, (uint)Geo.F(mx)); Put(d, 8, (uint)Geo.F(my)); Rel(d);
  }
  void Wheel(bool h, int delta) { var d = new byte[4]; d[0] = (byte)'W'; d[1] = (byte)(h ? 1 : 0); BitConverter.GetBytes((short)delta).CopyTo(d, 2); Rel(d); }
  void KeyOut(int vk, int sc, int fl) {
    if (KeyMap.FakeCtrl(vk, sc)) return;
    bool up = (fl & 0x80) != 0, again = phys[vk & 0xFF]; int before = mods; fwdAt = Ms;
    mods = KeyMap.Apply(mods, vk, up); phys[vk & 0xFF] = !up;
    if (!up && PanicMods != 0 && (vk == PanicVk || (PanicVk == 0x13 && vk == 3)) && (KeyMap.HotMods(before) & PanicMods) == PanicMods) {   // Ctrl+Pause arrives as Break
      Stay = false; Return(-1, true, "panic key"); return;
    }
    if (!up && StayMods != 0 && vk == StayVk && (KeyMap.HotMods(before) & StayMods) == StayMods) { if (!again) Stay = !Stay; return; }   // held down, it repeats: once
    Rel(new[] { (byte)'K', (byte)sc, (byte)((up ? 1 : 0) | ((fl & 1) != 0 ? 2 : 0)), (byte)vk, (byte)before });
  }
  // Just across, the pointer is on the outermost pixels, where the hand's recoil would take it straight back. Until it has
  // been 24 pixels in, going back needs a push of 40: one flick is enough, a twitch isn't.
  bool fresh; double push; int ax, ay;
  void Arrive(int x, int y) { fresh = true; push = 0; ax = x; ay = y; }
  bool Recoil(double f, double x, double y, double dx, double dy) {   // f >= 0: it is pushing at the edge it came in by
    if (!fresh) return false;
    bool s = Dir == 'l' || Dir == 'r';
    if (Math.Abs(s ? x - ax : y - ay) > 24) { fresh = false; return false; }
    push = f >= 0 ? push + Math.Abs(s ? dx : dy) : 0;
    return f >= 0 && push < 40;
  }
  void Enter(double f, int x, int y) {
    int ex, ey; Geo.Entry(remote, Geo.Opp(Dir), f, out ex, out ey);
    Arrive(ex, ey); mx = ex + 0.5; my = ey + 0.5; localDpi = Geo.DpiAt(local, x, y); relMode = Game && remoteGame; co = new Coalescer(); dirty = false; hn = 0;
    for (int vk = 8; vk < 255; vk++) phys[vk] = Down(vk);
    mods = 0; for (int b = 0; b < 8; b++) { int vk = KeyMap.Vk[b]; phys[vk] = Down(vk); if (phys[vk]) mods |= 1 << b; }   // held while crossing: the first key carries them
    long now = Ms; dragUp = false; Active = true; fwdAt = now; hwKb = new HookWatch(RawKb, HookKb, now); hwMs = new HookWatch(RawMs, HookMs, now); Hooks(true);
    var d = new byte[9]; d[0] = (byte)'E'; Put(d, 1, (uint)ex); Put(d, 5, (uint)ey); Rel(d);
    Note("keyboard and mouse -> " + peerName);
  }
  void Return(double f, bool tell, string why) {   // f >= 0: the pointer came back across the edge there
    if (!Active) return;
    Active = false; dirty = false; Hooks(false);
    if (tell) Rel(new[] { (byte)'L' });
    if (f >= 0) { int x, y; Geo.Entry(local, Dir, f, out x, out y); Arrive(x, y); if (NoInject) SetCursor(x, y); else SetCursorPos(x, y); }
    ReleaseLocal();
    Note("keyboard and mouse back on this PC (" + why + ")");
  }
  void ReleaseLocal() {   // keys and buttons Windows here still thinks are down, though they were let go while the other PC had them
    if (NoInject) return;
    for (int b = 0; b < 8; b++) { int vk = KeyMap.Vk[b]; if (!phys[vk] && Down(vk)) SendKey(KeyMap.Sc[b], KeyMap.Ext[b], 0, true); }
    for (int vk = 8; vk < 255; vk++)   // the other keys (not Shift, Ctrl, Alt and Win again, under any of their names)
      if ((vk < 0x10 || vk > 0x12) && Array.IndexOf(KeyMap.Vk, vk) < 0 && !phys[vk] && Down(vk)) SendKey(0, false, vk, true);
    for (int b = 0; b < 5; b++) if (!phys[BtnVk[b]] && Down(BtnVk[b])) SendMouse(0, 0, b == 3 ? 1u : b == 4 ? 2u : 0u, BtnUp[b]);
  }
  bool Down(int vk) { return NoInject ? phys[vk] : (GetAsyncKeyState(vk) & 0x8000) != 0; }
  void Flush() {
    if (!dirty || !Active) { dirty = false; return; }
    dirty = false; flushedUs = Us;
    int px, py;
    if (relMode) { int dx, dy; if (!co.Take(out dx, out dy)) return; sumX += dx; sumY += dy; px = sumX; py = sumY; }   // running sums: one is enough
    else { px = Geo.F(mx); py = Geo.F(my); }
    Array.Copy(hx, 0, hx, 1, Hist - 1); Array.Copy(hy, 0, hy, 1, Hist - 1); hx[0] = px; hy[0] = py; hn = relMode ? 1 : Math.Min(Hist, hn + 1);
    var d = new byte[11 + 8 * hn]; d[0] = (byte)'M'; d[9] = (byte)(relMode ? 1 : 0); d[10] = (byte)hn;
    for (int i = 0; i < hn; i++) { Put(d, 11 + 8 * i, (uint)hx[i]); Put(d, 15 + 8 * i, (uint)hy[i]); }
    Put(d, 5, ++mSeq); SendSession(d); lastM = d; lastMAt = Ms; mTail = 0;
  }
  void Cursor(out int x, out int y) {
    if (NoInject || Out != null) { x = Sender ? Geo.F(cx) : lastX; y = Sender ? Geo.F(cy) : lastY; return; }   // the service sits in session 0: its last injected position
    PT p; GetCursorPos(out p); x = p.x; y = p.y;
  }
  bool Blocked() {   // a game holds the pointer here: ClipCursor, or a full-screen Direct3D app
    if (NoInject || Out != null) return TestBlocked;   // ponytail: the service can't see the user's games; game mode needs the user-mode receiver
    Mon[] ms = local; if (ms.Length == 0) return false;
    int vx, vy, vw, vh; Geo.Bounds(ms, out vx, out vy, out vw, out vh); RC c;
    if (GetClipCursor(out c) && (c.l > vx || c.t > vy || c.r < vx + vw || c.b < vy + vh)) return true;
    int q; return SHQueryUserNotificationState(out q) == 0 && q == 3;   // QUNS_RUNNING_D3D_FULL_SCREEN
  }

  // ---------- sending ----------
  void Rel(byte[] d) { lock (gate) { if (sessKey == null) return; SendRel(rel.Add(d, Ms)); } }   // also while down: a resumed session gets it
  void SendRel(Reliable.Item it) { var b = new byte[9 + it.Data.Length]; b[0] = (byte)'R'; Put(b, 5, it.Seq); it.Data.CopyTo(b, 9); SendSession(b); }
  void SendSession(byte[] b) {   // fills in the ack
    byte[] k, me; lock (gate) { k = sessKey; me = myNonce; Put(b, 1, rel.Ack); }
    if (k != null) Send(LinkProto.Seal(k, 1, me, b, b.Length, LinkProto.Version));
  }
  void SendHello() {
    byte[] hk, me, known; lock (gate) { hk = helloKey; me = myNonce; known = peerNonce; }
    if (hk == null) return;
    byte[] nm = Encoding.UTF8.GetBytes(Name ?? ""), b = new byte[16 + Math.Min(nm.Length, 64)];
    if (known != null) known.CopyTo(b, 0);
    BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).CopyTo(b, 8);
    Buffer.BlockCopy(nm, 0, b, 16, b.Length - 16);
    Send(LinkProto.Seal(hk, 0, me, b, b.Length, LinkProto.Version));
  }
  void SendBeat() {
    Mon[] ms = local; IPAddress[] me = myAddrs; int n = Math.Min(ms.Length, 16), k = Math.Min(me.Length, 8), o2 = 31 + 18 * n; var b = new byte[o2 + 1 + 4 * k];
    b[0] = (byte)'H'; Put(b, 5, ++hbSeq); uint now = Us | 1, pt = peerT; Put(b, 9, now); Put(b, 13, pt); Put(b, 17, pt == 0 ? 0 : now - peerTAt);
    b[21] = (byte)(Blocked() ? 1 : 0);
    int x, y; Cursor(out x, out y); Put(b, 22, (uint)x); Put(b, 26, (uint)y); b[30] = (byte)n;
    for (int i = 0; i < n; i++) { int o = 31 + 18 * i; Put(b, o, (uint)ms[i].L); Put(b, o + 4, (uint)ms[i].T); Put(b, o + 8, (uint)ms[i].R); Put(b, o + 12, (uint)ms[i].B); BitConverter.GetBytes((ushort)ms[i].Dpi).CopyTo(b, o + 16); }
    b[o2] = (byte)k; for (int i = 0; i < k; i++) me[i].GetAddressBytes().CopyTo(b, o2 + 1 + 4 * i);   // this PC's addresses, for a second path
    SendSession(b);
  }
  void Send(byte[] p) {
    IPAddress a = Peer, a2 = Peer2; Socket s2 = sock2; if (a == null) return;
    if (Ms < outageUntil) return;
    if (DropPct > 0) lock (rnd) if (rnd.Next(100) < DropPct) return;
    if (JitterMs > 0) { Delay(p, sock, a); if (a2 != null && s2 != null) Delay(p, s2, a2); return; }
    SendOn(sock, p, a);
    if (a2 != null && s2 != null) SendOn(s2, p, a2);   // the second path: the other PC drops what it already has, by sequence
  }
  string sendErr, sendErr2;   // the error on each path while sending fails there (null = it works)
  void SendOn(Socket s, byte[] p, IPAddress a) {
    string fail = null;
    try { s.SendTo(p, new IPEndPoint(a, peerPort)); } catch (Exception e) { fail = e.Message; }
    if (!running) return;
    string n = s == sock ? SendNote(ref sendErr, fail) : SendNote(ref sendErr2, fail);
    if (n != null) Note(n);
  }
  // What to log about one path: its first failure and the first send that works after it, not every few seconds while
  // the network isn't up yet after boot. fail: this send's error, null = it went out.
  internal static string SendNote(ref string err, string fail) {
    if ((err == null) == (fail == null)) return null;
    err = fail; return fail != null ? "can't send: " + fail : "sending works again";
  }
  void Delay(byte[] p, Socket s, IPAddress a) {   // self-test: a jittery network that keeps the order, like one Wi-Fi link
    lock (delayq) {
      lock (rnd) lastDue = Math.Max(lastDue, Ms + rnd.Next(JitterMs + 1));
      delayq.Enqueue(new Delayed { Due = lastDue, P = p, S = s, To = new IPEndPoint(a, peerPort) });
      if (delayer == null) delayer = Run(() => {
        while (running) { Delayed d; if (delayq.TryPeek(out d) && d.Due <= Ms && delayq.TryDequeue(out d)) SendOn(d.S, d.P, d.To.Address); else Thread.Sleep(1); }
      });
    }
  }
  void SetIf(IPAddress peer) {   // IP_UNICAST_IF: leave through the adapter whose subnet holds the other PC (not a VPN or Hyper-V one)
    int i = -1; try { i = Nic.ForPeer(peer); } catch {}
    try { sock.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31, IPAddress.HostToNetworkOrder(Math.Max(i, 0))); } catch {}
    firstIf = i; Qos(sock, peer);
    if (i >= 0) Note("reaching " + peer + " through network adapter " + i);
  }
  void Qos(Socket s, IPAddress a) {   // qWAVE, no admin: the input stream goes out as control traffic (high priority on Wi-Fi too); failure is fine
    if (qos == IntPtr.Zero || IPAddress.IsLoopback(a)) return;
    var sa = new byte[16]; sa[0] = 2; sa[2] = (byte)(peerPort >> 8); sa[3] = (byte)peerPort; a.GetAddressBytes().CopyTo(sa, 4);   // sockaddr_in
    uint id = 0; try { QOSAddSocketToFlow(qos, s.Handle, sa, 5, 2, ref id); } catch {}   // QOSTrafficTypeControl, QOS_NON_ADAPTIVE_FLOW
  }
  void Paths() {   // every 5 s: this PC's addresses (sent in heartbeats), Wi-Fi or not, and a second path to the other PC
    int[] idx; IPAddress[] ip, mask; bool[] virt, wifi;
    try { Nic.List(out idx, out ip, out mask, out virt, out wifi); } catch { return; }
    var me = new List<IPAddress>(); for (int i = 0; i < ip.Length; i++) if (!virt[i] && !IPAddress.IsLoopback(ip[i])) me.Add(ip[i]);
    myAddrs = me.ToArray();
    bool w = false; for (int i = 0; i < idx.Length; i++) if (idx[i] == firstIf && wifi[i]) w = true;
    Wireless = w;
    IPAddress[] theirs = peerAddrs; int via = -1;
    IPAddress second = DualPath && theirs != null && firstIf >= 0 ? Nic.Second(theirs, Peer, firstIf, idx, ip, mask, virt, out via) : null;
    if (second == null) { if (Peer2 != null) { Peer2 = null; Note("second path to " + peerName + " gone"); } return; }
    if (second.Equals(Peer2)) return;
    try {
      if (sock2 == null) { sock2 = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp); sock2.Bind(new IPEndPoint(IPAddress.Any, 0)); sock2.SendBufferSize = 1 << 20; }
      sock2.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31, IPAddress.HostToNetworkOrder(via));
      Qos(sock2, second); Peer2 = second; Note("second path to " + peerName + ": " + second + " through network adapter " + via);
    } catch (Exception e) { Note("no second path: " + e.Message); }
  }
  static void Put(byte[] b, int o, uint v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
  static uint U(byte[] b, int o) { return BitConverter.ToUInt32(b, o); }
  static int I(byte[] b, int o) { return BitConverter.ToInt32(b, o); }
  static bool Same(byte[] a, byte[] b) { if (a == null || b == null || a.Length != b.Length) return false; for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false; return true; }
  internal static byte[] Order(byte[] a, byte[] b) { for (int i = 0; i < 8; i++) if (a[i] != b[i]) return a[i] < b[i] ? Files.Cat(a, b) : Files.Cat(b, a); return Files.Cat(a, b); }

  // ---------- receiving ----------
  void NetLoop() {
    Dpi(); var buf = new byte[2048]; EndPoint from = new IPEndPoint(IPAddress.Any, 0);
    while (running) {
      try {
        if (!sock.Poll(100000, SelectMode.SelectRead)) continue;
        int n = sock.ReceiveFrom(buf, ref from);
        OnPacket(buf, n, ((IPEndPoint)from).Address);
      } catch (ObjectDisposedException) { return; }
      catch (Exception x) { if (running) { Note("network: " + x.Message); Thread.Sleep(200); } }
    }
  }
  void OnPacket(byte[] p, int n, IPAddress src) {
    byte[] hk = helloKey; int ver, kind; byte[] nonce;
    if (hk == null || n < 12 || p[0] != 'D' || p[1] != 'L') return;
    if (p[3] == 0) {
      long now = Ms; if (now - helloWin >= 1000) { helloWin = now; hellos = 0; }
      if (++hellos > MaxHellos) { Refused++; return; }   // connection attempts: a flood is dropped before any crypto
      byte[] h = LinkProto.Open(hk, p, n, out ver, out kind, out nonce);
      if (h == null || h.Length < 16) return;   // not paired with this PC
      if (ver != LinkProto.Version) { VersionMsg = LinkProto.VersionText(ver, Encoding.UTF8.GetString(h, 16, h.Length - 16)); return; }
      Hello(h, nonce, src); return;
    }
    byte[] sk = sessKey, pn = peerNonce; if (sk == null || pn == null) return;
    for (int i = 0; i < 8; i++) if (p[4 + i] != pn[i]) return;   // not this session's nonce: dropped before any crypto
    byte[] b = LinkProto.Open(sk, p, n, out ver, out kind, out nonce);
    if (b == null || ver != LinkProto.Version || kind != 1 || !Same(nonce, pn)) return;
    // it moved to another address: only a heartbeat newer than the last one says so, not a recorded packet sent again
    if (!src.Equals(Peer) && !src.Equals(Peer2) && b.Length >= 9 && b[0] == 'H' && (rxHb == 0 || (int)(U(b, 5) - rxHb) > 0)) { Note(peerName + " is now at " + src); Peer = src; }
    Session(b);
  }
  void Hello(byte[] h, byte[] nonce, IPAddress src) {
    var known = new byte[8]; Buffer.BlockCopy(h, 0, known, 0, 8);
    long t = BitConverter.ToInt64(h, 8); string name = Encoding.UTF8.GetString(h, 16, h.Length - 16);
    bool reply, came = false;
    lock (gate) {
      if (!Same(nonce, peerNonce)) {   // the other PC (re)started its session
        if (conn.Up && t <= lastHelloT) return;   // an old hello played back
        // a nonce from before with this same nonce of ours would bring that session's key back, and its recorded packets (keys
        // typed) with it. A real PC never goes back to one; a new nonce here (NewSession) starts the list again.
        if (Same(nonce, myNonce) || !used.Add(BitConverter.ToInt64(nonce, 0))) return;
        if (conn.Up || Active || Controlled) { endPending = true; wake.Set(); }
        peerNonce = nonce; lastHelloT = t; sessKey = Dg.SessionKey(Key, "link", Order(myNonce, nonce)); rel = new Reliable(); rxMSeq = 0; rxHb = 0;
        conn = new Conn(); conn.LastRx = Ms; Up = false; est = new RttEst(); loss = new LossMeter();
      } else if (t > lastHelloT) lastHelloT = t; else return;   // this session's own hello again: a second path's copy, or played back
      if (name != "") peerName = name;
      VersionMsg = "";
      reply = !Same(known, myNonce);
      if (!reply) { came = conn.Rx(Ms); Up = true; }   // it knows this PC: the session is up
    }
    if (!src.Equals(Peer) && !src.Equals(Peer2)) Peer = src;
    if (reply) SendHello();
    if (came) { Note("connected to " + peerName); wake.Set(); }
  }
  void Session(byte[] b) {
    if (b.Length < 5) return;
    // only a heartbeat newer than the last one shows the other PC is there (it sends 4 to 10 a second): a recorded packet sent again doesn't
    bool fresh = b[0] == 'H' && b.Length >= 31 && (rxHb == 0 || (int)(U(b, 5) - rxHb) > 0);
    bool came; lock (gate) { came = fresh && conn.Rx(Ms); if (fresh) Up = true; rel.Acked(U(b, 1)); }
    if (came) { Note("connected to " + peerName); wake.Set(); }
    switch ((char)b[0]) {
      case 'H': Beat(b); break;
      case 'M': if (b.Length >= 19 && b[10] >= 1 && b[10] <= Hist && b.Length >= 11 + 8 * b[10]) Mouse(U(b, 5), b[9], b); break;
      case 'R':
        if (b.Length < 10) break;
        var d = new byte[b.Length - 9]; Buffer.BlockCopy(b, 9, d, 0, d.Length);
        List<byte[]> got; lock (gate) got = rel.Got(U(b, 5), d);
        foreach (var g in got) Deliver(g);
        SendSession(new[] { (byte)'A', (byte)0, (byte)0, (byte)0, (byte)0 });
        break;
    }
  }
  void Beat(byte[] b) {
    if (b.Length < 31) return;
    uint seq = U(b, 5); if (rxHb != 0 && (int)(seq - rxHb) <= 0) return;   // a copy from the second path, or late
    rxHb = seq; loss.Got(seq); Loss = loss.Pct;
    uint now = Us, t = U(b, 9), echo = U(b, 13), hold = U(b, 17);
    if (echo != 0) { double r = (uint)(now - echo - hold) / 1000.0; if (r < 5000) lock (gate) est.Add(r); }
    peerT = t; peerTAt = now;
    remoteGame = (b[21] & 1) != 0; remoteX = I(b, 22); remoteY = I(b, 26);
    int n = b[30], o2 = 31 + 18 * n; if (n < 1 || n > 16 || b.Length < o2) return;
    var ms = new Mon[n];
    for (int i = 0; i < n; i++) { int o = 31 + 18 * i; ms[i] = new Mon(I(b, o), I(b, o + 4), I(b, o + 8), I(b, o + 12), BitConverter.ToUInt16(b, o + 16)); if (ms[i].R <= ms[i].L || ms[i].B <= ms[i].T) return; }
    remote = ms;
    if (b.Length > o2 && b.Length >= o2 + 1 + 4 * b[o2]) {   // its addresses
      var a = new IPAddress[b[o2]]; for (int i = 0; i < a.Length; i++) { var q = new byte[4]; Buffer.BlockCopy(b, o2 + 1 + 4 * i, q, 0, 4); a[i] = new IPAddress(q); }
      peerAddrs = a;
    }
  }
  // The newest position wins by sequence; up to seven lost packets are filled in from the history the next one carries
  void Mouse(uint seq, int mode, byte[] p) {
    if (!Controlled) return;
    if (rxMSeq != 0 && (int)(seq - rxMSeq) <= 0) { Stale++; return; }   // older than what is already here, or a copy
    int n = p[10], gap = rxMSeq == 0 || rxFresh ? 0 : (int)(seq - rxMSeq) - 1;
    rxMSeq = seq; rxFresh = false;
    int a = I(p, 11), b = I(p, 15);
    if (mode == 0) {
      rxRel = false; if (gap > n - 1) Jumps++;
      for (int i = Math.Min(gap, n - 1); i >= 1; i--) InjMove(I(p, 11 + 8 * i), I(p, 15 + 8 * i));
      InjMove(a, b); return;
    }
    if (!rxRel) { rxRel = true; rxSumX = a; rxSumY = b; return; }   // running sums: a lost packet's movement still arrives
    int dx = a - rxSumX, dy = b - rxSumY; rxSumX = a; rxSumY = b;
    if (dx != 0 || dy != 0) InjRel(dx, dy);
  }
  void Deliver(byte[] d) {
    switch ((char)d[0]) {
      case 'E': if (d.Length < 9) return; LeftUp = false; Controlled = true; rxRel = false; rxFresh = true; lastX = int.MinValue; InjMove(I(d, 1), I(d, 5)); Note(peerName + " controls this PC"); break;
      case 'L': if (Controlled) { Controlled = false; ReleaseAll(); Note(peerName + " no longer controls this PC"); } else if (Active) { peerEnded = true; wake.Set(); } break;
      case 'K': if (Controlled && d.Length >= 5) KeyIn(d[1], d[2], d[3], d[4]); break;
      case 'B': if (Controlled && d.Length >= 12) { if (d[1] == 0 && d[2] == 0) LeftUp = true; if (d[3] == 0) InjMove(I(d, 4), I(d, 8)); InjButton(d[1], d[2] != 0, d[3] == 0); } break;
      case 'W': if (Controlled && d.Length >= 4) InjWheel(d[1] != 0, BitConverter.ToInt16(d, 2)); break;
      case 'X': if (LockSync) { lockedAt = Ms; Note("locked together with " + peerName); if (NoInject) Would("lock"); else if (Out != null) Out(3, 0, 0, 0, 0); else LockWorkStation(); } break;
    }
  }

  // ---------- receiver: injection (never fatal: a refusal is counted and shown) ----------
  void KeyIn(int sc, int fl, int vk, int want) {
    // Ctrl+Alt+Del always stays on the PC it's pressed on, so Ctrl+Alt+End (as in Remote Desktop) means it here; only the service can press it
    if (Sas != null && sc == 0x4F && (fl & 2) != 0 && (want & 0x0C) != 0 && (want & 0x30) != 0) { if ((fl & 1) == 0) Sas(); return; }
    lock (injGate) {
      if (!Controlled) return;   // control ended (panic key) between Deliver and here: everything is released already
      foreach (int c in KeyMap.Reconcile(want, HaveMods())) { int b = c & 0xFF; SendKey(KeyMap.Sc[b], KeyMap.Ext[b], KeyMap.Vk[b], (c & 0x100) == 0); }
      SendKey(sc, (fl & 2) != 0, vk, (fl & 1) != 0);
    }
  }
  int HaveMods() {
    if (NoInject || Out != null) return held.Mods();   // ponytail: the service knows only what it injected, not keys held on this PC's own keyboard
    int m = 0; for (int b = 0; b < 8; b++) if ((GetAsyncKeyState(KeyMap.Vk[b]) & 0x8000) != 0) m |= 1 << b; return m;
  }
  void SendKey(int sc, bool ext, int vk, bool up) {
    bool byVk = sc == 0 || vk == 0x13 || vk == 3;   // ponytail: Pause/Break has no usable scan code; those go by virtual key
    if (!Active) held.Key(byVk ? 0x10000 | vk : sc | (ext ? 0x100 : 0), up);   // the sender's own releases aren't the receiver's
    if (NoInject) { Would("key " + (byVk ? "vk" + vk.ToString("X2") : sc.ToString("X2")) + (ext ? " ext" : "") + (up ? " up" : " down")); return; }
    int kf = (byVk ? 0 : 8) | (ext ? 1 : 0) | (up ? 2 : 0);   // KEYEVENTF_SCANCODE, EXTENDEDKEY, KEYUP
    if (Out != null) { Out(1, byVk ? vk : 0, byVk ? 0 : sc, kf, 0); return; }
    var i = new INPUT { type = 1 }; i.u.k.vk = (ushort)(byVk ? vk : 0); i.u.k.sc = (ushort)(byVk ? 0 : sc);
    i.u.k.flags = (uint)kf; i.u.k.extra = (IntPtr)OwnTag;
    Inject(i);
  }
  void InjMove(int x, int y) {
    Geo.Clamp(local, ref x, ref y);   // onto a real monitor: every edge row (the taskbar) is reachable, nothing lands between screens
    if (x == lastX && y == lastY) return;
    lastX = x; lastY = y;
    if (NoInject) { Would("move " + x + "," + y); return; }
    MouseAt(x, y, 0, 1);   // MOVE
  }
  // ABSOLUTE | VIRTUALDESK: no pointer acceleration. The service's helper normalizes on its own desktop; the service can't.
  void MouseAt(int x, int y, uint data, uint flags) {
    if (Out != null) Out(2, x, y, (int)data, (int)(flags | 0x8000 | 0x4000)); else SendMouse(NormX(x), NormY(y), data, flags | 0x8000 | 0x4000);
  }
  // Over the virtual desktop exactly as Windows normalizes it: read now, on this PerMonitorV2 thread (physical pixels)
  static int NormX(int x) { return Geo.Norm(x, GetSystemMetrics(76), GetSystemMetrics(78)); }   // SM_XVIRTUALSCREEN, SM_CXVIRTUALSCREEN
  static int NormY(int y) { return Geo.Norm(y, GetSystemMetrics(77), GetSystemMetrics(79)); }
  void InjRel(int dx, int dy) { if (NoInject) Would("rel " + dx + "," + dy); else SendMouse(dx, dy, 0, 1); }
  static readonly uint[] BtnDown = { 2, 8, 0x20, 0x80, 0x80 }, BtnUp = { 4, 0x10, 0x40, 0x100, 0x100 };
  void InjButton(int b, bool down, bool here) {   // here: at the pointer's last position, in the same input (the click lands where it is drawn)
    if (b > 4) return;
    lock (injGate) {
      if (down && !Controlled) return;   // as in KeyIn
      held.Button(b, down);
      if (NoInject) { Would("button " + b + (down ? " down" : " up")); return; }
      uint data = b == 3 ? 1u : b == 4 ? 2u : 0u, fl = down ? BtnDown[b] : BtnUp[b];   // X buttons: XBUTTON1 / XBUTTON2
      if (here && lastX != int.MinValue) MouseAt(lastX, lastY, data, fl | 1); else SendMouse(0, 0, data, fl);
    }
  }
  void InjWheel(bool h, int delta) { if (NoInject) Would((h ? "hwheel " : "wheel ") + delta); else SendMouse(0, 0, (uint)delta, h ? 0x1000u : 0x800u); }
  void ReleaseAll() {
    lock (injGate) {
      foreach (int k in held.TakeKeys()) { if ((k & 0x10000) != 0) SendKey(0, false, k & 0xFF, true); else SendKey(k & 0xFF, (k & 0x100) != 0, 0, true); }
      foreach (int b in held.TakeButtons()) InjButton(b, false, false);
    }
  }
  void SendMouse(int dx, int dy, uint data, uint flags) {
    if (Out != null) { Out(2, dx, dy, (int)data, (int)flags); return; }
    var i = new INPUT { type = 0 }; i.u.m.dx = dx; i.u.m.dy = dy; i.u.m.data = data; i.u.m.flags = flags; i.u.m.extra = (IntPtr)OwnTag; Inject(i);
  }
  void Inject(INPUT i) {
    if (SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT))) == 1) { if (InjectError != "" && Ms - errAt > 5000) InjectError = ""; return; }
    int e = Marshal.GetLastWin32Error(); InjectFails++;
    InjectError = e == 5 ? "Windows refused input from " + peerName + ": the lock screen or an admin prompt is in front on this PC."
                         : "Windows refused input from " + peerName + " (error " + e + ").";
    if (Ms - errAt > 5000) { errAt = Ms; Note(InjectError); }
  }
  static bool ElevatedFront() {   // UIPI: Windows silently drops input to an admin window, so look for one in front
    uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); if (pid == 0) return false;
    IntPtr p = OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return false;   // PROCESS_QUERY_LIMITED_INFORMATION
    try {
      IntPtr t; if (!OpenProcessToken(p, 8, out t)) return true;   // TOKEN_QUERY refused: it runs above this PC's user
      try { int elev, n; return GetTokenInformation(t, 20, out elev, 4, out n) && elev != 0; } finally { CloseHandle(t); }   // TokenElevation
    } finally { CloseHandle(p); }
  }

  // ---------- the message thread: Raw Input, the hooks, lock and session notifications ----------
  class Win : System.Windows.Forms.NativeWindow {
    public Link L;
    protected override void WndProc(ref System.Windows.Forms.Message m) { try { L.OnMsg(m.Msg, m.WParam, m.LParam); } catch {} base.WndProc(ref m); }
  }
  void MsgLoop() {
    Dpi();
    try {
      var cp = new System.Windows.Forms.CreateParams(); cp.Parent = new IntPtr(-3);   // HWND_MESSAGE
      win = new Win { L = this }; win.CreateHandle(cp); rawBuf = Marshal.AllocHGlobal(256);
      WTSRegisterSessionNotification(win.Handle, 0);
    } catch (Exception e) { Note("no message window: " + e.Message); win = null; }
    winReady.Set();
    if (win == null) return;
    System.Windows.Forms.Application.Run();
    SetHooks(false); if (rawOn) SetRaw(false); WTSUnRegisterSessionNotification(win.Handle); win.DestroyHandle(); Marshal.FreeHGlobal(rawBuf);
  }
  void OnMsg(int msg, IntPtr w, IntPtr l) {
    if (msg == 0xFF) {   // WM_INPUT
      uint size = 256; int dx, dy, bf, bd;
      if (GetRawInputData(l, 0x10000003, rawBuf, ref size, (uint)HdrSize) == uint.MaxValue) return;
      if (ParseRaw(rawBuf, out dx, out dy, out bf, out bd)) { if ((dx | dy | bf) != 0) RawMs++; Enq(0, dx, dy, bf, bd); }
      else if (Marshal.ReadInt32(rawBuf, 0) == 1 && Marshal.ReadIntPtr(rawBuf, 8) != IntPtr.Zero) RawKb++;   // a real keyboard (only counted: keys come from the hook)
    }
    else if (msg == 0x2B1) { if (w.ToInt32() == 7) lockEvt = true; else kick = true; wake.Set(); }   // WM_WTSSESSION_CHANGE: 7 = locked
    else if (msg == 0x8001) SetHooks(w != IntPtr.Zero);
    else if (msg == 0x8002) SetRaw(w != IntPtr.Zero);
    else if (msg == 0x8003) System.Windows.Forms.Application.ExitThread();
  }
  void Hooks(bool on) { if (win != null) PostMessage(win.Handle, 0x8001, (IntPtr)(on ? 1 : 0), IntPtr.Zero); }
  void SetRaw(bool on) {
    uint fl = on ? 0x100u : 1u; IntPtr h = on ? win.Handle : IntPtr.Zero;   // RIDEV_INPUTSINK / RIDEV_REMOVE; the keyboard only for the hook watch
    var r = new[] { new RID { page = 1, usage = 2, flags = fl, hwnd = h }, new RID { page = 1, usage = 6, flags = fl, hwnd = h } };
    if (!RegisterRawInputDevices(r, 2, Marshal.SizeOf(typeof(RID))) && on) Note("can't read the mouse (Raw Input error " + Marshal.GetLastWin32Error() + ")");
  }
  static readonly int HdrSize = IntPtr.Size == 8 ? 24 : 16;   // RAWINPUTHEADER
  public static int RawHeader { get { return HdrSize; } }
  // A RAWINPUT -> movement, usButtonFlags and usButtonData; false if it isn't from a real mouse (injected input has no device)
  public static bool ParseRaw(IntPtr p, out int dx, out int dy, out int buttons, out int data) {
    dx = dy = buttons = data = 0;
    if (Marshal.ReadInt32(p, 0) != 0 || Marshal.ReadIntPtr(p, 8) == IntPtr.Zero) return false;   // RIM_TYPEMOUSE, hDevice
    int o = HdrSize, flags = Marshal.ReadInt16(p, o) & 0xFFFF;
    buttons = Marshal.ReadInt16(p, o + 4) & 0xFFFF; data = Marshal.ReadInt16(p, o + 6);
    if ((flags & 1) == 0) { dx = Marshal.ReadInt32(p, o + 12); dy = Marshal.ReadInt32(p, o + 16); }   // ponytail: absolute devices (pens, remote desktop) only click
    return true;
  }
  // Low-level hooks: installed only while the other PC has control. The callbacks only enqueue and return.
  delegate IntPtr HookProc(int c, IntPtr w, IntPtr l);
  static readonly HookProc kbProc = KbProc, msProc = MsProc;
  static volatile Link hookFor; static IntPtr kbHook, msHook;
  void SetHooks(bool on) {
    if (kbHook != IntPtr.Zero) UnhookWindowsHookEx(kbHook);
    if (msHook != IntPtr.Zero) UnhookWindowsHookEx(msHook);
    kbHook = msHook = IntPtr.Zero;
    if (!on || NoInject || !Active) return;
    hookFor = this; IntPtr mod = GetModuleHandle(null);
    kbHook = SetWindowsHookEx(13, kbProc, mod, 0); msHook = SetWindowsHookEx(14, msProc, mod, 0);
    if (kbHook == IntPtr.Zero || msHook == IntPtr.Zero) Note("couldn't install the input hook (error " + Marshal.GetLastWin32Error() + ")");
  }
  static IntPtr KbProc(int c, IntPtr w, IntPtr l) {   // KBDLLHOOKSTRUCT: vk 0, scan 4, flags 8, time 12, extra 16
    Link o = hookFor;
    if (c >= 0 && o != null) {
      long x = Marshal.ReadIntPtr(l, 16).ToInt64();
      if ((Marshal.ReadInt32(l, 8) & 0x10) == 0) o.HookKb++;   // not LLKHF_INJECTED: what Raw Input saw too (the hook watch)
      if (x != OwnTag && o.Active) { o.Enq(1, Marshal.ReadInt32(l, 0), Marshal.ReadInt32(l, 4), Marshal.ReadInt32(l, 8), Marshal.ReadInt32(l, 12)); return (IntPtr)1; }
    }
    return CallNextHookEx(IntPtr.Zero, c, w, l);
  }
  static IntPtr MsProc(int c, IntPtr w, IntPtr l) {   // MSLLHOOKSTRUCT: extra at 24 (x64); the movement itself comes from Raw Input
    Link o = hookFor;
    if (c >= 0 && o != null) {
      long x = Marshal.ReadIntPtr(l, IntPtr.Size == 8 ? 24 : 20).ToInt64();
      if ((Marshal.ReadInt32(l, 12) & 1) == 0) o.HookMs++;   // not LLMHF_INJECTED
      if (x != OwnTag && o.Active) return (IntPtr)1;
    }
    return CallNextHookEx(IntPtr.Zero, c, w, l);
  }
  public static int HookTest(Link l, bool keyboard, IntPtr data) {   // self-test: one hook callback on a made-up struct; 1 = swallowed
    hookFor = l; try { return (keyboard ? KbProc(0, IntPtr.Zero, data) : MsProc(0, IntPtr.Zero, data)).ToInt32(); } finally { hookFor = null; }
  }
  delegate bool MonEnum(IntPtr h, IntPtr dc, ref RC r, IntPtr p);
  internal static Mon[] ReadMons() {   // physical pixels (this thread is PerMonitorV2) and each monitor's DPI
    var o = new List<Mon>();
    MonEnum cb = (IntPtr h, IntPtr dc, ref RC r, IntPtr p) => { uint x, y; int dpi = 96; try { if (GetDpiForMonitor(h, 0, out x, out y) == 0) dpi = (int)x; } catch {} o.Add(new Mon(r.l, r.t, r.r, r.b, dpi)); return true; };
    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
    return o.ToArray();
  }

  [StructLayout(LayoutKind.Sequential)] struct RC { public int l, t, r, b; }
  [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
  [StructLayout(LayoutKind.Sequential)] struct RID { public ushort page, usage; public uint flags; public IntPtr hwnd; }
  [StructLayout(LayoutKind.Sequential)] struct MOUSEIN { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct KEYIN { public ushort vk, sc; public uint flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEIN m; [FieldOffset(0)] public KEYIN k; }
  [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
  [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] i, int size);
  [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
  [DllImport("user32.dll")] static extern bool GetClipCursor(out RC r);
  [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc f, IntPtr mod, uint thread);
  [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int c, IntPtr w, IntPtr l);
  [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RID[] d, uint n, int size);
  [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, IntPtr data, ref uint size, uint header);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern bool LockWorkStation();
  [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonEnum f, IntPtr p);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
  [StructLayout(LayoutKind.Sequential)] struct QOS_VERSION { public ushort Major, Minor; }
  [DllImport("qwave.dll")] static extern bool QOSCreateHandle(ref QOS_VERSION v, out IntPtr h);
  [DllImport("qwave.dll")] static extern bool QOSCloseHandle(IntPtr h);
  [DllImport("qwave.dll")] static extern bool QOSAddSocketToFlow(IntPtr h, IntPtr s, byte[] dest, int type, uint flags, ref uint id);
  [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
  [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d);
  [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string n);
  [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr t);
  [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr t, int cls, out int info, int len, out int ret);
  [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h, int type, out uint x, out uint y);
  [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
  [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr h, int flags);
  [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr h);
  [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
  [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
}
