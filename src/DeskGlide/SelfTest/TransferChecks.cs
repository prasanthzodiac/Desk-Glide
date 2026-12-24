using System.Linq;
using System.Text.RegularExpressions;

namespace DeskGlide;

// Pairing and encryption; files and clipboard over loopback TCP on a test port
public static partial class SelfTest {
  static void CryptoChecks() {
    string code = Dg.NewCode(); Check(Regex.IsMatch(code, "^[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}$", RegexOptions.IgnoreCase), "code format " + code);
    byte[] k = Pk, k2 = K2;
    Check(Dg.CodeOk(code) && Dg.CodeOk("abcd-efgh") && !Dg.CodeOk("ABCD-EFGH-JK") && !Dg.CodeOk(""), "codes of 12, or 8 from an older DeskGlide");
    Check(k.Length == 32 && B64(k) == B64(Dg.DeriveKey("ABCDEFGH")), "key ignores case and dashes");
    Check(B64(k) != B64(k2), "different codes, different keys");
    byte[] ec = Dg.SealCtl(k, "{\"fo\":\"secret.txt\"}", true), sc = Dg.SealCtl(k, "{}", false);
    Check(Dg.OpenCtl(k, ec) == "{\"fo\":\"secret.txt\"}" && Dg.OpenCtl(k, sc) == "{}" && !Encoding.UTF8.GetString(ec).Contains("secret"), "control messages: encrypted and signed-only ones read, names hidden");
    ec[ec.Length - 1] ^= 1; Check(Dg.OpenCtl(k, ec) == null && Dg.OpenCtl(Dg.DeriveKey("ZZZZZZZZ"), sc) == null && Dg.OpenCtl(k, new byte[4]) == null && Dg.OpenCtl(k, Encoding.ASCII.GetBytes("DGE1")) == null, "control messages: tampered, other key, garbage refused");
    string p = Dg.Seal(k, "{\"n\":\"x\",\"t\":1}");
    Check(Dg.Open(k, p) == "{\"n\":\"x\",\"t\":1}", "control message round trip");
    Check(Dg.Open(k2, p) == null, "control message with wrong key accepted");
    Check(Dg.Open(k, p.Replace("\"t\":1", "\"t\":2")) == null, "tampered control message accepted");
    Check(Dg.Open(k, "garbage") == null, "garbage accepted");

    // AES-CBC + HMAC round trip, and anything changed or the wrong key is refused
    byte[] sk = Dg.SessionKey(k2, "audio", Seq(1, 16)), ad = { 7, 7 };
    Check(sk.Length == 32 && H(sk) != H(Dg.SessionKey(k2, "audio", Seq(2, 16))) && H(sk) != H(Dg.SessionKey(k2, "files", Seq(1, 16))), "session keys differ per nonce and purpose");
    byte[] plain = Encoding.UTF8.GetBytes("hello, other PC"), e1 = Dg.Encrypt(sk, ad, plain, 0, plain.Length), e2 = Dg.Encrypt(sk, ad, plain, 0, plain.Length);
    Check(Dg.Decrypt(sk, ad, e1, 0, e1.Length) is { } dd && Encoding.UTF8.GetString(dd) == "hello, other PC" && e1.Length == 16 + 16 + 16, "encrypt/decrypt round trip");
    Check(H(e1) != H(e2) && !Encoding.ASCII.GetString(e1).Contains("hello"), "random IV, no plain text");
    foreach (int i in new[] { 0, 20, e1.Length - 1 }) { var t = (byte[])e1.Clone(); t[i] ^= 1; Check(Dg.Decrypt(sk, ad, t, 0, t.Length) == null, "tampered byte " + i + " accepted"); }
    Check(Dg.Decrypt(sk, new byte[] { 7, 8 }, e1, 0, e1.Length) == null && Dg.Decrypt(Pk, ad, e1, 0, e1.Length) == null && Dg.Decrypt(sk, ad, e1, 0, 40) == null, "other sequence, wrong key or cut short accepted");
    byte[] big = Big(), eb = Dg.Encrypt(sk, null, big, 5, 65536);
    Check(H(Dg.Decrypt(sk, null, eb, 0, eb.Length)) == H(big[5..65541]), "large block with offset");
  }

