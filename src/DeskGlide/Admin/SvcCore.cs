namespace DeskGlide;

// The service's work: DeskGlide Link (receiving), the control pipe, and the helper in the console session.
public class SvcCore {
  readonly SvcOptions o; volatile Link link; volatile byte[] key; Dictionary<string, string> cfg;
  volatile bool running, restart; Thread pipeT, superT; readonly ManualResetEvent stop = new ManualResetEvent(false); readonly AutoResetEvent nudge = new AutoResetEvent(false);
  volatile Mon[] mons = new Mon[0]; readonly object gate = new object(), helperGate = new object(), logGate = new object();
  IntPtr helperProc; uint helperSession = uint.MaxValue; Stream toHelper, fromHelper; int helperAt, quickExits; long linkTry = -100000, pipeErrAt = -100000;   // the last two: TickCount64 (TickCount turns negative after 25 days)
  public int Dropped, RefusedCmds;
  public SvcCore(SvcOptions opt) { o = opt; }

  public void Start() {
    string why = SvcStore.Prepare(o.Data, o.Service); if (why != null) throw new InvalidOperationException(why);
    running = true;
    Log("DeskGlide service starting" + (o.Service ? "" : " in console mode as " + Environment.UserName) + (o.NoInject ? ", no injection" : ""));
    if (o.SeedKey != null) SvcStore.SaveKey(o.Data, o.SeedKey);
    key = SvcStore.LoadKey(o.Data); cfg = SvcStore.LoadSettings(o.Data);
    Log(key == null ? "not paired: turn admin control on in DeskGlide" : "paired" + (Peer != null ? " with " + Peer : ""));
    pipeT = Run(PipeLoop); superT = Run(Supervise);
  }
  public void Stop() {
    running = false; stop.Set(); nudge.Set();
    if (superT != null) superT.Join(5000);
    StopLink("the service stopped");   // releases every key through the helper first
    if (pipeT != null) pipeT.Join(3000);
    KillHelper(); Log("stopped");
  }
  public void SessionChanged() { nudge.Set(); }
  bool Enabled { get { lock (gate) { string v; return !cfg.TryGetValue("enabled", out v) || v != "0"; } } }
  string Peer { get { lock (gate) { string v; return cfg.TryGetValue("peer", out v) ? v : null; } } }
  static Thread Run(ThreadStart f) { var t = new Thread(f); t.IsBackground = true; t.Start(); return t; }

  // ---------- DeskGlide Link ----------
  void StartLink() {
    var l = new Link { Name = Environment.MachineName, Sender = false, Key = key };
    l.Out = ToHelper; l.Sas = PressSas;
    IPAddress a; string p = Peer; if (p != null && IPAddress.TryParse(p, out a)) l.Peer = a;
    l.SetLocal(mons);
    l.Start(o.Port, o.PeerPort); link = l;
    l.SetLocal(mons);   // the helper's report may have come in between: it saw no link yet, and reports again only on a change
    Log("DeskGlide Link receiving on UDP port " + o.Port);
  }
  void StopLink(string why) {
    var l = link; link = null;
    if (l != null) { l.Stop(); Drain(l); Log("DeskGlide Link stopped: " + why); }
  }
  void Drain(Link l) { string m; while (l.Log.TryDequeue(out m)) Log("link: " + m); }
  void ToHelper(int kind, int a, int b, int c, int d) {
    byte[] f = kind == 1 ? HelperProto.Ints((byte)'K', a, b, c) : kind == 2 ? HelperProto.Ints((byte)'M', a, b, c, d) : HelperProto.Frame((byte)'L', new byte[0]);
    lock (helperGate) {
      if (toHelper == null) { Dropped++; return; }
      try { toHelper.Write(f, 0, f.Length); toHelper.Flush(); } catch { Dropped++; }
    }
  }
  void PressSas() {
    bool allowed = SasPolicy.Allowed(Registry.LocalMachine, SasPolicy.KeyPath);
    if (o.NoInject) { Log("would press Ctrl+Alt+Del (SendSAS); allowed by the Windows policy: " + (allowed ? "yes" : "no")); return; }
    if (!allowed) { Log("Ctrl+Alt+End from the other PC, but Ctrl+Alt+Del isn't allowed: turn admin control on again and allow it"); return; }
    try { SendSAS(false); Log("pressed Ctrl+Alt+Del"); } catch (Exception e) { Log("can't press Ctrl+Alt+Del: " + e.Message); }
  }

