namespace DeskGlide;

public static class Dg {
  public static string Hex(byte[] b) { var s = new StringBuilder(); foreach (byte x in b) s.Append(x.ToString("x2")); return s.ToString(); }


  // ---------- app icon: a monitor whose left half is this PC and right half the other PC ----------
  // state: 0 = app icon (two-tone), 1 = this PC has the mouse, 2 = the other PC has it, 3 = grey (paused / not paired)
  public static Bitmap DrawIcon(int size, int state) {
    var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    float k = size / 16f;   // drawn on a 16-unit grid so 16 px stays crisp
    Color frame = state == 3 ? Color.FromArgb(110, 110, 110) : Color.FromArgb(38, 50, 66);
    Color on = Color.FromArgb(0, 120, 212), soft = Color.FromArgb(96, 180, 245), off = Color.FromArgb(150, 160, 172), grey = Color.FromArgb(185, 185, 185);
    Color left = state == 3 ? grey : state == 2 ? off : on;
    Color right = state == 3 ? grey : state == 1 ? off : state == 2 ? on : soft;
    using (var g = Graphics.FromImage(bmp)) {
      g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;
      using (var b = new SolidBrush(frame)) {
        g.FillPath(b, Round(1 * k, 2 * k, 14 * k, 10 * k, 1.5f * k));    // bezel
        g.FillRectangle(b, 7 * k, 12 * k, 2 * k, 1 * k);                  // neck
        g.FillPath(b, Round(4 * k, 13 * k, 8 * k, 2 * k, 0.8f * k));      // foot
      }
      float gap = size >= 32 ? 0.25f * k : 0;
      using (var b = new SolidBrush(left)) g.FillRectangle(b, 2 * k, 3 * k, 6 * k - gap, 8 * k);
      using (var b = new SolidBrush(right)) g.FillRectangle(b, 8 * k + gap, 3 * k, 6 * k - gap, 8 * k);
    }
    return bmp;
  }
  static GraphicsPath Round(float x, float y, float w, float h, float r) {
    var p = new GraphicsPath(); float d = r * 2;
    p.AddArc(x, y, d, d, 180, 90); p.AddArc(x + w - d, y, d, d, 270, 90);
    p.AddArc(x + w - d, y + h - d, d, d, 0, 90); p.AddArc(x, y + h - d, d, d, 90, 90);
    p.CloseFigure(); return p;
  }
  // DeskGlide's logo, 256 px (build/logo/deskglide.svg). DrawIcon above is the status icon: which PC is on the monitor.
  public static Stream Brand() { return typeof(Dg).Assembly.GetManifestResourceStream("logo.png"); }