  // files: safe names, and a real encrypted transfer over loopback TCP; then text and pictures on the same port
  static void TransferChecks() {
    byte[] pk = Pk, k2 = K2, big = Big();
    string root = Path.Combine(Tmp, "files");
    Check(Files.SafePath(root, "dir/sub/a.txt") == Path.Combine(root, @"dir\sub\a.txt"), "safe path");
    foreach (string bad in new[] { "../x", "a/../../x", "/x", "C:/x", @"a\b", "a//b", "con:", "a/./b", "", "x.", "a/b " }) Check(Files.SafePath(root, bad) == null, "unsafe path accepted: '" + bad + "'");
    string src = Path.Combine(root, "src"), dst = Path.Combine(root, "dst");
    Directory.CreateDirectory(Path.Combine(src, @"Photos\2026\empty")); Directory.CreateDirectory(dst);
    File.WriteAllBytes(Path.Combine(src, "report.pdf"), big);
    File.WriteAllText(Path.Combine(src, @"Photos\2026\a.txt"), "one\r\n"); File.WriteAllText(Path.Combine(src, @"Photos\b.txt"), "two\r\n"); File.WriteAllText(Path.Combine(dst, "report.pdf"), "already here\r\n");
    Check(Files.Unique(dst, "report.pdf") == Path.Combine(dst, "report (2).pdf") && Files.Unique(dst, "new.txt") == Path.Combine(dst, "new.txt"), "unique names");
    string[] offer = { Path.Combine(src, "report.pdf"), Path.Combine(src, "Photos") };
    Check(Files.Measure(offer, 1L << 30) == 70000 + 5 + 5 && Files.Measure(new[] { offer[1] }, 5) == -1, "measure, limit");
    int fport = 47000 + Pid % 1000;
    bool Listening(int port) { return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port); }
    Check(!Listening(fport), "file test port " + fport + " is free");   // Files.Serve's thread would die on a taken port
    Files.Key = pk; Files.Serve(fport); Files.Offer(offer);
    Check(Until(() => Listening(fport)), "file server listening on test port " + fport);
    int Leftovers() { return Directory.GetFileSystemEntries(dst, ".incoming*").Length; }
    string Pull(byte[] key, string id, long limit) { Files.Fetch("127.0.0.1", fport, key, id, dst, limit); Until(() => Files.Status != "busy", 15000); return Files.Status; }
    Check(M(Pull(k2, Files.OfferId, 1L << 30), "not paired"), "transfer with the wrong key not refused");
    Check(M(Pull(pk, "other-id", 1L << 30), "no longer offers"), "transfer of an old offer not refused");
    Check(M(Pull(pk, Files.OfferId, 100), "larger than the limit"), "receiver limit not applied");
    Files.Fetch("127.0.0.1", fport, pk, Files.OfferId, dst, 1L << 30); Files.Cancel(); Until(() => Files.Status != "busy", 15000);
    Check(Files.Status == "cancelled" && Leftovers() == 0 && !Directory.Exists(Path.Combine(dst, "Photos")), "cancelled transfer: " + Files.Status + ", nothing left behind");
    string st = Pull(pk, Files.OfferId, 1L << 30); var got = Files.Result ?? new string[0];
    Check(st == "ok" && got.Length == 2 && got[0] == Path.Combine(dst, "report (2).pdf") && got[1] == Path.Combine(dst, "Photos"), "transfer: " + st + " " + string.Join(",", got));
    Check(H(File.ReadAllBytes(Path.Combine(dst, "report (2).pdf"))) == H(big) && File.ReadAllText(Path.Combine(dst, @"Photos\2026\a.txt")) == "one\r\n" && Directory.Exists(Path.Combine(dst, @"Photos\2026\empty")) && Leftovers() == 0, "transfer: contents, empty folder, no leftovers");

