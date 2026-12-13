namespace DeskGlide;

// File copy-paste. The PC where files were copied serves them over TCP; the other PC pulls them when the mouse
// arrives there. Every frame is encrypted and authenticated (Dg.Encrypt) with a key for this one connection.
public static class Files {
  // ---- sender ----
  public static volatile string OfferId = "";   // the files on this PC's clipboard, as offered to the other PC
  public static volatile string[] OfferPaths;
  public static volatile byte[] Key;            // the pairing key
  public static volatile string ServeError = "";
  public static volatile Func<byte[]> LogProvider;   // DeskGlide 6: this PC's log for the other PC's "log:" request; null = "gone", as 5.x answers
  // Total bytes of the files (folders walked), or -1 if over limit. ponytail: walks on the caller's thread, stops at the limit
  public static long Measure(string[] paths, long limit) { return Measure(paths, limit, out _); }
  public static long Measure(string[] paths, long limit, out long newest) {   // newest: the latest write time, UTC ticks
    long n = 0; newest = 0;
    foreach (var p in paths) {
      if (File.Exists(p)) { var fi = new FileInfo(p); n += fi.Length; newest = Math.Max(newest, fi.LastWriteTimeUtc.Ticks); }
      else if (Directory.Exists(p)) foreach (var f in new DirectoryInfo(p).EnumerateFiles("*", SearchOption.AllDirectories)) { n += f.Length; newest = Math.Max(newest, f.LastWriteTimeUtc.Ticks); if (n > limit) return -1; }
      if (n > limit) return -1;
    }
    return n;
  }
  public static void Offer(string[] paths) { OfferPaths = paths; OfferId = paths == null ? "" : Dg.Hex(Dg.Random(8)); }
  public static void Serve(int port) {
    var t = new Thread(() => {
      var l = new TcpListener(IPAddress.Any, port); l.Start();
      while (true) { var c = l.AcceptTcpClient(); var w = new Thread(() => ServeOne(c)); w.IsBackground = true; w.Start(); }
    });
    t.IsBackground = true; t.Start();
  }
  static void ServeOne(TcpClient c) {
    bool handed = false;
    try {
      c.ReceiveTimeout = 15000; c.SendTimeout = 60000; var s = c.GetStream();
      byte[] first = ReadN(s, 16);
      if (Arrived(first, c)) { handed = true; return; }   // the other PC connected out to here, for a transfer this PC asked for
      ServeStream(s, first);
    } catch (Exception e) { ServeError = e.Message; }
    finally { if (!handed) c.Close(); }
  }
  // Asked over the control channel by the other PC, whose connections in to here a firewall blocks (a company laptop's,
  // say): connect out to it and serve on that connection instead. Same protocol, same keys; only who dials differs.
  static string lastTicket;
  public static void Reverse(string host, int port, string ticket) {
    if (ticket == null || !System.Text.RegularExpressions.Regex.IsMatch(ticket, "^[0-9a-f]{16}$") || ticket == lastTicket) return;
    lastTicket = ticket;   // the request is sent twice in case one is lost
    var t = new Thread(() => {
      try {
        using (var c = new TcpClient()) {
          if (!c.ConnectAsync(host, port).Wait(5000)) return;
          c.ReceiveTimeout = 15000; c.SendTimeout = 60000; var s = c.GetStream();
          s.Write(Encoding.ASCII.GetBytes(ticket), 0, 16); ServeStream(s, ReadN(s, 16));
        }
      } catch (Exception e) { ServeError = e.Message; }
    });
    t.IsBackground = true; t.Start();
  }
  // ---- this PC asks the other to connect out to here: tickets it waits for ----
  static readonly Dictionary<string, System.Threading.Tasks.TaskCompletionSource<TcpClient>> waiting = new Dictionary<string, System.Threading.Tasks.TaskCompletionSource<TcpClient>>();
  public static string NewTicket() { string t = Dg.Hex(Dg.Random(8)); lock (waiting) waiting[t] = new System.Threading.Tasks.TaskCompletionSource<TcpClient>(); return t; }
  static bool Arrived(byte[] first, TcpClient c) {
    System.Threading.Tasks.TaskCompletionSource<TcpClient> w; string t = Encoding.ASCII.GetString(first);
    lock (waiting) { if (!waiting.TryGetValue(t, out w)) return false; waiting.Remove(t); }
    if (!w.TrySetResult(c)) c.Close();   // the fetch already gave up or went the direct way
    return true;
  }
  // A connection to the other PC: whichever comes first, connecting to it, or (with a ticket) it connecting out to here.
  // ponytail: the ticket only routes the connection; the pairing key still decides, so a stranger with the ticket gets nothing
  internal static TcpClient Open(string host, int port, string ticket, int ms) {
    System.Threading.Tasks.TaskCompletionSource<TcpClient> w = null;
    if (ticket != null) lock (waiting) waiting.TryGetValue(ticket, out w);
    var direct = new TcpClient(); System.Threading.Tasks.Task dt = direct.ConnectAsync(host, port);
    TcpClient got = null; DateTime until = DateTime.UtcNow.AddMilliseconds(ms);
    try {
      while (got == null) {
        if (w != null && w.Task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) { got = w.Task.Result; break; }
        if (dt != null && dt.IsCompleted) { if (dt.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) { got = direct; break; } dt = null; }   // refused: still wait for the other PC
        int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
        if (left <= 0 || (dt == null && w == null)) break;
        var all = new List<System.Threading.Tasks.Task>(); if (dt != null) all.Add(dt); if (w != null) all.Add(w.Task);
        System.Threading.Tasks.Task.WaitAny(all.ToArray(), left);
      }
    } finally {
      if (ticket != null) lock (waiting) waiting.Remove(ticket);
      if (w != null && !w.TrySetCanceled() && w.Task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && w.Task.Result != got) w.Task.Result.Close();
      if (got != direct) direct.Close();
    }
    if (got == null) throw new IOException("the other PC didn't answer");
    return got;
  }
  static void ServeStream(Stream s, byte[] nr) {
    byte[] ns = Dg.Random(16); s.Write(ns, 0, 16);
    byte[] k = Dg.SessionKey(Key, "files", Cat(nr, ns)); long rx = 0, tx = 0;
    string id = Encoding.UTF8.GetString(ReadFrame(s, k, 'R', rx++));   // a PC without the pairing key fails here, before anything is sent
    if (id.StartsWith("clip:")) { Clip.Serve(s, k, id.Substring(5), ref tx); return; }   // text or a picture (DeskGlide Link)
    if (id == "log:") {   // DeskGlide 6 ('log' in cx): this PC's log, for "Get <this PC>'s log" on the other PC
      byte[] lg = null; try { lg = LogProvider?.Invoke(); } catch { }
      if (lg == null) Clip.Gone(s, k, ref tx); else Clip.Send(s, k, "log", lg, ref tx);
      return;
    }
    string[] paths = OfferPaths;
    if (paths == null || id != OfferId) { WriteFrame(s, k, 'S', tx++, Encoding.UTF8.GetBytes("gone"), 0, 4); return; }
    var list = new List<KeyValuePair<string, string>>(); var m = new StringBuilder();   // relative path -> full path
    foreach (var p in paths) {
      string top = Path.GetFileName(p.TrimEnd('\\'));
      if (File.Exists(p)) { list.Add(new KeyValuePair<string, string>(top, p)); m.Append("F\t" + new FileInfo(p).Length + "\t" + top + "\n"); continue; }
      var root = new DirectoryInfo(p); m.Append("D\t" + top + "\n");
      foreach (var d in root.EnumerateDirectories("*", SearchOption.AllDirectories)) m.Append("D\t" + top + "/" + Rel(root, d.FullName) + "\n");
      foreach (var f in root.EnumerateFiles("*", SearchOption.AllDirectories)) {
        string r = top + "/" + Rel(root, f.FullName); list.Add(new KeyValuePair<string, string>(r, f.FullName)); m.Append("F\t" + f.Length + "\t" + r + "\n");
      }
    }
    byte[] mb = Encoding.UTF8.GetBytes("ok\n" + m); WriteFrame(s, k, 'S', tx++, mb, 0, mb.Length);
    var buf = new byte[65536];
    foreach (var e in list) using (var f = new FileStream(e.Value, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
      int n; while ((n = f.Read(buf, 0, buf.Length)) > 0) WriteFrame(s, k, 'S', tx++, buf, 0, n);
    }
    WriteFrame(s, k, 'S', tx++, buf, 0, 0);   // end
  }
  static string Rel(DirectoryInfo root, string full) { return full.Substring(root.FullName.TrimEnd('\\').Length + 1).Replace('\\', '/'); }

  // ---- receiver ----
  public static volatile string Status = "";    // "" idle, "busy", "ok", or "error: ..."
  public static long Done, Total;
  public static string[] Result;                 // the saved files and folders, top level
  public static void Fetch(string host, int port, byte[] key, string id, string root, long limit) { Fetch(host, port, key, id, root, limit, null); }
  // ticket: from NewTicket, after asking the other PC to connect out to here with it
  public static void Fetch(string host, int port, byte[] key, string id, string root, long limit, string ticket) {
    Status = "busy"; Done = 0; Total = 0; Result = null; cancelled = false;
    var t = new Thread(() => { try { FetchRun(host, port, key, id, root, limit, ticket); Status = "ok"; } catch (Exception e) { Status = cancelled ? "cancelled" : "error: " + e.Message; } });
    t.IsBackground = true; t.Start();
  }
  static volatile bool cancelled; static volatile TcpClient fetching;
  // Stops the transfer in progress (Status becomes "cancelled"); what arrived so far is deleted
  public static void Cancel() { cancelled = true; var c = fetching; if (c != null) try { c.Close(); } catch {} }
  static void FetchRun(string host, int port, byte[] key, string id, string root, long limit, string ticket) {
    Directory.CreateDirectory(root);
    string stage = Path.Combine(root, ".incoming-" + Dg.Hex(Dg.Random(4))); var tops = new List<string>();
    try {
      using (var c = Open(host, port, ticket, 10000)) {
        fetching = c; if (cancelled) throw new IOException("cancelled");
        c.ReceiveTimeout = 60000; c.SendTimeout = 15000; var s = c.GetStream();
        byte[] nr = Dg.Random(16); s.Write(nr, 0, 16); byte[] ns = ReadN(s, 16);
        byte[] k = Dg.SessionKey(key, "files", Cat(nr, ns)); long rx = 0, tx = 0;
        byte[] ib = Encoding.UTF8.GetBytes(id); WriteFrame(s, k, 'R', tx++, ib, 0, ib.Length);
        string man;   // the sender drops a request it cannot decrypt, so a closed connection here means another pairing key
        try { man = Encoding.UTF8.GetString(ReadFrame(s, k, 'S', rx++)); } catch (IOException) { throw new IOException("the other PC refused: it is not paired with this one"); }
        if (!man.StartsWith("ok\n")) throw new IOException("the other PC no longer offers these files (copied something else?)");
        var files = new List<KeyValuePair<string, long>>();
        foreach (var line in man.Substring(3).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)) {
          var a = line.Split('\t'); string rel = a[a.Length - 1];
          string full = SafePath(stage, rel); if (full == null) throw new IOException("unsafe file name: " + rel);
          string top = rel.Split('/')[0]; if (!tops.Contains(top)) tops.Add(top);
          if (a[0] == "D" && a.Length == 2) Directory.CreateDirectory(full);
          else if (a[0] == "F" && a.Length == 3) { long n = long.Parse(a[1]); if (n < 0) throw new IOException("bad size"); files.Add(new KeyValuePair<string, long>(full, n)); Total += n; }
          else throw new IOException("bad file list");
        }
        if (Total > limit) throw new IOException("the files are larger than the limit set in Settings");
        foreach (var f in files) {
          Directory.CreateDirectory(Path.GetDirectoryName(f.Key));
          using (var o = File.Create(f.Key)) {
            long left = f.Value;
            while (left > 0) {
              if (cancelled) throw new IOException("cancelled");
              byte[] b = ReadFrame(s, k, 'S', rx++);
              if (b.Length == 0 || b.Length > left) throw new IOException("the transfer was cut short");
              o.Write(b, 0, b.Length); left -= b.Length; Done += b.Length;
            }
          }
        }
        if (ReadFrame(s, k, 'S', rx++).Length != 0) throw new IOException("bad end of transfer");
      }
      var done = new List<string>();
      foreach (var top in tops) { string src = Path.Combine(stage, top), dst = Unique(root, top); if (Directory.Exists(src)) Directory.Move(src, dst); else File.Move(src, dst); done.Add(dst); }
      Result = done.ToArray();
    } finally { fetching = null; try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch {} }
  }
  // "dir/sub/a.txt" under root, or null if it could leave root or isn't a plain relative name
  public static string SafePath(string root, string rel) {
    if (string.IsNullOrEmpty(rel) || rel.Length > 400 || rel.IndexOf('\\') >= 0 || rel.IndexOf(':') >= 0) return null;
    foreach (var part in rel.Split('/')) if (part == "" || part == "." || part == ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.EndsWith(".") || part.EndsWith(" ")) return null;
    string r = Path.GetFullPath(root).TrimEnd('\\') + "\\", full = Path.GetFullPath(Path.Combine(r, rel.Replace('/', '\\')));
    return full.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? full : null;
  }
  // root\name, or root\name (2).ext if that exists
  public static string Unique(string root, string name) {
    string p = Path.Combine(root, name); if (!File.Exists(p) && !Directory.Exists(p)) return p;
    string b = Path.GetFileNameWithoutExtension(name), x = Path.GetExtension(name);
    if (Directory.Exists(p)) { b = name; x = ""; }
    for (int i = 2; ; i++) { p = Path.Combine(root, b + " (" + i + ")" + x); if (!File.Exists(p) && !Directory.Exists(p)) return p; }
  }