  // ---------- window helpers ----------
  [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
  [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out RECT r, int n);
  [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
  [DllImport("shell32.dll", CharSet=CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);
  public static void DarkTitle(IntPtr h, bool dark, string color) {
    int v = dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref v, 4);   // DWMWA_USE_IMMERSIVE_DARK_MODE
    v = ColorTranslator.ToWin32(ColorTranslator.FromHtml(color)); DwmSetWindowAttribute(h, 35, ref v, 4);   // DWMWA_CAPTION_COLOR; Windows 10 ignores it
  }
  public static int[] FrameRect(IntPtr h) {   // the window's visible bounds in screen pixels (no invisible resize border)
    RECT r; DwmGetWindowAttribute(h, 9, out r, 16); return new[] { r.l, r.t, r.r - r.l, r.b - r.t };
  }
  public static void AppId(string id) { SetCurrentProcessExplicitAppUserModelID(id); }   // own taskbar button, not grouped with PowerShell

  // ---------- wake this PC's screen when the mouse arrives ----------
  [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int dx, int dy, uint d, IntPtr e);
  public static void WakeDisplay() {   // ES_DISPLAY_REQUIRED, then +1 px and -1 px (MOVE | MOVE_NOCOALESCE): Windows drops a zero-distance move
    SetThreadExecutionState(2); mouse_event(0x2001, 1, 0, 0, IntPtr.Zero); mouse_event(0x2001, -1, 0, 0, IntPtr.Zero);
  }

  // ---------- volume: the receiver scales the other PC's 16-bit samples, vol 0..1 ----------
  public static volatile float Volume = 1f;
  public static void Scale(byte[] b, int off, int len, float vol) {
    if (vol >= 1f) return;
    for (int i = off, end = off + len - 1; i < end; i += 2) {
      int s = (int)((short)(b[i] | b[i + 1] << 8) * vol);
      b[i] = (byte)s; b[i + 1] = (byte)(s >> 8);
    }
  }
  // ---------- monitor: DDC/CI VCP 0x60 (input select) via dxva2.dll ----------
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  public struct PM { public IntPtr h; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string d; }
  delegate bool MEP(IntPtr hm, IntPtr dc, IntPtr r, IntPtr p);
  [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MEP cb, IntPtr p);
  [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hm, out uint n);
  [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hm, uint n, [Out] PM[] a);
  [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitors(uint n, PM[] a);
  [DllImport("dxva2.dll")] static extern bool SetVCPFeature(IntPtr h, byte code, uint value);
  [DllImport("dxva2.dll")] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte code, IntPtr t, out uint cur, out uint max);

  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  struct MONITORINFOEX { public int cb; public RECT mon, work; public uint flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string dev; }
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  struct DISPLAY_DEVICE { public int cb; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string text;
    public uint state; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string key; }
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr hm, ref MONITORINFOEX mi);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool EnumDisplayDevices(string dev, uint i, ref DISPLAY_DEVICE dd, uint flags);

  // Every physical monitor with its id and device path (\\?\DISPLAY#MSI4CE8#...#{guid}).
  // ponytail: physical monitor i of a display output is matched to its i-th active monitor device; true for everything but clone setups
  static void Each(Action<PM, string, string> f) {
    var seen = new Dictionary<string, int>();
    EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (hm, dc, r, p) => {
      uint n; if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hm, out n) || n == 0) return true;
      var a = new PM[n]; if (!GetPhysicalMonitorsFromHMONITOR(hm, n, a)) return true;
      var paths = new List<string>(); var mi = new MONITORINFOEX(); mi.cb = Marshal.SizeOf(mi);
      if (GetMonitorInfo(hm, ref mi)) {
        var dd = new DISPLAY_DEVICE(); dd.cb = Marshal.SizeOf(dd);
        for (uint i = 0; EnumDisplayDevices(mi.dev, i, ref dd, 1); i++) { if ((dd.state & 1) != 0) paths.Add(dd.id); dd.cb = Marshal.SizeOf(dd); }   // 1 = active, EDD_GET_DEVICE_INTERFACE_NAME
      }
      for (int i = 0; i < a.Length; i++) {
        string path = i < paths.Count ? paths[i] : "", k = MonitorKey(path); int c; seen.TryGetValue(k, out c); seen[k] = ++c;
        f(a[i], c > 1 ? k + "-" + c : k, path);
      }
      DestroyPhysicalMonitors(n, a); return true;
    }, IntPtr.Zero);
  }
  // The monitor's EDID maker + product code ("MSI4CE8"): the same on both PCs, whichever input shows it.
  // ponytail: two identical monitors are told apart by order ("MSI4CE8-2"), which can differ between the PCs
  public static string MonitorKey(string path) { var p = (path ?? "").Split('#'); return p.Length > 2 && p[1] != "" ? p[1].ToUpperInvariant() : "MONITOR"; }
  // "id \t device path \t name" per monitor; no DDC traffic
  public static string[] ListMonitors() {
    var names = FriendlyNames(); var o = new List<string>();
    Each((m, id, path) => { string nm; if (!names.TryGetValue(path.ToLowerInvariant(), out nm) || nm == "") nm = m.d; o.Add(id + "\t" + path + "\t" + nm); });
    return o.ToArray();
  }
  public static bool SetInputOn(string id, uint v) { bool ok = false; Each((m, i, p) => { if (i == id) ok |= SetVCPFeature(m.h, 0x60, v); }); return ok; }
  public static int GetInputOf(string id) {   // -1 = no DDC/CI reply (or no such monitor)
    int v = -1;
    Each((m, i, p) => { uint cur, max; if (i == id && v < 0 && GetVCPFeatureAndVCPFeatureReply(m.h, 0x60, IntPtr.Zero, out cur, out max)) v = (int)(cur & 0xFF); });
    return v;
  }

  // Another of the monitor's settings (0x10 brightness, 0x62 speaker volume), in percent of its own range; -1 = it has none
  public static int GetVcp(string id, byte code) {
    int v = -1; Each((m, i, p) => { uint cur, max; if (i == id && v < 0 && GetVCPFeatureAndVCPFeatureReply(m.h, code, IntPtr.Zero, out cur, out max) && max > 0) v = (int)Math.Round(Math.Min(cur, max) * 100.0 / max); }); return v;
  }
  public static bool SetVcp(string id, byte code, int percent) {
    bool ok = false; Each((m, i, p) => { uint cur, max; if (i == id && GetVCPFeatureAndVCPFeatureReply(m.h, code, IntPtr.Zero, out cur, out max) && max > 0) { uint v = (uint)Math.Round(max * Math.Clamp(percent, 0, 100) / 100.0); ok |= v == cur || SetVCPFeature(m.h, code, v); } }); return ok;
  }
  // What the monitor says it can do ("(prot(monitor)...vcp(10 12 60(11 12 0F))...)"), or "". Takes a second or two
  [DllImport("dxva2.dll")] static extern bool GetCapabilitiesStringLength(IntPtr h, out uint n);
  [DllImport("dxva2.dll", CharSet=CharSet.Ansi)] static extern bool CapabilitiesRequestAndCapabilitiesReply(IntPtr h, StringBuilder s, uint n);
  public static string Caps(string id) {
    string o = ""; Each((m, i, p) => { uint n; if (i != id || o != "" || !GetCapabilitiesStringLength(m.h, out n) || n == 0 || n > 65536) return; var s = new StringBuilder((int)n); if (CapabilitiesRequestAndCapabilitiesReply(m.h, s, n)) o = s.ToString(); }); return o;
  }
  public static string GpuName() {   // the graphics card that drives the main screen: whether DDC/CI works can depend on it
    var dd = new DISPLAY_DEVICE(); dd.cb = Marshal.SizeOf(dd);
    for (uint i = 0; EnumDisplayDevices(null, i, ref dd, 0); i++) { if ((dd.state & 4) != 0) return dd.text; dd.cb = Marshal.SizeOf(dd); }
    return "unknown graphics";
  }

  // ---------- display configuration: take a switched-away monitor off this PC's desktop, and put it back ----------
  [StructLayout(LayoutKind.Sequential)] struct LUID { public uint lo; public int hi; }
  [StructLayout(LayoutKind.Sequential)] struct PathSource { public LUID adapter; public uint id, mode, status; }
  [StructLayout(LayoutKind.Sequential)] struct PathTarget { public LUID adapter; public uint id, mode, tech, rotation, scaling, rateN, rateD, scan; public int available; public uint status; }
  [StructLayout(LayoutKind.Sequential)] struct PathInfo { public PathSource src; public PathTarget tgt; public uint flags; }
  [StructLayout(LayoutKind.Sequential, Size=64)] struct ModeInfo { public uint type, id; public LUID adapter; }   // opaque: passed back unchanged
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  struct TargetName { public uint type, size; public LUID adapter; public uint id, flags, tech; public ushort maker, product; public uint conn;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string path; }
  [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint np, out uint nm);
  [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint np, [Out] PathInfo[] p, ref uint nm, [Out] ModeInfo[] m, IntPtr topo);
  [DllImport("user32.dll")] static extern int SetDisplayConfig(uint np, [In] PathInfo[] p, uint nm, [In] ModeInfo[] m, uint flags);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int DisplayConfigGetDeviceInfo(ref TargetName t);
  const uint SdcApply = 0x80, SdcValidate = 0x40, SdcSupplied = 0x20, SdcAllowChanges = 0x400, SdcExtend = 0x4;

  static bool Query(out PathInfo[] p, out ModeInfo[] m) {   // active paths only
    uint np, nm; p = null; m = null;
    if (GetDisplayConfigBufferSizes(2, out np, out nm) != 0) return false;
    p = new PathInfo[np]; m = new ModeInfo[nm];
    if (QueryDisplayConfig(2, ref np, p, ref nm, m, IntPtr.Zero) != 0) return false;
    Array.Resize(ref p, (int)np); Array.Resize(ref m, (int)nm); return true;
  }
  static TargetName TargetOf(PathInfo x) {
    var t = new TargetName(); t.type = 2; t.size = (uint)Marshal.SizeOf(t); t.adapter = x.tgt.adapter; t.id = x.tgt.id;   // 2 = GET_TARGET_NAME
    DisplayConfigGetDeviceInfo(ref t); return t;
  }
  static Dictionary<string, string> FriendlyNames() {   // device path -> "MAG 275QF X30"
    var o = new Dictionary<string, string>(); PathInfo[] p; ModeInfo[] m;
    if (Query(out p, out m)) foreach (var x in p) { var t = TargetOf(x); if (t.path != null) o[t.path.ToLowerInvariant()] = t.name ?? ""; }
    return o;
  }
  static PathInfo[] savedPaths; static ModeInfo[] savedModes;
  public static bool Detached { get { return savedPaths != null; } }
  // Takes the monitor with this device path off the desktop. validate: only ask Windows whether it would accept it.
  // Returns "" when done (or acceptable), else why not.
  public static string Detach(string devicePath, bool validate) {
    PathInfo[] p; ModeInfo[] m; if (!Query(out p, out m)) return "can't read the display setup";
    int hit = -1;
    for (int i = 0; i < p.Length; i++) if (string.Equals(TargetOf(p[i]).path, devicePath, StringComparison.OrdinalIgnoreCase)) hit = i;
    if (hit < 0) return "it isn't on this PC's desktop";
    if (p.Length < 2) return "it's this PC's only screen";
    var q = (PathInfo[])p.Clone();
    q[hit].flags &= ~1u; q[hit].src.mode = 0xFFFFFFFF; q[hit].tgt.mode = 0xFFFFFFFF;   // inactive, no modes
    int r = SetDisplayConfig((uint)q.Length, q, (uint)m.Length, m, SdcSupplied | SdcAllowChanges | (validate ? SdcValidate : SdcApply));
    if (r != 0) return "Windows refused (error " + r + ")";
    if (!validate && savedPaths == null) { savedPaths = p; savedModes = m; }   // the setup before the first monitor was taken off
    return "";
  }
  public static string Reattach() {
    if (savedPaths == null) return "";
    int r = SetDisplayConfig((uint)savedPaths.Length, savedPaths, (uint)savedModes.Length, savedModes, SdcSupplied | SdcAllowChanges | SdcApply);
    if (r != 0) r = SetDisplayConfig(0, null, 0, null, SdcApply | SdcExtend);   // fall back to Windows' own extended layout
    savedPaths = null; savedModes = null;
    return r == 0 ? "" : "Windows refused (error " + r + ")";
  }

  // ---------- discovery: 255.255.255.255 leaves through one adapter only, so also send each subnet's broadcast ----------
  public static List<IPAddress> Broadcasts() {
    var o = new List<IPAddress> { IPAddress.Broadcast };
    foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()) {
      if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
      foreach (var u in ni.GetIPProperties().UnicastAddresses) {
        if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask == null || IPAddress.IsLoopback(u.Address)) continue;
        byte[] a = u.Address.GetAddressBytes(), m = u.IPv4Mask.GetAddressBytes();
        for (int i = 0; i < 4; i++) a[i] |= (byte)~m[i];
        o.Add(new IPAddress(a));
      }
    }
    return o;
  }

  // ---------- pairing and authentication ----------
  const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // 32 symbols, no I/O/0/1

  // 12 symbols = 60 bits, shown as ABCD-EFGH-JKLM: too many to try them all on a recorded message. DeskGlide up to 6.0's
  // first builds shows 8 (40 bits): still accepted when typed, and a pairing made with one keeps working.
  public static bool CodeOk(string code) { int n = NormCode(code).Length; return n == 12 || n == 8; }
  public static string NewCode() {
    var b = new byte[12]; using (var r = new RNGCryptoServiceProvider()) r.GetBytes(b);
    var s = new StringBuilder();
    for (int i = 0; i < 12; i++) { if (i == 4 || i == 8) s.Append('-'); s.Append(Alphabet[b[i] % 32]); }
    return s.ToString();
  }
  public static string NormCode(string code) {
    var s = new StringBuilder();
    foreach (char c in (code ?? "").ToUpperInvariant()) if (Alphabet.IndexOf(c) >= 0) s.Append(c);
    return s.ToString();
  }
  public static byte[] DeriveKey(string code) {
    using (var k = new Rfc2898DeriveBytes(NormCode(code), Encoding.UTF8.GetBytes("DeskGlide pairing v2"), 100000, HashAlgorithmName.SHA256))
      return k.GetBytes(32);
  }
  static byte[] Mac(byte[] key, byte[] data, int len) { using (var h = new HMACSHA256(key)) return h.ComputeHash(data, 0, len); }

  // ---------- encryption: AES-256-CBC, then HMAC-SHA256 over it (encrypt-then-MAC; .NET Framework has no AES-GCM) ----------
  static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();
  public static byte[] Random(int n) { var b = new byte[n]; lock (Rng) Rng.GetBytes(b); return b; }
  // A key for one session (a sound stream, a file transfer): the pairing key with a purpose and fresh random nonces
  public static byte[] SessionKey(byte[] pairKey, string purpose, byte[] nonce) {
    byte[] p = Encoding.UTF8.GetBytes("DeskGlide " + purpose + " "), b = new byte[p.Length + nonce.Length];
    p.CopyTo(b, 0); nonce.CopyTo(b, p.Length); return Mac(pairKey, b, b.Length);
  }
  public const int CryptoOverhead = 16 + 16 + 16;   // IV, up to one block of padding, tag
  static byte[] SubKey(byte[] key, string label) { var b = Encoding.ASCII.GetBytes(label); return Mac(key, b, b.Length); }
  // [IV:16][AES-CBC ciphertext][tag:16], tag = HMAC-SHA256(mac key, ad + IV + ciphertext) cut to 16 bytes. ad: authenticated, not sent.
  public static byte[] Encrypt(byte[] key, byte[] ad, byte[] data, int off, int len) {
    byte[] iv = Random(16), ct;
    using (var a = Aes.Create()) { a.Key = SubKey(key, "enc"); a.IV = iv; a.Mode = CipherMode.CBC; a.Padding = PaddingMode.PKCS7; using (var e = a.CreateEncryptor()) ct = e.TransformFinalBlock(data, off, len); }
    var o = new byte[16 + ct.Length + 16];
    iv.CopyTo(o, 0); ct.CopyTo(o, 16);
    Buffer.BlockCopy(Tag(key, ad, o, 16 + ct.Length), 0, o, 16 + ct.Length, 16);
    return o;
  }
  // The data, or null if the key is wrong or anything was changed (checked before decrypting).
  public static byte[] Decrypt(byte[] key, byte[] ad, byte[] p, int off, int len) {
    if (key == null || p == null || len < 48 || (len - 32) % 16 != 0 || off < 0 || off + len > p.Length) return null;
    var body = new byte[len]; Buffer.BlockCopy(p, off, body, 0, len);
    if (!Same(Tag(key, ad, body, len - 16), body, len - 16, 16)) return null;
    var iv = new byte[16]; Buffer.BlockCopy(body, 0, iv, 0, 16);
    using (var a = Aes.Create()) { a.Key = SubKey(key, "enc"); a.IV = iv; a.Mode = CipherMode.CBC; a.Padding = PaddingMode.PKCS7; using (var d = a.CreateDecryptor()) return d.TransformFinalBlock(body, 16, len - 32); }
  }
  static byte[] Tag(byte[] key, byte[] ad, byte[] b, int n) {
    using (var h = new HMACSHA256(SubKey(key, "mac"))) { if (ad != null && ad.Length > 0) h.TransformBlock(ad, 0, ad.Length, null, 0); h.TransformFinalBlock(b, 0, n); return h.Hash; }
  }
  static bool Same(byte[] a, byte[] b, int bOff, int n) { int d = 0; for (int i = 0; i < n; i++) d |= a[i] ^ b[bOff + i]; return d == 0; }

  // Control message: base64(HMAC-SHA256(json)) + "|" + json.
  public static string Seal(byte[] key, string json) {
    byte[] b = Encoding.UTF8.GetBytes(json);
    return Convert.ToBase64String(Mac(key, b, b.Length)) + "|" + json;
  }
  // Returns the json, or null if the tag is wrong (other key, tampered, garbage).
  public static string Open(byte[] key, string pkt) {
    if (key == null || pkt == null || pkt.IndexOf('|') != 44) return null;
    byte[] tag; try { tag = Convert.FromBase64String(pkt.Substring(0, 44)); } catch (FormatException) { return null; }
    string json = pkt.Substring(45); byte[] b = Encoding.UTF8.GetBytes(json);
    return tag.Length == 32 && Same(Mac(key, b, b.Length), tag, 0, 32) ? json : null;
  }

  // The same, encrypted ('enc' in cx: both PCs since DeskGlide 6.0): "DGE1" + Encrypt. The names of copied files and of the
  // PCs are in there. A PC that doesn't know it, and one not heard from yet, gets the signed form.
  static readonly byte[] EncMark = Encoding.ASCII.GetBytes("DGE1");
  static byte[] CtlKey(byte[] key) { return SessionKey(key, "control", Array.Empty<byte>()); }
  public static byte[] SealCtl(byte[] key, string json, bool enc) {
    if (!enc) return Encoding.UTF8.GetBytes(Seal(key, json));
    byte[] b = Encoding.UTF8.GetBytes(json); return Files.Cat(EncMark, Encrypt(CtlKey(key), EncMark, b, 0, b.Length));
  }
  public static string OpenCtl(byte[] key, byte[] p) {   // either form
    if (key == null || p.Length < 4 || !p.AsSpan(0, 4).SequenceEqual(EncMark)) return Open(key, Encoding.UTF8.GetString(p));
    byte[] b = Decrypt(CtlKey(key), EncMark, p, 4, p.Length - 4); return b == null ? null : Encoding.UTF8.GetString(b);
  }

  // Audio packet (sound and microphone): [session nonce:16][Encrypt(session key, nonce, [rate:4][channels:2][seq:2][16-bit PCM])].
  // The sender picks the nonce at random for each stream; the session key is the pairing key with that nonce. Each packet
  // also gets its own random IV (Encrypt). About 1.2 KB per 6 ms of 48 kHz stereo.
  // DeskGlide 6 ('opus' in cx): channels | Opus (0x100) means the rest is one Opus frame of 10 ms instead of PCM, about 220 bytes
  // per 10 ms of stereo. DeskGlide 5 never sets that byte and refuses it (channels must be 1 or 2), so it's sent only to a PC
  // whose cx names 'opus'; a DeskGlide 6 receiver plays both.
  public const int Opus = 0x100;
  static byte[] txNonce, txKey, txFor, rxNonce, rxKey, rxFor;
  public static void NewAudioSession() { txNonce = null; }
  public static byte[] MakePacket(byte[] key, int rate, int ch, ushort seq, byte[] pcm, int len) {
    if (txNonce == null || txFor != key) { txNonce = Random(16); txKey = SessionKey(key, "audio", txNonce); txFor = key; }
    var plain = new byte[8 + len];
    BitConverter.GetBytes(rate).CopyTo(plain, 0); BitConverter.GetBytes((ushort)ch).CopyTo(plain, 4); BitConverter.GetBytes(seq).CopyTo(plain, 6);
    Buffer.BlockCopy(pcm, 0, plain, 8, len);
    byte[] e = Encrypt(txKey, txNonce, plain, 0, plain.Length), p = new byte[16 + e.Length];
    txNonce.CopyTo(p, 0); e.CopyTo(p, 16); return p;
  }
  // The decrypted [rate][channels][seq][PCM], or null if it isn't from the paired PC, was changed, or makes no sense.
  public static byte[] OpenPacket(byte[] key, byte[] p, out int rate, out int ch) { return OpenPacket(key, p, out rate, out ch, out _); }
  public static byte[] OpenPacket(byte[] key, byte[] p, out int rate, out int ch, out bool opus) {
    rate = 0; ch = 0; opus = false;
    if (key == null || p == null || p.Length < 16 + CryptoOverhead || p.Length > 16 + 8192 + CryptoOverhead) return null;
    if (rxNonce == null || rxFor != key || !Same(rxNonce, p, 0, 16)) {   // a new stream: derive its key once
      var n = new byte[16]; Buffer.BlockCopy(p, 0, n, 0, 16); rxKey = SessionKey(key, "audio", n); rxNonce = n; rxFor = key;
    }
    byte[] d = Decrypt(rxKey, rxNonce, p, 16, p.Length - 16);
    if (d == null || d.Length < 9) return null;
    rate = BitConverter.ToInt32(d, 0); ch = BitConverter.ToUInt16(d, 4);
    if ((ch & ~0xFF) == Opus) { opus = true; ch &= 0xFF; return ch >= 1 && ch <= 2 && OpusRate(rate) ? d : null; }
    return rate >= 8000 && rate <= 192000 && ch >= 1 && ch <= 2 && (d.Length - 8) % (ch * 2) == 0 ? d : null;
  }

  // ---------- Opus (Concentus, pure managed): 10 ms frames, one per packet ----------
  // CELT only (restricted low delay): 2.5 ms of lookahead, and the lightest mode on the CPU. 64 kbit/s per channel.
  public const int OpusBitsPerCh = 64000, OpusComplexity = 5;
  public static bool OpusRate(int rate) { return rate == 48000 || rate == 24000 || rate == 16000 || rate == 12000 || rate == 8000; }
  public static bool UseOpus(bool peerOpus, int rate) { return peerOpus && OpusRate(rate); }   // else PCM, which DeskGlide 5 plays