    // a folder with thousands of files (its list is far over one data frame), two items of the same name, a file still being written
    string many = Path.Combine(src, "Many"); Directory.CreateDirectory(many); for (int i = 0; i < 3000; i++) File.WriteAllText(Path.Combine(many, "a file with a fairly long name " + i + ".txt"), "");
    Files.Offer(new[] { many }); st = Pull(pk, Files.OfferId, 1L << 30);
    Check(st == "ok" && Directory.GetFiles(Path.Combine(dst, "Many")).Length == 3000, "transfer: a folder with 3000 files: " + st);
    foreach (string d in new[] { "One", "Two" }) { Directory.CreateDirectory(Path.Combine(src, d, "Same")); File.WriteAllText(Path.Combine(src, d, "note.txt"), d); File.WriteAllText(Path.Combine(src, d, "Same", "in.txt"), d); }
    Files.Offer(new[] { Path.Combine(src, @"One\note.txt"), Path.Combine(src, @"Two\note.txt"), Path.Combine(src, @"One\Same"), Path.Combine(src, @"Two\Same") }); st = Pull(pk, Files.OfferId, 1L << 30); got = Files.Result ?? new string[0];
    Check(st == "ok" && got.Length == 4 && File.ReadAllText(got[0]) == "One" && File.ReadAllText(got[1]) == "Two" && File.ReadAllText(Path.Combine(got[2], "in.txt")) == "One" && File.ReadAllText(Path.Combine(got[3], "in.txt")) == "Two", "transfer: items of the same name all arrive: " + st + " " + string.Join(",", got));
    string log = Path.Combine(src, "log.txt"); File.WriteAllBytes(log, new byte[30 << 20]); bool stop = false;
    var wr = new Thread(() => { using var f = new FileStream(log, FileMode.Append, FileAccess.Write, FileShare.ReadWrite); while (!stop) { f.Write(big, 0, 5000); f.Flush(); } }); wr.Start();
    Files.Offer(new[] { log, Path.Combine(src, @"Photos\b.txt") }); st = Pull(pk, Files.OfferId, 1L << 30); stop = true; wr.Join(); got = Files.Result ?? new string[0];
    Check(st == "ok" && got.Length == 2 && new FileInfo(got[0]).Length >= 30 << 20 && File.ReadAllText(got[1]) == "two\r\n", "transfer: a file that grows meanwhile arrives as it was listed: " + st);
    // more connections than the server takes at once: the rest are closed, and it still serves afterwards
    var idle = new List<TcpClient>(); for (int i = 0; i < 40; i++) try { idle.Add(new TcpClient("127.0.0.1", fport)); } catch { }
    Check(Until(() => idle.Count(c => c.Client.Poll(0, SelectMode.SelectRead)) >= 20), "file server: idle connections over the limit are closed");
    foreach (var c in idle) c.Close(); Thread.Sleep(300);
    Files.Offer(offer); st = Pull(pk, Files.OfferId, 1L << 30); Check(st == "ok", "file server: works again after them: " + st);