  // ---------- the supervisor: the helper, Link's log, restarts ----------
  void Supervise() {
    while (running) {
      nudge.WaitOne(250);
      if (!running) break;
      try {
        Helper();
        var l = link; if (l != null) Drain(l);
        if (restart) { restart = false; StopLink("new settings"); linkTry = -100000; }
        if (link == null && key != null && Enabled && Environment.TickCount64 - linkTry > 5000) {
          linkTry = Environment.TickCount64;
          try { StartLink(); } catch (Exception e) { Log("can't start DeskGlide Link: " + e.Message + " (trying again in 5 s; DeskGlide on this PC lets go of the port once it sees the service)"); }
        }
      } catch (Exception e) { Log("error: " + e.Message); }
    }
  }
  // Exactly one helper, in the session at the console; a new one when that session changes or it exits
  void Helper() {
    uint want = o.Service ? WTSGetActiveConsoleSessionId() : (uint)Process.GetCurrentProcess().SessionId;
    if (want == 0xFFFFFFFF) return;   // no session at the console this moment (switching users)
    bool alive = helperProc != IntPtr.Zero && WaitForSingleObject(helperProc, 0) != 0;
    if (alive && helperSession == want) return;
    if (helperProc != IntPtr.Zero) {
      if (!alive) { Log("the helper exited"); quickExits = Environment.TickCount - helperAt < 3000 ? quickExits + 1 : 0; }
      else Log("console session " + helperSession + " -> " + want + ": moving the helper");
      KillHelper();
    }
    if (quickExits >= 5 && Environment.TickCount - helperAt < 30000) return;   // it keeps exiting: try every 30 s
    helperAt = Environment.TickCount;
    if (o.Service) { string why = SvcPaths.Writable(o.Helper, 2); if (why != null) { Log("not starting the helper: " + why); return; } }
    var toH = AnonymousPipeServerStreamAcl.Create(PipeDirection.Out, HandleInheritability.Inheritable, 0, SvcAcl.Anon(o.Service));
    var fromH = AnonymousPipeServerStreamAcl.Create(PipeDirection.In, HandleInheritability.Inheritable, 0, SvcAcl.Anon(o.Service));
    string err;
    IntPtr proc = SvcLaunch.Start(o.Helper, o.NoInject ? "--helper -NoInject" : "--helper", o.Service ? want : uint.MaxValue,
                                  toH.ClientSafePipeHandle.DangerousGetHandle(), fromH.ClientSafePipeHandle.DangerousGetHandle(), out err);
    toH.DisposeLocalCopyOfClientHandle(); fromH.DisposeLocalCopyOfClientHandle();
    if (proc == IntPtr.Zero) { Log("can't start the helper: " + err); toH.Dispose(); fromH.Dispose(); return; }
    lock (helperGate) toHelper = toH;
    fromHelper = fromH; helperProc = proc; helperSession = want;
    Run(() => ReadHelper(fromH));
  }
  void ReadHelper(Stream s) {
    try {
      byte t; byte[] p;
      while (HelperProto.Read(s, out t, out p)) {
        if (t == 'D') { var m = HelperProto.Monitors(p); if (m != null) { mons = Array.ConvertAll(m, x => new Mon(x.L, x.T, x.R, x.B, x.Dpi)); var l = link; if (l != null) l.SetLocal(mons); } }
        else if (t == 'G') Log("helper: " + Encoding.UTF8.GetString(p));
      }
    } catch (Exception e) { if (running) Log("helper pipe: " + e.Message); }
  }
  void KillHelper() {
    Stream s; lock (helperGate) { s = toHelper; toHelper = null; }
    if (s != null) try { s.Dispose(); } catch { }   // the end of its input: it injects what it has, then exits
    if (helperProc != IntPtr.Zero) {
      if (WaitForSingleObject(helperProc, 2000) != 0) TerminateProcess(helperProc, 1);
      CloseHandle(helperProc); helperProc = IntPtr.Zero; helperSession = uint.MaxValue;
    }
    if (fromHelper != null) { try { fromHelper.Dispose(); } catch { } fromHelper = null; }
  }

