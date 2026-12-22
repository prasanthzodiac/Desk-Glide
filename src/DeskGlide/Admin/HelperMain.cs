namespace DeskGlide;

public static class HelperMain {
  static Stream outS; static readonly object outGate = new object();
  static bool noInject; static volatile int gen; static long errAt = -100000;
  static readonly BlockingCollection<KeyValuePair<byte, int[]>> q = new BlockingCollection<KeyValuePair<byte, int[]>>(4096);
  const long OwnTag = 0x44474C4B;   // "DGLK", as DeskGlide Link's own input

  public static int Main(string[] args) {
    noInject = Array.IndexOf(args, "-NoInject") >= 0;
    Stream inS = Console.OpenStandardInput(); outS = Console.OpenStandardOutput();
    var d = new Thread(Desktops); d.IsBackground = true; d.Start();
    Log("helper started" + (noInject ? ", no injection" : "") + " in session " + System.Diagnostics.Process.GetCurrentProcess().SessionId);
    try {
      byte t; byte[] p;
      while (HelperProto.Read(inS, out t, out p)) {
        if (HelperProto.Valid(t, p)) q.TryAdd(new KeyValuePair<byte, int[]>(t, HelperProto.ToInts(p)));
        else Log("ignored a bad frame from the service");
      }
    } catch (Exception e) { Log("helper: " + e.Message); }
    q.CompleteAdding(); inj?.Join(1500);   // the key releases sent last are injected too
    return 0;   // the service closed the pipe: it stopped, so the helper stops too
  }
  static void Send(byte[] f) { lock (outGate) { try { outS.Write(f, 0, f.Length); outS.Flush(); } catch { } } }
  static void Log(string s) { var b = Encoding.UTF8.GetBytes(s); if (b.Length > HelperProto.Max) Array.Resize(ref b, HelperProto.Max); Send(HelperProto.Frame((byte)'G', b)); }

  // Every 100 ms: which desktop has the input? A new one gets a fresh thread (SetThreadDesktop fails for a thread that has
  // used another desktop's windows), and the old thread ends.
  static volatile string cur; static volatile Thread inj;   // the thread injecting now
  static void Desktops() {
    while (true) {
      IntPtr h = OpenInputDesktop(0, false, 0x10000000);   // GENERIC_ALL
      if (h != IntPtr.Zero) {
        string name = DeskName(h);
        if (name != null && name != cur) {
          cur = name; int my = ++gen; IntPtr desk = h; string nm = name;
          var t = new Thread(() => Inject(desk, my, nm)); t.IsBackground = true; inj = t; t.Start();
        } else CloseDesktop(h);
      }
      Thread.Sleep(100);
    }
  }
  static void Inject(IntPtr desk, int my, string name) {
    try {
      if (!SetThreadDesktop(desk)) { Log("can't switch to the " + name + " desktop (error " + Marshal.GetLastWin32Error() + ")"); Thread.Sleep(1000); if (gen == my) cur = null; return; }   // tried again in a second
      try { SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }   // PerMonitorV2: physical pixels, as the other PC sends them
      Log("input desktop: " + name);
      string sent = null; int monAt = Environment.TickCount - 1000;
      while (gen == my) {
        if (Environment.TickCount - monAt >= 1000) { monAt = Environment.TickCount; string m = Report(sent); if (m != null) sent = m; }
        KeyValuePair<byte, int[]> c;
        if (!q.TryTake(out c, 50)) { if (q.IsCompleted) return; continue; }
        // ponytail: an event taken just as the desktop switches goes to the old one; one event at a UAC prompt or lock
        Do(c.Key, c.Value);
      }
    } finally { CloseDesktop(desk); }
  }
  static string Report(string last) {   // this desktop's monitors to the service, when they change
    var v = new List<int>();
    MonEnum cb = (IntPtr h, IntPtr dc, ref RC r, IntPtr p) => { uint x, y; int dpi = 96; try { if (GetDpiForMonitor(h, 0, out x, out y) == 0) dpi = (int)x; } catch { } v.AddRange(new[] { r.l, r.t, r.r, r.b, dpi }); return v.Count < 80; };
    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
    string sig = string.Join(",", v); if (v.Count == 0 || sig == last) return null;
    Send(HelperProto.Ints((byte)'D', v.ToArray())); return sig;
  }
  static void Do(byte t, int[] v) {
    if (noInject) { Log("would inject " + (t == 'K' ? "key vk " + v[0].ToString("X2") + " sc " + v[1].ToString("X2") + " flags " + v[2] : t == 'M' ? "mouse " + v[0] + "," + v[1] + " data " + v[2] + " flags " + v[3].ToString("X") : "lock")); return; }
    if (t == 'L') { if (!LockWorkStation()) Fail(); return; }
    var i = new INPUT();
    if (t == 'K') { i.type = 1; i.u.k.vk = (ushort)v[0]; i.u.k.sc = (ushort)v[1]; i.u.k.flags = (uint)v[2]; i.u.k.extra = (IntPtr)OwnTag; }
    else {
      int x = v[0], y = v[1];
      if ((v[3] & 0x8000) != 0) { x = Norm(x, GetSystemMetrics(76), GetSystemMetrics(78)); y = Norm(y, GetSystemMetrics(77), GetSystemMetrics(79)); }   // this desktop's virtual screen
      i.type = 0; i.u.m.dx = x; i.u.m.dy = y; i.u.m.data = (uint)v[2]; i.u.m.flags = (uint)v[3]; i.u.m.extra = (IntPtr)OwnTag;
    }
    if (SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT))) != 1) Fail();
  }
  static void Fail() { if (Environment.TickCount64 - errAt > 5000) { errAt = Environment.TickCount64; Log("Windows refused the input (error " + Marshal.GetLastWin32Error() + ")"); } }
  public static int Norm(int v, int origin, int size) { return size <= 1 ? 0 : (int)Math.Min(65535, ((long)(v - origin) * 65536 + 32768) / size); }   // as Geo.Norm
  static string DeskName(IntPtr h) {
    var b = new byte[512]; int n; if (!GetUserObjectInformation(h, 2, b, b.Length, out n)) return null;   // UOI_NAME
    return Encoding.Unicode.GetString(b, 0, Math.Max(0, n - 2));
  }

  [StructLayout(LayoutKind.Sequential)] struct RC { public int l, t, r, b; }
  [StructLayout(LayoutKind.Sequential)] struct MOUSEIN { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct KEYIN { public ushort vk, sc; public uint flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEIN m; [FieldOffset(0)] public KEYIN k; }
  [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
  delegate bool MonEnum(IntPtr h, IntPtr dc, ref RC r, IntPtr p);
  [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] i, int size);
  [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
  [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr d);
  [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d);
  [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int index, byte[] info, int len, out int needed);
  [DllImport("user32.dll", SetLastError = true)] static extern bool LockWorkStation();
  [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonEnum f, IntPtr p);
  [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h, int type, out uint x, out uint y);
}