    // clipboard (text and pictures, DeskGlide Link): its own request on the file port, chunked, capped, gone when replaced
    byte[] txt = Encoding.UTF8.GetBytes("Grüße " + new string('x', 100000)); Check(Clip.Offer("text", txt), "clip offer");
    string PullClip(byte[] key, string id) { Clip.Fetch("127.0.0.1", fport, key, id); Until(() => Clip.Status != "busy", 10000); return Clip.Status; }
    Check(PullClip(pk, Clip.OfferId) == "ok" && Clip.ResultKind == "text" && H(Clip.Result) == H(txt), "clip transfer");
    Check(PullClip(pk, "old") == "error: gone" && M(PullClip(k2, Clip.OfferId), "^error"), "clip: old offer or wrong key refused");
    // the other PC's firewall blocks connections in (a company laptop): it connects out to here with the ticket this PC sent
    var tl = new TcpListener(IPAddress.Loopback, 0); tl.Start(); int closed = ((IPEndPoint)tl.LocalEndpoint).Port; tl.Stop();   // nothing listens: the blocked way in
    string tk = Files.NewTicket(); Clip.Fetch("127.0.0.1", closed, pk, Clip.OfferId, tk); Files.Reverse("127.0.0.1", fport, tk);
    Until(() => Clip.Status != "busy", 10000);
    Check(Clip.Status == "ok" && H(Clip.Result) == H(txt), "clip: the other PC connects out when it can't be reached: " + Clip.Status);
    tk = Files.NewTicket(); Files.Fetch("127.0.0.1", closed, pk, Files.OfferId, dst, 1L << 30, tk); Files.Reverse("127.0.0.1", fport, tk);
    Until(() => Files.Status != "busy", 15000);
    Check(Files.Status == "ok" && (Files.Result?.Length ?? 0) == 2, "files: the other PC connects out when it can't be reached: " + Files.Status);
    var t0 = Stopwatch.StartNew(); Clip.Fetch("127.0.0.1", closed, pk, Clip.OfferId); Until(() => Clip.Status != "busy", 10000);
    Check(M(Clip.Status, "didn't answer") && t0.Elapsed.TotalSeconds < 3, "clip: no way through fails fast: " + Clip.Status);
    Check(Leftovers() == 0, "reverse transfer: no leftovers");
    Check(!Clip.Offer("png", new byte[Clip.Max + 1]) && Clip.OfferId == "", "clip: over the cap not offered");
    ResumeChecks(fport);
    Files.Offer(null);

