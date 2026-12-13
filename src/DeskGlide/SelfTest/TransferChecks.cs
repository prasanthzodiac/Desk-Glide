using System.Linq;
using System.Text.RegularExpressions;

namespace DeskGlide;

// Pairing and encryption; files and clipboard over loopback TCP on a test port
public static partial class SelfTest {
  static void CryptoChecks() {
    string code = Dg.NewCode(); Check(Regex.IsMatch(code, "^[A-Z2-9]{4}-[A-Z2-9]{4}$", RegexOptions.IgnoreCase), "code format " + code);
    byte[] k = Pk, k2 = K2;
    Check(k.Length == 32 && B64(k) == B64(Dg.DeriveKey("ABCDEFGH")), "key ignores case and dashes");
    Check(B64(k) != B64(k2), "different codes, different keys");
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
  }
}
