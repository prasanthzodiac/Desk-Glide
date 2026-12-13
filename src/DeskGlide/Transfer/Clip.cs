namespace DeskGlide;

// Text and pictures for the other PC (with DeskGlide Link; Synergy did this before). The PC where they were copied serves
// them on the file port; the other PC pulls them when the mouse arrives: its own channel, off the input path, in chunks,
// capped, with timeouts.
public static class Clip {
  public const int Max = 32 << 20;
  public static volatile string OfferId = ""; static string kind; static byte[] data;
  public static bool Offer(string k, byte[] d) {
    if (d != null && d.Length > Max) d = null;
    kind = k; data = d; OfferId = d == null ? "" : Dg.Hex(Dg.Random(8)); return d != null;
  }
  internal static void Serve(Stream s, byte[] k, string id, ref long tx) {
    byte[] d = data; string kd = kind;
    if (d == null || id != OfferId) { var g = Encoding.UTF8.GetBytes("gone"); Files.WriteFrame(s, k, 'S', tx++, g, 0, g.Length); return; }
    var h = Encoding.UTF8.GetBytes("ok\n" + kd + "\n" + d.Length); Files.WriteFrame(s, k, 'S', tx++, h, 0, h.Length);
    for (int o = 0; o < d.Length; o += 65536) Files.WriteFrame(s, k, 'S', tx++, d, o, Math.Min(65536, d.Length - o));
    Files.WriteFrame(s, k, 'S', tx++, d, 0, 0);
  }
  public static volatile string Status = "";   // "" idle, "busy", "ok", or "error: ..."
  public static string ResultKind; public static byte[] Result;
  public static void Fetch(string host, int port, byte[] key, string id) { Fetch(host, port, key, id, null); }
  public static void Fetch(string host, int port, byte[] key, string id, string ticket) {   // ticket: as Files.Fetch
    Status = "busy"; Result = null;
    var t = new Thread(() => { try { FetchRun(host, port, key, id, ticket); Status = "ok"; } catch (Exception e) { Status = "error: " + e.Message; } });
    t.IsBackground = true; t.Start();
  }
  static void FetchRun(string host, int port, byte[] key, string id, string ticket) {
    using (var c = Files.Open(host, port, ticket, 5000)) {
      c.ReceiveTimeout = 15000; c.SendTimeout = 15000; var s = c.GetStream();
      byte[] nr = Dg.Random(16); s.Write(nr, 0, 16); byte[] ns = Files.ReadN(s, 16);
      byte[] k = Dg.SessionKey(key, "files", Files.Cat(nr, ns)); long rx = 0;
      byte[] ib = Encoding.UTF8.GetBytes("clip:" + id); Files.WriteFrame(s, k, 'R', 0, ib, 0, ib.Length);
      string[] h = Encoding.UTF8.GetString(Files.ReadFrame(s, k, 'S', rx++)).Split('\n');
      if (h[0] != "ok" || h.Length != 3) throw new IOException("gone");
      int n = int.Parse(h[2]); if (n < 0 || n > Max) throw new IOException("too large");
      var o = new byte[n]; int got = 0;
      while (true) {
        byte[] b = Files.ReadFrame(s, k, 'S', rx++); if (b.Length == 0) break;
        if (got + b.Length > n) throw new IOException("bad length");
        Buffer.BlockCopy(b, 0, o, got, b.Length); got += b.Length;
      }
      if (got != n) throw new IOException("cut short");
      ResultKind = h[1]; Result = o;
    }
  }
}
