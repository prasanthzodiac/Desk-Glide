namespace DeskGlide;

// File copy-paste. The PC where files were copied serves them over TCP; the other PC pulls them when the mouse
// arrives there. Every frame is encrypted and authenticated (Dg.Encrypt) with a key for this one connection.
public static class Files {
  // ---- sender ----
  public static volatile string OfferId = "";   // the files on this PC's clipboard, as offered to the other PC
  public static volatile string[] OfferPaths;
  public static volatile byte[] Key;            // the pairing key
  public static volatile string ServeError = "";
  public static volatile Func<string, byte[]> ArtProvider;   // DeskGlide 6: the cover of what plays here, for the other PC's "art:<id>" request; null = "gone"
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
      while (true) {   // the port taken, or an accept that failed: said once in the log, tried again; never the end of the app
        TcpListener l = null;
        try {
          l = new TcpListener(IPAddress.Any, port); l.Start(); ListenError = "";
          while (true) {
            var c = l.AcceptTcpClient();
            if (Interlocked.Increment(ref serving) > MaxServing) { Interlocked.Decrement(ref serving); c.Close(); continue; }
            var w = new Thread(() => { try { ServeOne(c); } finally { Interlocked.Decrement(ref serving); } }); w.IsBackground = true; w.Start();
          }
        } catch (Exception e) { ListenError = e.Message; try { l?.Stop(); } catch { } Thread.Sleep(5000); }
      }
    });
    t.IsBackground = true; t.Start();
  }
  const int MaxServing = 16; static int serving; public static int Serving { get { return Volatile.Read(ref serving); } }   // connections at once: anyone on the network can connect, the key is checked after
  public static volatile string ListenError = "";
  static void ServeOne(TcpClient c) {
    bool handed = false;
    try {
      c.ReceiveTimeout = 15000; c.SendTimeout = 60000; var s = c.GetStream();
      byte[] first = ReadN(s, 16);
      if (Arrived(first, c)) { handed = true; return; }   // the other PC connected out to here, for a transfer this PC asked for
      ServeStream(s, first);
    } catch { }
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
      } catch { }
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
  // Resuming (DeskGlide 6, 'resume' in cx). A cut transfer's receiver keeps what arrived (.partial-<hash of the offer's
  // signature> in the drop folder, and the file list beside it as .partial-<hash>.list) and asks, instead of "<id>",
  //   "resume:<id>\t<file index>\t<byte offset>\t<SHA-256 hex of the file list and of every byte it has before that point>"
  // and the sender answers "ok\n@\t<index>\t<offset>\n<file list>", then the data from there on, framed as always. The
  // sender hashes its own file list and files up to that point: only if that matches does it start there, else it answers
  // "@\t0\t0" and sends everything (a file that changed but kept its size and write time, or bytes a power cut lost on the
  // receiver, never get spliced). ponytail: both PCs reread what was already sent (seconds, against minutes on a hotspot);
  // a running hash saved per file would skip that. 5.x never sends "resume:" and gets exactly the old answers.
  static void ServeStream(Stream s, byte[] nr) {
    byte[] ns = Dg.Random(16); s.Write(ns, 0, 16);
    byte[] k = Dg.SessionKey(Key, "files", Cat(nr, ns)); long rx = 0, tx = 0;
    s.ReadTimeout = 120000;   // a resuming receiver hashes what it has before it asks
    string id; using (new Timer(_ => s.Dispose(), null, 150000, Timeout.Infinite))   // however slowly it trickles in: nobody without the key holds a place for long
      id = Encoding.UTF8.GetString(ReadFrame(s, k, 'R', rx++));   // a PC without the pairing key fails here, before anything is sent
    if (id.StartsWith("clip:")) { Clip.Serve(s, k, id.Substring(5), ref tx); return; }   // text or a picture (DeskGlide Link)
    if (id == "log:") {   // DeskGlide 6 ('log' in cx): this PC's log, for "Get <this PC>'s log" on the other PC
      byte[] lg = null; try { lg = LogProvider?.Invoke(); } catch { }
      if (lg == null) Clip.Gone(s, k, ref tx); else Clip.Send(s, k, "log", lg, ref tx);
      return;
    }
    if (id.StartsWith("art:")) {   // ('now' in cx) the cover, for the other PC's control center
      byte[] a = null; try { a = ArtProvider?.Invoke(id.Substring(4)); } catch { }
      if (a == null) Clip.Gone(s, k, ref tx); else Clip.Send(s, k, "art", a, ref tx);
      return;
    }
    try { ServeFiles(s, k, id, tx); } catch (Exception e) { ServeError = e.Message; throw; }
  }
  static void ServeFiles(Stream s, byte[] k, string id, long tx) {
    int si = 0; long sn = 0; string want = null; string[] rq = id.StartsWith("resume:") ? id.Substring(7).Split('\t') : null;
    if (rq != null) { id = rq.Length == 4 && int.TryParse(rq[1], out si) && long.TryParse(rq[2], out sn) && si >= 0 && sn >= 0 ? rq[0] : ""; want = rq.Length == 4 ? rq[3] : ""; }
    string[] paths = OfferPaths;
    if (paths == null || id != OfferId) { WriteFrame(s, k, 'S', tx++, Encoding.UTF8.GetBytes("gone"), 0, 4); return; }
    var list = new List<KeyValuePair<string, string>>(); var m = new StringBuilder();   // relative path -> full path
    var lens = new List<long>(); var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var p in paths) {
      string top = TopName(used, Path.GetFileName(p.TrimEnd('\\')), Directory.Exists(p));
      if (File.Exists(p)) { long len = new FileInfo(p).Length; lens.Add(len); list.Add(new KeyValuePair<string, string>(top, p)); m.Append("F\t" + len + "\t" + top + "\n"); continue; }
      var root = new DirectoryInfo(p); m.Append("D\t" + top + "\n");
      foreach (var d in root.EnumerateDirectories("*", SearchOption.AllDirectories)) m.Append("D\t" + top + "/" + Rel(root, d.FullName) + "\n");
      foreach (var f in root.EnumerateFiles("*", SearchOption.AllDirectories)) {
        string r = top + "/" + Rel(root, f.FullName); long len = f.Length; lens.Add(len); list.Add(new KeyValuePair<string, string>(r, f.FullName)); m.Append("F\t" + len + "\t" + r + "\n");
      }
    }
    string at = "";
    if (want != null) {
      var full = new List<string>(); foreach (var e in list) full.Add(e.Value);
      if (si > list.Count || (si == list.Count && sn > 0) || want != PrefixHash(m.ToString(), full, si, sn)) { si = 0; sn = 0; }
      at = "@\t" + si + "\t" + sn + "\n";
    }
    byte[] mb = Encoding.UTF8.GetBytes("ok\n" + at + m); WriteFrame(s, k, 'S', tx++, mb, 0, mb.Length);
    var buf = new byte[65536];
    for (int i = si; i < list.Count; i++) using (var f = new FileStream(list[i].Value, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
      long left = lens[i]; if (i == si) { f.Seek(sn, SeekOrigin.Begin); left -= sn; }
      while (left > 0) {   // exactly the listed length: a log still being written grows meanwhile, and the receiver counts bytes
        int n = f.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (n <= 0) throw new IOException(list[i].Key + " got shorter while it was copied");
        WriteFrame(s, k, 'S', tx++, buf, 0, n); left -= n;
      }
    }
    WriteFrame(s, k, 'S', tx++, buf, 0, 0);   // end
  }
  // Two copied items with the same name (search results, two folders): the second becomes "name (2).ext"
  static string TopName(HashSet<string> used, string name, bool dir) {
    string b = dir ? name : Path.GetFileNameWithoutExtension(name), x = dir ? "" : Path.GetExtension(name), t = name;
    for (int i = 2; !used.Add(t); i++) t = b + " (" + i + ")" + x;
    return t;
  }
  static string Rel(DirectoryInfo root, string full) { return full.Substring(root.FullName.TrimEnd('\\').Length + 1).Replace('\\', '/'); }

  // ---- receiver ----
  public static volatile string Status = "";    // "" idle, "busy", "ok", or "error: ..."
  public static long Done, Total;
  public static long From;                       // bytes already here when the transfer started (resumed), counted in Done
  public static volatile bool Cut;               // the last failure was the connection, not a refusal: worth resuming
  public static string[] Result;                 // the saved files and folders, top level
  public static void Fetch(string host, int port, byte[] key, string id, string root, long limit) { Fetch(host, port, key, id, root, limit, null); }
  // ticket: from NewTicket, after asking the other PC to connect out to here with it. sig (Rules.OfferSig; only for a
  // sender with 'resume' in cx): a cut transfer keeps what arrived, and the next one with this sig continues from there
  public static void Fetch(string host, int port, byte[] key, string id, string root, long limit, string ticket, string sig = null) {
    Status = "busy"; Done = 0; Total = 0; From = 0; Cut = false; Result = null; cancelled = false;
    var t = new Thread(() => {
      try { FetchRun(host, port, key, id, root, limit, ticket, sig); Status = "ok"; }
      catch (Exception e) { Cut = !cancelled && e is IOException && e is not Refused; Status = cancelled ? "cancelled" : "error: " + e.Message; }
    });
    t.IsBackground = true; t.Start();
  }
  sealed class Refused : IOException { public bool Full; public Refused(string m) : base(m) { } }   // the other PC said no, or this PC's disk did: resuming won't help
  static bool DiskFull(IOException e) { return (e.HResult & 0xFFFF) is 39 or 112; }   // ERROR_HANDLE_DISK_FULL, ERROR_DISK_FULL
  static void Here(Action a) { try { a(); } catch (IOException e) { throw new Refused(DiskFull(e) ? "this PC's disk is full" : e.Message) { Full = DiskFull(e) }; } }   // this PC's disk, not the connection
  static long Free(string dir) { try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))).AvailableFreeSpace; } catch { return long.MaxValue; } }   // a network folder: unknown
  static volatile bool cancelled; static volatile TcpClient fetching;
  // Stops the transfer in progress (Status becomes "cancelled"); what arrived so far is deleted, a kept partial too
  public static void Cancel() { cancelled = true; var c = fetching; if (c != null) try { c.Close(); } catch {} }
  // Where a cut transfer of the offer with this signature is kept, and its file list (the sender's, as it came) beside it
  static string PartialDir(string root, string sig) { return Path.Combine(root, ".partial-" + Dg.Hex(SHA256.HashData(Encoding.UTF8.GetBytes(sig))).Substring(0, 16)); }
  // Bytes kept from a cut transfer of this offer, to resume from; 0 if none
  public static long Partial(string root, string sig) {
    string p = PartialDir(root, sig);
    try { return File.Exists(p + ".list") && Directory.Exists(p) ? Measure(new[] { p }, long.MaxValue) : 0; } catch { return 0; }
  }
  static void FetchRun(string host, int port, byte[] key, string id, string root, long limit, string ticket, string sig) {
    Directory.CreateDirectory(root);
    string stage = sig != null ? PartialDir(root, sig) : Path.Combine(root, ".incoming-" + Dg.Hex(Dg.Random(4))), listPath = stage + ".list"; var tops = new List<string>();
    if (sig != null) CleanPartials(root, stage, TimeSpan.FromDays(7));
    // what a cut transfer left: every file of its list that arrived whole, then where the first one that didn't stopped
    string saved = null; List<KeyValuePair<string, long>> had = null; int si = 0; long sn = 0;
    try { if (sig != null && Directory.Exists(stage) && File.Exists(listPath)) { saved = File.ReadAllText(listPath); had = ParseList(stage, saved, null); } } catch (IOException) { saved = null; }
    if (had != null) {
      long total = 0; foreach (var f in had) total += f.Value;
      Total = total;
      for (; si < had.Count; si++) { var fi = new FileInfo(had[si].Key); long n = fi.Exists ? fi.Length : 0; if (n != had[si].Value) { sn = n < had[si].Value ? n : 0; break; } Done += n; }
      Done += sn; From = Done;
    }
    bool resume = si > 0 || sn > 0, noRoom = false;
    try {
      using (var c = Open(host, port, ticket, 10000)) {
        fetching = c; if (cancelled) throw new IOException("cancelled");
        c.ReceiveTimeout = 60000; c.SendTimeout = 15000; var s = c.GetStream();
        byte[] nr = Dg.Random(16); s.Write(nr, 0, 16); byte[] ns = ReadN(s, 16);
        byte[] k = Dg.SessionKey(key, "files", Cat(nr, ns)); long rx = 0, tx = 0;
        string req = id;
        if (resume) {
          var full = new List<string>(); foreach (var f in had) full.Add(f.Key);
          req = "resume:" + id + "\t" + si + "\t" + sn + "\t" + PrefixHash(saved, full, si, sn);
          c.ReceiveTimeout = 120000;   // the sender hashes its files up to there before it answers
        }
        byte[] ib = Encoding.UTF8.GetBytes(req); WriteFrame(s, k, 'R', tx++, ib, 0, ib.Length);
        string man;   // the sender drops a request it cannot decrypt, so a closed connection here means another pairing key (or, resuming, a cut)
        try { man = Encoding.UTF8.GetString(ReadFrame(s, k, 'S', rx++, MaxList)); } catch (IOException) { if (cancelled || resume) throw; throw new Refused("the other PC refused: it is not paired with this one"); }
        c.ReceiveTimeout = 60000;
        if (!man.StartsWith("ok\n")) throw new Refused("the other PC no longer offers these files (copied something else?)");
        man = man.Substring(3);
        if (resume) {   // where the sender starts: where this PC asked, or from the beginning if what is here doesn't match its files
          int nl = man.IndexOf('\n'); var a = nl > 0 ? man.Substring(0, nl).Split('\t') : new string[0];
          if (a.Length != 3 || a[0] != "@" || !int.TryParse(a[1], out int ai) || !long.TryParse(a[2], out long an) || !((ai == si && an == sn) || (ai == 0 && an == 0))) throw new Refused("bad file list");
          man = man.Substring(nl + 1);
          if (ai == 0 && an == 0) resume = false;
          else if (man != saved) throw new Refused("bad file list");   // the hash covered the list: can't happen
        }
        if (!resume) { si = 0; sn = 0; Done = From = 0; Drop(stage); }
        var files = ParseList(stage, man, tops); long total = 0;
        foreach (var f in files) total += f.Value;
        Total = total;
        if (Total > limit) throw new Refused("the files are larger than the limit on the Copy files page");
        if (Total - Done > Free(root)) throw new Refused("this PC doesn't have enough free disk space for them");
        if (sig != null) File.WriteAllText(listPath, man);   // from here on a cut keeps what arrived
        for (int i = si; i < files.Count; i++) {
          var f = files[i]; long left = f.Value;
          FileStream o = null;
          Here(() => { Directory.CreateDirectory(Path.GetDirectoryName(f.Key)); o = new FileStream(f.Key, i == si && sn > 0 ? FileMode.OpenOrCreate : FileMode.Create, FileAccess.Write, FileShare.Read, 1); });   // no buffer: a full disk shows at the write
          using (o) {
            if (i == si && sn > 0) { o.SetLength(sn); o.Seek(sn, SeekOrigin.Begin); left -= sn; }
            while (left > 0) {
              if (cancelled) throw new IOException("cancelled");
              byte[] b = ReadFrame(s, k, 'S', rx++);
              if (b.Length == 0 || b.Length > left) throw new IOException("the transfer was cut short");
              Here(() => o.Write(b, 0, b.Length)); left -= b.Length; Done += b.Length;
            }
          }
        }
        if (ReadFrame(s, k, 'S', rx++).Length != 0) throw new Refused("bad end of transfer");
      }
      var done = new List<string>();
      foreach (var top in tops) { string src = Path.Combine(stage, top), dst = Unique(root, top); if (Directory.Exists(src)) Directory.Move(src, dst); else File.Move(src, dst); done.Add(dst); }
      Result = done.ToArray();
      CleanPartials(root, null, TimeSpan.Zero);   // a transfer completed: whatever older ones left goes
    } catch (Refused r) when (r.Full) { noRoom = true; throw; }
    finally {
      fetching = null;
      if (sig == null || noRoom || cancelled || Result != null || !File.Exists(listPath)) Drop(stage);   // else kept, to resume
    }
  }
  // The sender's file list ("D\t<path>", "F\t<size>\t<path>" lines): its files under stage, in order; folders created and
  // top-level names collected when tops is given
  static List<KeyValuePair<string, long>> ParseList(string stage, string man, List<string> tops) {
    var files = new List<KeyValuePair<string, long>>();
    foreach (var line in man.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)) {
      var a = line.Split('\t'); string rel = a[a.Length - 1];
      string full = SafePath(stage, rel); if (full == null) throw new Refused("unsafe file name: " + rel);
      string top = rel.Split('/')[0]; if (tops != null && !tops.Contains(top)) tops.Add(top);
      if (a[0] == "D" && a.Length == 2) { if (tops != null) Directory.CreateDirectory(full); }
      else if (a[0] == "F" && a.Length == 3 && long.TryParse(a[1], out long n)) { if (n < 0) throw new Refused("bad size"); files.Add(new KeyValuePair<string, long>(full, n)); }
      else throw new Refused("bad file list");
    }
    return files;
  }
  // SHA-256 (hex) of the file list and of the files' bytes before file i, offset n: what a resuming receiver already has
  static string PrefixHash(string man, List<string> paths, int i, long n) {
    using (var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256)) {
      h.AppendData(Encoding.UTF8.GetBytes(man)); var buf = new byte[1 << 20];
      for (int j = 0; j <= i && j < paths.Count && !(j == i && n == 0); j++) {
        long left = j < i ? long.MaxValue : n;
        using (var f = new FileStream(paths[j], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
          int r; while (left > 0 && (r = f.Read(buf, 0, (int)Math.Min(buf.Length, left))) > 0) { h.AppendData(buf, 0, r); left -= r; }
        }
      }
      return Dg.Hex(h.GetHashAndReset());
    }
  }
  // Partials of cut transfers: gone after a week without a try (keep: the one being resumed), or all with age zero
  static void CleanPartials(string root, string keep, TimeSpan age) {
    try {
      foreach (var e in Directory.GetFileSystemEntries(root, ".partial-*")) {
        string p = e.EndsWith(".list") ? e.Substring(0, e.Length - 5) : e;
        if (p == keep) continue;
        DateTime t = File.Exists(p + ".list") ? File.GetLastWriteTimeUtc(p + ".list") : Directory.Exists(p) ? Directory.GetLastWriteTimeUtc(p) : DateTime.MinValue;
        if (DateTime.UtcNow - t >= age) Drop(p);
      }
    } catch { }
  }
  static void Drop(string stage) {
    try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
    try { File.Delete(stage + ".list"); } catch { }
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
  const int MaxList = 32 << 20;   // the file list is one frame: a folder with thousands of files needs far more than a data frame
  internal static byte[] ReadFrame(Stream s, byte[] k, char dir, long seq, int max = 70000) {
    int n = BitConverter.ToInt32(ReadN(s, 4), 0);
    if (n < 0 || n > max) throw new IOException("bad frame");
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
