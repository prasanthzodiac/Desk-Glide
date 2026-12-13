namespace DeskGlide;

public static class LinkProto {
  public const byte Version = 2;   // 2: DeskGlide 5.1 (mouse history, addresses in heartbeats)
  public static readonly byte[] Empty = new byte[0];
  public static byte[] Seal(byte[] key, byte kind, byte[] nonce, byte[] body, int len, byte ver) {
    var p = new byte[12]; p[0] = (byte)'D'; p[1] = (byte)'L'; p[2] = ver; p[3] = kind; Buffer.BlockCopy(nonce, 0, p, 4, 8);
    byte[] e = Dg.Encrypt(key, p, body, 0, len), o = new byte[12 + e.Length];
    p.CopyTo(o, 0); e.CopyTo(o, 12); return o;
  }
  // The body, or null if it isn't a DeskGlide Link packet under this key (the header, version included, is authenticated)
  public static byte[] Open(byte[] key, byte[] p, int n, out int ver, out int kind, out byte[] nonce) {
    ver = -1; kind = -1; nonce = null;
    if (key == null || p == null || n < 12 + Dg.CryptoOverhead || n > p.Length || p[0] != 'D' || p[1] != 'L') return null;
    ver = p[2]; kind = p[3]; nonce = new byte[8]; Buffer.BlockCopy(p, 4, nonce, 0, 8);
    var h = new byte[12]; Buffer.BlockCopy(p, 0, h, 0, 12);
    return Dg.Decrypt(key, h, p, 12, n - 12);
  }
  public static string VersionText(int theirs, string peer) {
    return theirs > Version ? "DeskGlide on " + peer + " is newer. Update DeskGlide on this PC to share the keyboard and mouse."
                            : "DeskGlide on " + peer + " is older. Update DeskGlide on " + peer + " to share the keyboard and mouse.";
  }
}