    // the other PC's log (DeskGlide 6, "log:"): the logs' tails and the settings, never the keys; "gone" without it, as 5.x answers
    string Err(Func<byte[]> f) { try { f(); return "ok"; } catch (Exception e) { return e.Message; } }
    string lk = "";
    Files.LogProvider = null; Check(Err(() => Clip.Get("127.0.0.1", fport, pk, "log:", null, out lk)) == "gone", "log: a PC that doesn't send it answers gone");
    var lc = new AppCore(new AppOptions { ConfigDir = Path.Combine(Tmp, "logpc"), Name = "PC-B" }, null) { C = new Config { Peer = "PC-A", Key = B64(pk), AdminKey = "c3ZjLWtleS1zZWNyZXQ=" } };
    Directory.CreateDirectory(lc.O.ConfigDir);
    File.WriteAllText(lc.LogPath, string.Concat(Enumerable.Repeat("filler line of the current log\r\n", 20000)) + "leaked " + B64(pk) + "\r\nnewest line\r\n");
    File.WriteAllText(lc.OldLogPath, "line from the previous start\r\n");
    Files.LogProvider = lc.LogForPeer;
    string lt = Encoding.UTF8.GetString(Clip.Get("127.0.0.1", fport, pk, "log:", null, out lk));
    Check(lk == "log" && lt.Contains("newest line") && lt.Contains("line from the previous start") && lt.Contains("\"peer\":\"PC-A\"") && lt.Contains("left out"), "log: current (its tail) and previous log, settings");
    Check(!lt.Contains(B64(pk)) && !lt.Contains("c3ZjLWtleS1zZWNyZXQ=") && lt.Contains("leaked [key]") && lt.Length < 600 << 10, "log: no key material, capped");
    Check(M(Err(() => Clip.Get("127.0.0.1", fport, k2, "log:", null, out lk)), "^the connection closed|not paired"), "log: refused without the pairing key");
    tk = Files.NewTicket(); Files.Reverse("127.0.0.1", fport, tk);
    Check(Err(() => Clip.Get("127.0.0.1", closed, pk, "log:", tk, out lk)) == "ok", "log: the other PC connects out when it can't be reached");
    Files.LogProvider = null;
    // the cover of what plays here, for the other PC's control center
    byte[] pic = Seq(1, 200); Check(Err(() => Clip.Get("127.0.0.1", fport, pk, "art:abc", null, out lk)) == "gone", "cover: none here");
    Files.ArtProvider = id => id == "abc" ? pic : null;
    Check(Clip.Get("127.0.0.1", fport, pk, "art:abc", null, out lk).AsSpan().SequenceEqual(pic) && lk == "art", "cover: arrives whole");
    Check(Err(() => Clip.Get("127.0.0.1", fport, pk, "art:other", null, out lk)) == "gone", "cover: only the one that plays");
    Check(M(Err(() => Clip.Get("127.0.0.1", fport, k2, "art:abc", null, out lk)), "^the connection closed|not paired"), "cover: refused without the pairing key");
    Files.ArtProvider = null;
  }

  // resumable transfers (DeskGlide 6, 'resume' in cx): a relay in front of the file server cuts the connection after some
  // bytes, as a dropped hotspot does, and counts what it passed on, so a resume shows it sent only the rest
  static void ResumeChecks(int fport) {
    Check(Rules.Caps.Contains("resume"), "resume announced in cx");
    string src = Path.Combine(Tmp, "rsrc"), dst = Path.Combine(Tmp, "rdst");
    Directory.CreateDirectory(Path.Combine(src, "Set")); Directory.CreateDirectory(dst);
    const int MB = 1 << 20;
    byte[] Rnd(int n, int seed) { var b = new byte[n]; new Random(seed).NextBytes(b); return b; }
    string f1 = Path.Combine(src, "big1.bin"), f2 = Path.Combine(src, @"Set\big2.bin"), f3 = Path.Combine(src, @"Set\small.txt");
    File.WriteAllBytes(f1, Rnd(4 * MB, 2)); File.WriteAllBytes(f2, Rnd(4 * MB, 3)); File.WriteAllText(f3, "small\r\n");
    string[] offer = { f1, Path.Combine(src, "Set") }; long size = 8 * MB + 7;
    Files.Offer(offer);
    string sig = "test|" + size;   // the app passes Rules.OfferSig of the offer
    long relayed = 0;
    int Relay(long cut) {
      var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int port = ((IPEndPoint)l.LocalEndpoint).Port; relayed = 0;
      new Thread(() => {
        try {
          using var a = l.AcceptTcpClient(); l.Stop(); using var b = new TcpClient("127.0.0.1", fport);
          new Thread(() => { try { a.GetStream().CopyTo(b.GetStream()); } catch { } }) { IsBackground = true }.Start();
          var buf = new byte[65536]; var bs = b.GetStream(); var s = a.GetStream(); int n;
          while ((n = bs.Read(buf, 0, (int)Math.Min(buf.Length, cut - relayed))) > 0) { s.Write(buf, 0, n); relayed += n; }
        } catch { }
      }) { IsBackground = true }.Start();
      return port;
    }
    string Pull(int port, string sg) { Files.Fetch("127.0.0.1", port, Pk, Files.OfferId, dst, 1L << 30, null, sg); Until(() => Files.Status != "busy", 15000); return Files.Status; }
    int Partials() { return Directory.GetFileSystemEntries(dst, ".partial-*").Length; }
    int Incoming() { return Directory.GetFileSystemEntries(dst, ".incoming*").Length; }
    string HF(string f) { return File.Exists(f) ? H(SHA256.HashData(File.ReadAllBytes(f))) : "missing"; }
    bool Same() { return HF(Path.Combine(dst, "big1.bin")) == HF(f1) && HF(Path.Combine(dst, @"Set\big2.bin")) == HF(f2) && HF(Path.Combine(dst, @"Set\small.txt")) == HF(f3); }
    void Clear() { File.Delete(Path.Combine(dst, "big1.bin")); if (Directory.Exists(Path.Combine(dst, "Set"))) Directory.Delete(Path.Combine(dst, "Set"), true); }

    // a 5.x peer: the plain request still works, and a cut transfer leaves nothing behind, as before
    string st = Pull(fport, null);
    Check(st == "ok" && Same() && Files.From == 0 && Incoming() == 0 && Partials() == 0, "resume: plain (5.x) request still works: " + st);
    Clear(); st = Pull(Relay(3 * MB), null);
    Check(M(st, "^error") && Files.Cut && Incoming() == 0 && Partials() == 0, "resume: without it, a cut transfer leaves nothing: " + st);

    // cut in the second file; a week-old partial goes, a recent one of other files stays until a transfer completes
    string old = Path.Combine(dst, ".partial-0000000000000000"), other = Path.Combine(dst, ".partial-1111111111111111");
    foreach (var p in new[] { old, other }) { Directory.CreateDirectory(p); File.WriteAllText(p + ".list", "F\t1\tx\n"); }
    File.SetLastWriteTimeUtc(old + ".list", DateTime.UtcNow.AddDays(-8));
    st = Pull(Relay(6 * MB), sig); long have = Files.Partial(dst, sig);
    Check(M(st, "^error") && Files.Cut && have > 4 * MB && have < 6 * MB && Incoming() == 0 && Partials() == 4, "resume: a cut transfer keeps what arrived: " + st + ", " + have + " bytes");
    Check(!Directory.Exists(old) && !File.Exists(old + ".list") && Directory.Exists(other), "resume: week-old partial cleaned up, recent one kept");
    st = Pull(Relay(long.MaxValue), sig); long sent = relayed;
    Check(st == "ok" && Same(), "resume: resumed transfer ends with identical files: " + st);
    Check(Files.From == have && Files.Done == size && Files.Total == size && sent < size - have + 256 * 1024 && sent > size - have, "resume: only the rest was sent (" + sent + " of " + size + " bytes), progress counts what was here");
    Check(Partials() == 0 && Incoming() == 0, "resume: partials gone once a transfer completed");

    // a file changed between the tries: a changed write time is another signature (another partial); one that kept its
    // size and write time fails the hash, and everything is sent again
    Clear(); st = Pull(Relay(3 * MB), sig);
    Check(M(st, "^error") && Files.Partial(dst, sig) > 2 * MB, "resume: cut in the first file: " + st);
    long n0; long b0 = Files.Measure(offer, long.MaxValue, out n0); string s0 = Rules.OfferSig(Rules.FileOffer("a", offer, b0, n0));
    var w = File.GetLastWriteTimeUtc(f1); var ch = File.ReadAllBytes(f1); ch[100] ^= 1; File.WriteAllBytes(f1, ch);
    long n1; long b1 = Files.Measure(offer, long.MaxValue, out n1);
    Check(Rules.OfferSig(Rules.FileOffer("b", offer, b1, n1)) != s0, "resume: an edited file is another offer signature");
    File.SetLastWriteTimeUtc(f1, w);   // kept its write time: same signature, so only the hash can tell
    st = Pull(Relay(long.MaxValue), sig); sent = relayed;
    Check(st == "ok" && Same() && Files.From == 0 && sent >= size, "resume: a changed file is fetched again in full: " + st + ", " + sent + " bytes");

    // cancel deletes the partial too
    Clear(); Pull(Relay(3 * MB), sig);
    Check(Partials() == 2, "resume: partial kept before cancel");
    Files.Fetch("127.0.0.1", fport, Pk, Files.OfferId, dst, 1L << 30, null, sig); Files.Cancel(); Until(() => Files.Status != "busy", 15000);
    Check(Files.Status == "cancelled" && Partials() == 0 && Incoming() == 0, "resume: cancel deletes the partial: " + Files.Status);
  }
}