  // ---------- the control pipe ----------
  void PipeLoop() {
    NamedPipeServerStream next = null;
    while (running) {
      var s = next ?? NewPipe(true); next = null;
      if (s == null) { stop.WaitOne(1000); continue; }
      try {
        var ar = s.BeginWaitForConnection(null, null);
        if (WaitHandle.WaitAny(new[] { ar.AsyncWaitHandle, stop }) == 1) break;
        s.EndWaitForConnection(ar);
        next = NewPipe(false);   // the next instance first: the name is never free for another program between clients
        Serve(s);
      } catch (Exception e) { if (running) Log("control pipe: " + e.Message); }
      finally { s.Dispose(); }
    }
    if (next != null) next.Dispose();
  }
  // first: Windows refuses it when any program already has the name; joining that program's pipe would put it under that program's rules
  NamedPipeServerStream NewPipe(bool first) {
    try { return NamedPipeServerStreamAcl.Create(o.Pipe, PipeDirection.InOut, 2, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : 0), 1024, 1024, SvcAcl.Pipe(o.Service)); }
    catch (Exception e) {
      if (Environment.TickCount64 - pipeErrAt > 60000) { pipeErrAt = Environment.TickCount64; Log("can't open the control pipe (does another program hold its name?): " + e.Message); }
      return null;
    }
  }
  void Serve(NamedPipeServerStream s) {
    string line = ReadLine(s, 2000); if (line == null) return;
    string[] w = line.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
    string verb = w.Length > 0 ? w[0].ToLowerInvariant() : "";
    string who = "an unknown caller"; bool admin = false;
    try { s.RunAsClient(() => { using (var id = WindowsIdentity.GetCurrent(true)) { if (id != null) { who = id.Name; admin = SvcAuth.ElevatedAdmin(id); } } }); }
    catch (Exception e) { who += " (" + e.Message + ")"; }
    if (!SvcAuth.Allowed(verb, admin)) {
      RefusedCmds++; Log("refused '" + Clip(verb) + "' from " + who + (Array.IndexOf(SvcAuth.AdminVerbs, verb) >= 0 ? ": only an elevated administrator may do that" : ": unknown command"));
      Reply(s, "refused"); return;
    }
    string r = "ok";
    try {
      switch (verb) {
        case "status": r = Status(); break;
        case "panic": { var l = link; if (l != null) l.Panic(); Log("panic from " + who + ": control ends here, every key released"); break; }
        case "pair": r = Pair(w, who); break;
        case "unpair": SvcStore.DeleteKey(o.Data); key = null; restart = true; Log("unpaired by " + who); break;
        case "enable": case "disable": Set("enabled", verb == "enable" ? "1" : "0"); restart = true; Log(verb + "d by " + who); break;
        case "peer": { IPAddress a; if (w.Length != 2 || !IPAddress.TryParse(w[1], out a)) { r = "error: peer <IPv4 address>"; break; } Set("peer", a.ToString()); var l = link; if (l != null) l.Peer = a; Log("peer " + a + " set by " + who); break; }
      }
    } catch (Exception e) { r = "error: " + e.Message; Log(verb + " failed: " + e.Message); }
    nudge.Set(); Reply(s, r);
  }
  string Pair(string[] w, string who) {   // pair <base64 key> <peer address or -> <peer name or ->
    if (w.Length != 4) return "error: pair <key> <address> <name>";
    byte[] k; try { k = Convert.FromBase64String(w[1]); } catch { k = null; }
    if (k == null || k.Length != 32) return "error: the key must be 32 bytes";
    IPAddress a = null; if (w[2] != "-" && !IPAddress.TryParse(w[2], out a)) return "error: bad address";
    if (w[3] != "-" && !System.Text.RegularExpressions.Regex.IsMatch(w[3], "^[A-Za-z0-9._-]{1,63}$")) return "error: bad name";
    SvcStore.SaveKey(o.Data, k); key = k;
    lock (gate) { if (a != null) cfg["peer"] = a.ToString(); if (w[3] != "-") cfg["name"] = w[3]; cfg["enabled"] = "1"; SvcStore.SaveSettings(o.Data, cfg); }
    restart = true; Log("paired by " + who + (w[3] != "-" ? " with " + w[3] : ""));
    return "ok";
  }
  void Set(string k, string v) { lock (gate) { cfg[k] = v; SvcStore.SaveSettings(o.Data, cfg); } }
  string Status() {
    var l = link; string name; lock (gate) { if (!cfg.TryGetValue("name", out name)) name = "-"; }
    return "ok enabled=" + (Enabled ? 1 : 0) + " paired=" + (key != null ? 1 : 0) + " link=" + (l != null ? 1 : 0)
         + " up=" + (l != null && l.Up ? 1 : 0) + " controlled=" + (l != null && l.Controlled ? 1 : 0)
         + " helper=" + (helperProc != IntPtr.Zero ? 1 : 0) + " sas=" + (SasPolicy.Allowed(Registry.LocalMachine, SasPolicy.KeyPath) ? 1 : 0)
         + " peer=" + name + " refused=" + (RefusedCmds + (l != null ? l.Refused : 0)) + " dropped=" + Dropped;
  }
  static string ReadLine(Stream s, int ms) {   // one line of at most 1 KB, or null after ms
    var t = Task.Run(() => { var b = new List<byte>(); int c; while (b.Count < 1024 && (c = s.ReadByte()) >= 0 && c != '\n') b.Add((byte)c); return Encoding.UTF8.GetString(b.ToArray()); });
    try { return t.Wait(ms) ? t.Result : null; } catch { return null; }
  }
  static void Reply(Stream s, string r) { try { var b = Encoding.UTF8.GetBytes(r + "\n"); s.Write(b, 0, b.Length); s.Flush(); } catch { } }
  static string Clip(string s) { return s.Length > 40 ? s.Substring(0, 40) + "..." : s; }

  public void Log(string s) {
    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + s;
    lock (logGate) {
      if (!o.Service) Console.WriteLine(line);
      try {
        string p = Path.Combine(o.Data, "service.log");
        if (File.Exists(p) && new FileInfo(p).Length > (1 << 20)) { File.Delete(p + ".old"); File.Move(p, p + ".old"); }
        File.AppendAllText(p, line + Environment.NewLine);
      } catch { }
    }
  }
  [DllImport("kernel32.dll")] static extern uint WTSGetActiveConsoleSessionId();
  [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
  [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h, uint code);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("sas.dll")] static extern void SendSAS(bool asUser);
}