  // frame: [length:4][Dg.Encrypt(key, direction + sequence, data)]. The sequence in the MAC stops reordering and replay.
  internal static void WriteFrame(Stream s, byte[] k, char dir, long seq, byte[] b, int off, int n) {
    byte[] e = Dg.Encrypt(k, Ad(dir, seq), b, off, n);
    s.Write(BitConverter.GetBytes(e.Length), 0, 4); s.Write(e, 0, e.Length);
  }
  internal static byte[] ReadFrame(Stream s, byte[] k, char dir, long seq) {
    int n = BitConverter.ToInt32(ReadN(s, 4), 0);
    if (n < 0 || n > 70000) throw new IOException("bad frame");
    byte[] d = Dg.Decrypt(k, Ad(dir, seq), ReadN(s, n), 0, n);
    if (d == null) throw new IOException("the other PC isn't paired with this one, or the data was changed on the way");
    return d;
  }
  static byte[] Ad(char dir, long seq) { var a = new byte[9]; a[0] = (byte)dir; BitConverter.GetBytes(seq).CopyTo(a, 1); return a; }
  internal static byte[] ReadN(Stream s, int n) {
    var b = new byte[n]; int got = 0;
    while (got < n) { int r = s.Read(b, got, n - got); if (r <= 0) throw new IOException("the connection closed"); got += r; }
    return b;
  }
  internal static byte[] Cat(byte[] a, byte[] b) { var o = new byte[a.Length + b.Length]; a.CopyTo(o, 0); b.CopyTo(o, a.Length); return o; }
}