#pragma warning disable CS0618   // the factory may pick a native libopus; DeskGlide wants the managed one everywhere
  public static Concentus.Structs.OpusEncoder NewOpusEncoder(int rate, int ch) {
    return new Concentus.Structs.OpusEncoder(rate, ch, Concentus.Enums.OpusApplication.OPUS_APPLICATION_RESTRICTED_LOWDELAY) { Bitrate = ch * OpusBitsPerCh, Complexity = OpusComplexity };
  }
  public static Concentus.Structs.OpusDecoder NewOpusDecoder(int rate, int ch) { return new Concentus.Structs.OpusDecoder(rate, ch); }
#pragma warning restore CS0618
  // One Opus frame of the 16-bit PCM in pcm[0..len) (exactly 10 ms), as a packet (MakePacket)
  public static byte[] MakeOpusPacket(byte[] key, Concentus.Structs.OpusEncoder enc, int rate, int ch, ushort seq, byte[] pcm, int len) {
    var o = new byte[1275];   // Opus's largest frame
    int n = enc.Encode(MemoryMarshal.Cast<byte, short>(pcm.AsSpan(0, len)), len / (ch * 2), o, o.Length);
    return MakePacket(key, rate, ch | Opus, seq, o, n);
  }
  // Opus receive side: decodes an opened packet (OpenPacket) into pcm, as 16-bit samples. Packets lost on the way (a gap in
  // seq of up to 5, 50 ms) are first filled in by Opus's concealment, so a lost packet is a smooth guess, not a click; a
  // late or repeated packet (seq just behind) is dropped: its time was already played or concealed. Returns bytes written.
  public class OpusIn {
    Concentus.Structs.OpusDecoder dec; int rate, ch, frame, last = -1;
    public int Concealed;
    public int Decode(byte[] d, int r, int c, byte[] pcm) {
      if (dec == null || r != rate || c != ch) { dec = NewOpusDecoder(r, c); rate = r; ch = c; last = -1; frame = r / 100; }
      int seq = BitConverter.ToUInt16(d, 6), gap = last < 0 ? 0 : (ushort)(seq - last - 1), w = 0;
      if (gap >= 0xFFF0) return 0;   // up to 16 behind the last one played: late or repeated
      if (gap > 5) gap = 0;          // a new stream, the other PC restarted, or a long pause: nothing to conceal
      last = seq;
      var o = MemoryMarshal.Cast<byte, short>(pcm.AsSpan());
      for (int i = 0; i < gap && (w + frame) * c <= o.Length; i++) { w += dec.Decode(ReadOnlySpan<byte>.Empty, o.Slice(w * c), frame); Concealed++; }
      w += dec.Decode(d.AsSpan(8), o.Slice(w * c), o.Length / c - w);
      return w * c * 2;
    }
  }

  // ---------- audio threads: DeskGlide.ps1 sets these flags, the threads do the rest ----------
  // Each PC sends one stream and receives one: the headphones PC receives the other PC's sound and sends its microphone,
  // the other PC sends its sound and plays that microphone into VB-Cable. So one port and one packet format serve both.
  public const int Sound = 1, Mic = 2;
  public static volatile int SendMode, RecvMode;   // 0 off, Sound (loopback of the default output) or Mic (default microphone)
  public static volatile int RecvDevice = -1;      // waveOut device to play into: -1 = default output, else CABLE Input
  public static volatile bool RemoteOn;
  public static volatile IPEndPoint Target;
  public static volatile byte[] Key;
  public static int Sent, Got, Bad;
  static volatile string sendErr = "", recvErr = "";   // each cleared by its loop once it works again
  public static string LastError { get { return sendErr != "" ? sendErr : recvErr; } }

  public static void StartAudio(int port) {
    var t = new Thread(SendLoop); t.IsBackground = true; t.Start();
    var r = new Thread(() => RecvLoop(port)); r.IsBackground = true; r.Start();
  }
  static void SendLoop() {
    while (true) {
      try {
        if (CaptureStale || SendMode != capMode) { CaptureStale = false; StopCapture(); }   // another default device, or switched between sound and microphone
        if (SendMode != 0 && udp != null) Sent += PumpSend(100); else { sendErr = ""; Thread.Sleep(100); }
      } catch (Exception e) { sendErr = e.Message; Thread.Sleep(1000); }
    }
  }
  // One socket on the audio port sends and receives: what comes back from the other PC's audio port then answers what this
  // PC sent there, so a firewall that blocks the port (a company laptop's) lets it in. While receiving, a 4-byte keepalive
  // each second keeps that open even when this PC has nothing to send (no sound playing, loopback sends nothing).
  static readonly byte[] KeepAlive = { (byte)'D', (byte)'G', (byte)'K', (byte)'A' };
  static void RecvLoop(int port) {
    int kaAt = Environment.TickCount - 1000;
    while (true) {
      try {
        if (rx == null) {
          rx = new UdpClient(port); rx.Client.ReceiveTimeout = 20;
          rx.Client.IOControl(-1744830452, new byte[4], null);   // SIO_UDP_CONNRESET off: a send to a closed port must not fail the next receive
          udp = rx;
        }
        if (RecvMode != 0) {
          IPEndPoint t = Target;
          if (t != null && Environment.TickCount - kaAt >= 1000) { kaAt = Environment.TickCount; rx.Send(KeepAlive, KeepAlive.Length, t); }
          Got += PumpReceive(100);
        } else {   // not receiving: nothing plays, and old packets don't pile up for later
          CloseOut(); while (rx.Available > 0) { IPEndPoint ep = null; rx.Receive(ref ep); }
          Thread.Sleep(100);
        }
        recvErr = "";
      } catch (Exception e) { recvErr = e.Message; Thread.Sleep(1000); }
    }
  }

  // waveOut device whose name starts with this ("CABLE Input" for VB-Audio Virtual Cable), or -1
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  struct WAVEOUTCAPS { public ushort mid, pid; public uint ver; [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string name; public uint formats; public ushort ch, res; public uint support; }
  [DllImport("winmm.dll")] static extern int waveOutGetNumDevs();
  [DllImport("winmm.dll", CharSet=CharSet.Unicode)] static extern int waveOutGetDevCaps(IntPtr id, ref WAVEOUTCAPS c, int size);
  public static string[] OutputDevices() {
    var o = new List<string>();
    for (int i = 0, n = waveOutGetNumDevs(); i < n; i++) { var c = new WAVEOUTCAPS(); o.Add(waveOutGetDevCaps(new IntPtr(i), ref c, Marshal.SizeOf(c)) == 0 ? c.name : ""); }
    return o.ToArray();
  }
  public static int FindOutput(string prefix) {
    var d = OutputDevices();
    for (int i = 0; i < d.Length; i++) if (d[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return i;
    return -1;
  }

  // ---------- WASAPI capture: loopback of the default output, or the default microphone (COM interop) ----------
  [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo {}
  [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMMDeviceEnumerator {
    int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection devices);
    int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    int RegisterEndpointNotificationCallback(IMMNotificationClient client);
    int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
  }
  [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMMDeviceCollection { int GetCount(out int n); int Item(int i, out IMMDevice device); }
  [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  public interface IMMNotificationClient {
    void OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
    void OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
    void OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
    void OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
    void OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropKey key);
  }
  [StructLayout(LayoutKind.Sequential)] public struct PropKey { public Guid Fmt; public int Pid; }
  // Speakers plugged in or out, or a new default: Windows calls this on its own threads, so it only raises a flag that the app
  // reads twice a second (anything slow in here would hold up Windows' audio).
  public class EndpointWatch : IMMNotificationClient {
    public void OnDeviceStateChanged(string id, int state) { EndpointsChanged = true; }
    public void OnDeviceAdded(string id) { EndpointsChanged = true; }
    public void OnDeviceRemoved(string id) { EndpointsChanged = true; }
    public void OnDefaultDeviceChanged(int flow, int role, string id) { if (flow == 0) EndpointsChanged = true; if (role == 0) CaptureStale = true; }
    public void OnPropertyValueChanged(string id, PropKey key) { }
  }
  public static volatile bool EndpointsChanged;
  static volatile bool CaptureStale;   // capture goes on with the device it was opened on: open the new default one
  static IMMDeviceEnumerator watchEn; static EndpointWatch watch;   // kept alive: Windows holds the callback until the process ends
  public static bool WatchEndpoints() {
    if (watch != null) return true;
    try { watchEn = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo(); var w = new EndpointWatch(); Check(watchEn.RegisterEndpointNotificationCallback(w)); watch = w; return true; }
    catch { return false; }
  }
  // Headphones or a headset among this PC's working speakers (IsHeadphones); null if Windows can't say
  public static bool? HeadphonesHere() {
    try {
      var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo(); IMMDevice dev; string def = null, id;
      try { en.GetDefaultAudioEndpoint(0, 0, out dev); dev.GetId(out def); } catch { }   // no speaker at all: no default
      IMMDeviceCollection list; Check(en.EnumAudioEndpoints(0, 1, out list));   // eRender, DEVICE_STATE_ACTIVE
      int n; Check(list.GetCount(out n));
      for (int i = 0; i < n; i++) {
        list.Item(i, out dev); dev.GetId(out id);
        using (var k = EndpointProps(id))
          if (k != null && IsHeadphones(k.GetValue("{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},0") is int f ? f : 0, EndpointName(k),   // PKEY_AudioEndpoint_FormFactor
                                        k.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},24") as string, id == def)) return true;   // PKEY_Device_EnumeratorName: USB, BTHENUM, HDAUDIO...
      }
      return false;
    } catch { return null; }
  }
  // Headphones or a headset: Windows' form factor says so (Headphones 3 or Headset 5: a headphone jack, Bluetooth), or the
  // default speaker is a USB or Bluetooth device whose name says so (USB headsets often call themselves Speakers). VB-Cable never.
  public static bool IsHeadphones(int formFactor, string name, string bus, bool isDefault) {
    if (IsVirtualCable(name ?? "")) return false;
    if (formFactor == 3 || formFactor == 5) return true;
    var ci = System.Text.RegularExpressions.RegexOptions.IgnoreCase;
    return isDefault && System.Text.RegularExpressions.Regex.IsMatch(bus ?? "", "^(USB|BTH)", ci)
        && System.Text.RegularExpressions.Regex.IsMatch(name ?? "", "head(set|phone)|ear(phone|bud)|hands-free|airpods|buds", ci);
  }
  static RegistryKey EndpointProps(string id) {
    return id == null ? null : Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\" + id.Substring(id.LastIndexOf('.') + 1) + @"\Properties");
  }
  static string EndpointName(RegistryKey k) {   // "Speakers (USB Audio Device)"
    string n = k.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string ?? "", d = k.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string ?? "";
    return d == "" ? n : n + " (" + d + ")";
  }
  [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMMDevice {
    int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    int OpenPropertyStore(int access, out IntPtr store);
    int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
  }
  // The default speaker as Sound settings shows it, "Speakers (USB Audio Device)", or "" if unknown. Windows keeps each
  // endpoint's names under its id in the registry (readable by any user), which saves the property-store interop.
  public static string DefaultOutputName() {
    try {
      var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo(); IMMDevice dev; string id;
      if (en.GetDefaultAudioEndpoint(0, 0, out dev) < 0 || dev.GetId(out id) < 0 || id == null) return "";
      using (var k = EndpointProps(id)) return k == null ? "" : EndpointName(k);
    } catch { return ""; }
  }
  // VB-Cable as the default speaker: this PC's sound goes into the virtual cable (silent), and on the PC that gets the
  // microphone, the microphone played into CABLE Input comes back out as this PC's sound. VB-Cable's installer may set it.
  public static bool IsVirtualCable(string output) { return output.IndexOf("VB-Audio", StringComparison.OrdinalIgnoreCase) >= 0 || output.StartsWith("CABLE ", StringComparison.OrdinalIgnoreCase); }
  [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioClient {
    int Initialize(int shareMode, int flags, long bufferDuration, long periodicity, IntPtr format, IntPtr session);
    int GetBufferSize(out uint n);
    int GetStreamLatency(out long l);
    int GetCurrentPadding(out uint p);
    int IsFormatSupported(int m, IntPtr f, out IntPtr c);
    int GetMixFormat(out IntPtr format);
    int GetDevicePeriod(out long d, out long m);
    int Start(); int Stop(); int Reset();
    int SetEventHandle(IntPtr h);
    int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
  }
  [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioCaptureClient {
    int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong pos, out ulong qpc);
    int ReleaseBuffer(uint frames);
    int GetNextPacketSize(out uint frames);
  }
  static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

  static IAudioClient client; static IAudioCaptureClient capture; static int capMode;
  static int srcCh, srcRate, srcBits; static bool srcFloat;
  static UdpClient udp; static ushort seq;
  static byte[] outBuf = new byte[4096]; static int outLen;
  const int ChunkFrames = 288;   // 6 ms at 48 kHz; 1152 bytes stereo, fits one UDP packet
  public static volatile bool PeerOpus;   // the other PC plays Opus ('opus' in its cx): send that instead of PCM
  static Concentus.Structs.OpusEncoder enc; static int encRate, encCh;

  static void InitCapture() {
    var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
    int mode = SendMode; bool mic = mode == Mic;
    IMMDevice dev; Check(en.GetDefaultAudioEndpoint(mic ? 1 : 0, 0, out dev));   // eCapture or eRender, eConsole
    Guid iid = typeof(IAudioClient).GUID; object o;
    Check(dev.Activate(ref iid, 23, IntPtr.Zero, out o)); client = (IAudioClient)o;
    IntPtr fmt; Check(client.GetMixFormat(out fmt));
    int tag = (ushort)Marshal.ReadInt16(fmt, 0);
    srcCh = Marshal.ReadInt16(fmt, 2); srcRate = Marshal.ReadInt32(fmt, 4); srcBits = Marshal.ReadInt16(fmt, 14);
    srcFloat = tag == 3 || (tag == 0xFFFE && Marshal.ReadInt32(fmt, 24) == 3);
    try { Check(client.Initialize(0, mic ? 0 : 0x00020000, 1000000, 0, fmt, IntPtr.Zero)); }   // shared, LOOPBACK for sound, 100 ms
    finally { Marshal.FreeCoTaskMem(fmt); }
    iid = typeof(IAudioCaptureClient).GUID;
    Check(client.GetService(ref iid, out o)); capture = (IAudioCaptureClient)o;
    Check(client.Start());
    outLen = 0; capMode = mode; enc = null; NewAudioSession();   // a new stream gets a new session key (and a fresh Opus encoder)
  }

  static void StopCapture() {
    if (client == null) return;
    try { client.Stop(); } catch {}
    if (capture != null) Marshal.ReleaseComObject(capture);
    Marshal.ReleaseComObject(client);
    capture = null; client = null; capMode = 0;
  }

  public static short ToPcm16(float v) {
    int s = (int)(v * 32767f);
    return (short)(s > 32767 ? 32767 : s < -32768 ? -32768 : s);
  }

  // Captures and sends for about ms milliseconds. Returns packets sent.
  static int PumpSend(int ms) {
    int sent = 0; DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
    while (DateTime.UtcNow < end) {
      try {
        if (client == null) InitCapture();
        uint n; Check(capture.GetNextPacketSize(out n));
        if (n == 0) { Thread.Sleep(3); continue; }
        IntPtr data; uint frames, flags; ulong p1, p2;
        Check(capture.GetBuffer(out data, out frames, out flags, out p1, out p2));
        int bps = srcBits / 8, bpf = srcCh * bps;
        byte[] raw = new byte[frames * bpf];
        if ((flags & 2) == 0) Marshal.Copy(data, raw, 0, raw.Length);   // 2 = SILENT: keep zeros
        Check(capture.ReleaseBuffer(frames));
        int och = Math.Min(srcCh, 2);   // ponytail: surround sound is cut to front left/right
        // Opus when the other PC plays it (DeskGlide 6) and the rate is one Opus takes (44.1 kHz isn't: that stays PCM)
        bool opus = UseOpus(PeerOpus, srcRate); int chunk = opus ? srcRate / 100 : ChunkFrames;
        if (opus && (enc == null || encRate != srcRate || encCh != och)) { enc = NewOpusEncoder(srcRate, och); encRate = srcRate; encCh = och; }
        for (int f = 0; f < frames; f++) {
          for (int c = 0; c < och; c++) {
            int off = f * bpf + c * bps; float v;
            if (srcFloat) v = BitConverter.ToSingle(raw, off);
            else if (srcBits == 16) v = BitConverter.ToInt16(raw, off) / 32768f;
            else if (srcBits == 24) v = (raw[off] | raw[off + 1] << 8 | (sbyte)raw[off + 2] << 16) / 8388608f;
            else v = BitConverter.ToInt32(raw, off) / 2147483648f;
            short s = ToPcm16(v);
            outBuf[outLen++] = (byte)s; outBuf[outLen++] = (byte)(s >> 8);
          }
          if (outLen >= chunk * och * 2) {
            byte[] pkt = opus ? MakeOpusPacket(Key, enc, srcRate, och, seq++, outBuf, outLen) : MakePacket(Key, srcRate, och, seq++, outBuf, outLen); outLen = 0;
            IPEndPoint t = Target; if (t != null) { udp.Send(pkt, pkt.Length, t); sent++; }
          }
        }
        sendErr = "";
      } catch (Exception e) {
        // device changed or unplugged: rebuild capture on the next pass
        sendErr = e.Message; StopCapture(); Thread.Sleep(1000);
      }
    }
    return sent;
  }

  // ---------- winmm playback ----------
  [StructLayout(LayoutKind.Sequential)] struct WAVEFORMATEX { public ushort tag, ch; public uint rate, avg; public ushort align, bits, cb; }
  [StructLayout(LayoutKind.Sequential)] struct WAVEHDR { public IntPtr data; public uint len, rec; public IntPtr user; public uint flags, loops; public IntPtr next, reserved; }
  [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WAVEFORMATEX f, IntPtr cb, IntPtr inst, int flags);
  [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
  [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
  [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
  [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
  [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);

  static readonly int HdrSize = Marshal.SizeOf(typeof(WAVEHDR));
  static readonly int LenOff = (int)Marshal.OffsetOf(typeof(WAVEHDR), "len");
  static readonly int FlagsOff = (int)Marshal.OffsetOf(typeof(WAVEHDR), "flags");
  const int Blocks = 6;      // 10 ms each: at most ~60 ms queued in the sound card
  static readonly JitterBuf jb = new JitterBuf(); static bool playing;   // how much to gather before playing: see JitterBuf
  public static int AudioGaps { get { return jb.Gaps; } }
  public static int AudioBufferMs { get { return jb.Target * 10; } }

  static UdpClient rx;
  static IntPtr wave = IntPtr.Zero; static int wRate, wCh, wDev = -2, blockBytes;
  static IntPtr[] hdrs, datas; static bool[] busy;
  static Queue<byte[]> pending = new Queue<byte[]>();
  static byte[] fill; static int fillLen;
  static readonly OpusIn opusIn = new OpusIn(); static readonly byte[] opusPcm = new byte[(5760 + 5 * 480) * 2 * 2];   // 120 ms (Opus's longest packet) + 5 concealed frames, stereo

  // Receives and plays for about ms milliseconds. Returns authenticated packets.
  static int PumpReceive(int ms) {
    int got = 0; DateTime end = DateTime.UtcNow.AddMilliseconds(ms);
    while (DateTime.UtcNow < end) {
      byte[] p; IPEndPoint ep = null;
      try { p = rx.Receive(ref ep); } catch (SocketException) { Feed(); continue; }
      if (p.Length == KeepAlive.Length) continue;   // the other PC keeping its firewall open
      int rate, ch; bool opus; p = OpenPacket(Key, p, out rate, out ch, out opus);
      if (p == null) { Bad++; continue; }
      got++;
      if (RecvMode == Sound && !RemoteOn) continue;   // follow mode: the mouse is on this PC, drop the other PC's sound
      if (wave == IntPtr.Zero || rate != wRate || ch != wCh || RecvDevice != wDev) OpenOut(rate, ch);
      int from = 8, n = p.Length;   // PCM after the 8-byte header; Opus decoded (with any lost packets concealed) into opusPcm
      if (opus) { n = opusIn.Decode(p, rate, ch, opusPcm); p = opusPcm; from = 0; }
      if (RecvMode == Sound) Scale(p, from, n - from, Volume);   // the volume slider is for the other PC's sound, not its microphone
      for (int i = from; i < n; ) {
        int k = Math.Min(blockBytes - fillLen, n - i);
        Buffer.BlockCopy(p, i, fill, fillLen, k); fillLen += k; i += k;
        if (fillLen == blockBytes) { pending.Enqueue(fill); fill = new byte[blockBytes]; fillLen = 0; }
      }
      Feed();
    }
    return got;
  }

  static void Feed() {
    if (wave == IntPtr.Zero) return;
    int inFlight = 0;
    for (int i = 0; i < Blocks; i++) {
      if (busy[i] && (Marshal.ReadInt32(hdrs[i], FlagsOff) & 1) != 0) busy[i] = false;   // WHDR_DONE
      if (busy[i]) inFlight++;
    }
    int now = Environment.TickCount; jb.Tick(now);
    if (playing && inFlight == 0 && pending.Count == 0) { playing = false; jb.Starved(now); }   // ran dry
    while (pending.Count > jb.Target + 3) pending.Dequeue();   // a burst after a delay: drop the oldest, so the delay stays bounded
    if (!playing) { if (pending.Count < jb.Target) return; playing = true; jb.Resumed(now); }
    for (int i = 0; i < Blocks && pending.Count > 0; i++) {
      if (busy[i]) continue;
      byte[] b = pending.Dequeue();
      Marshal.Copy(b, 0, datas[i], blockBytes);
      Marshal.WriteInt32(hdrs[i], LenOff, blockBytes);
      Marshal.WriteInt32(hdrs[i], FlagsOff, Marshal.ReadInt32(hdrs[i], FlagsOff) & ~1);
      if (waveOutWrite(wave, hdrs[i], HdrSize) != 0) { CloseOut(); return; }   // the speakers are gone: the next packet opens the ones there are now
      busy[i] = true;
    }
  }

  static void OpenOut(int rate, int ch) {
    CloseOut();
    var f = new WAVEFORMATEX { tag = 1, ch = (ushort)ch, rate = (uint)rate, bits = 16,
                               align = (ushort)(ch * 2), avg = (uint)(rate * ch * 2), cb = 0 };
    int dev = RecvDevice; int r = waveOutOpen(out wave, dev, ref f, IntPtr.Zero, IntPtr.Zero, 0);   // -1 = default output device
    if (r != 0) { wave = IntPtr.Zero; throw new InvalidOperationException("waveOutOpen failed: " + r); }
    wRate = rate; wCh = ch; wDev = dev; blockBytes = rate / 100 * ch * 2;
    fill = new byte[blockBytes]; fillLen = 0; pending.Clear(); playing = false;
    hdrs = new IntPtr[Blocks]; datas = new IntPtr[Blocks]; busy = new bool[Blocks];
    for (int i = 0; i < Blocks; i++) {
      datas[i] = Marshal.AllocHGlobal(blockBytes);
      hdrs[i] = Marshal.AllocHGlobal(HdrSize);
      Marshal.Copy(new byte[HdrSize], 0, hdrs[i], HdrSize);
      Marshal.WriteIntPtr(hdrs[i], 0, datas[i]);
      Marshal.WriteInt32(hdrs[i], LenOff, blockBytes);
      waveOutPrepareHeader(wave, hdrs[i], HdrSize);
    }
  }

  static void CloseOut() {
    if (wave == IntPtr.Zero) return;
    waveOutReset(wave);
    for (int i = 0; i < Blocks; i++) {
      waveOutUnprepareHeader(wave, hdrs[i], HdrSize);
      Marshal.FreeHGlobal(hdrs[i]); Marshal.FreeHGlobal(datas[i]);
    }
    waveOutClose(wave); wave = IntPtr.Zero;
  }

  // ---------- follow the mouse: per-app mute on this PC ----------
  public static HashSet<string> Muted = new HashSet<string>();   // session ids WE muted

  [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionManager2 {
    int GetAudioSessionControl(IntPtr g, int f, out IntPtr c);
    int GetSimpleAudioVolume(IntPtr g, int f, out IntPtr v);
    int GetSessionEnumerator(out IAudioSessionEnumerator e);
  }
  [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionEnumerator {
    int GetCount(out int n);
    int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s);
  }
  [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionControl2 {
    int GetState(out int s);
    int GetDisplayName(out IntPtr n);
    int SetDisplayName(IntPtr n, IntPtr g);
    int GetIconPath(out IntPtr p);
    int SetIconPath(IntPtr p, IntPtr g);
    int GetGroupingParam(out Guid g);
    int SetGroupingParam(IntPtr g, IntPtr c);
    int RegisterAudioSessionNotification(IntPtr n);
    int UnregisterAudioSessionNotification(IntPtr n);
    int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    int GetProcessId(out uint pid);
  }
  [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface ISimpleAudioVolume {
    int SetMasterVolume(float v, IntPtr ctx);
    int GetMasterVolume(out float v);
    int SetMute(bool m, IntPtr ctx);
    int GetMute(out bool m);
  }

  // mute=true: mute every app on the default output except selfPid (new apps get caught on the next call).
  // mute=false: unmute only the apps we muted, so apps the user muted stay muted. On every output: the default may have changed
  // since. The ones not found (app closed, device unplugged) stay in Muted: Windows keeps them muted for their next start.
  // Never throws: with no output device or no audio service there is nothing to do.
  public static void MuteOthers(bool mute, int selfPid) {
    try {
      var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo(); IMMDevice dev; var devs = new List<IMMDevice>();
      if (mute) { if (en.GetDefaultAudioEndpoint(0, 0, out dev) >= 0) devs.Add(dev); }
      else {
        IMMDeviceCollection all; Check(en.EnumAudioEndpoints(0, 1, out all)); int c; Check(all.GetCount(out c));   // eRender, DEVICE_STATE_ACTIVE
        for (int i = 0; i < c; i++) if (all.Item(i, out dev) >= 0) devs.Add(dev);
        Marshal.ReleaseComObject(all);
      }
      var done = new HashSet<string>();
      foreach (var d in devs) { try { MuteOn(d, mute, selfPid, done); } catch { } Marshal.ReleaseComObject(d); }   // one dead device must not stop the rest
      Muted.ExceptWith(done); Marshal.ReleaseComObject(en);
    } catch { }
  }
  static void MuteOn(IMMDevice dev, bool mute, int selfPid, HashSet<string> done) {   // done: the ids of Muted that are unmuted now
    Guid iid = typeof(IAudioSessionManager2).GUID; object o;
    Check(dev.Activate(ref iid, 23, IntPtr.Zero, out o));
    var mgr = (IAudioSessionManager2)o;
    IAudioSessionEnumerator list; Check(mgr.GetSessionEnumerator(out list));
    int n; Check(list.GetCount(out n));
    for (int i = 0; i < n; i++) {
      object s; if (list.GetSession(i, out s) < 0 || s == null) continue;
      try {
        var ctl = (IAudioSessionControl2)s; var vol = (ISimpleAudioVolume)s;
        uint pid; ctl.GetProcessId(out pid);
        if (pid == (uint)selfPid) continue;
        string id; if (ctl.GetSessionIdentifier(out id) < 0 || id == null) continue;
        bool m; vol.GetMute(out m);
        if (mute && !m) { vol.SetMute(true, IntPtr.Zero); Muted.Add(id); }
        else if (!mute && Muted.Contains(id)) { if (m) vol.SetMute(false, IntPtr.Zero); done.Add(id); }
      } finally { Marshal.ReleaseComObject(s); }
    }
    Marshal.ReleaseComObject(list); Marshal.ReleaseComObject(mgr);
  }
}

// ======================= DeskGlide Link: DeskGlide's own keyboard and mouse sharing =======================
// The PC the keyboard and mouse are plugged into (the sender) reads the mouse with Raw Input. While the other PC has
// control, low-level hooks swallow local input (they only enqueue and return) and the sender moves its own model of the
// other PC's pointer over that PC's monitors, sending absolute positions: a lost packet never shifts the pointer. Keys,
// buttons and the wheel go on a reliable stream. One UDP datagram:
//   'D' 'L' [protocol] [kind: 0 hello, 1 session] [sender nonce:8]  Dg.Encrypt(key, those 12 bytes, body)
// hello (the same in every protocol version): key = SessionKey(pairing, "link hello"), body = [their nonce we know:8][time ms:8][name]
// session: key = SessionKey(pairing, "link", lower nonce + higher nonce), body = [type][ack:4] then
//   H heartbeat [seq:4][time us:4][echo:4][held us:4][flags: 1 = a game holds the pointer][pointer x:4 y:4][n][n x (l t r b:4, dpi:2)]
//   M mouse     [seq:4][mode: 0 absolute, 1 relative running sums][x:4][y:4]
//   R reliable  [seq:4] + E enter [x:4 y:4] | L leave | K key [scan][flags: 1 up, 2 extended][vk][modifiers]
//               | B button [b][down][relative][x:4 y:4] | W wheel [horizontal][delta:2] | X lock this PC too
//   A ack only
