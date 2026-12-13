// DeskGlide's input helper. DeskGlideService (SYSTEM) starts it in the console session and talks to it over the two
// anonymous pipes it inherits as standard input and output: no named pipe or socket that another program could open. It
// injects only what the service sends, on whichever desktop has the input (the normal desktop, a UAC prompt, the lock or
// sign-in screen), and reports the monitors back. It never opens a network socket. It is DeskGlide.exe --helper, started
// from the service's own folder in Program Files.

namespace DeskGlide;

// Frames between the service and the helper: [type][payload length, 2 bytes LE][payload], int32 fields little-endian.
// Service -> helper: 'K' key (vk, sc, flags), 'M' mouse (x, y, data, flags; x and y in pixels when ABSOLUTE), 'L' lock.
// Helper -> service: 'D' monitors (left, top, right, bottom, dpi for each), 'G' a log line (UTF-8).
public static class HelperProto {
  public const int Max = 1024;
  public const int KeyFlags = 0x1 | 0x2 | 0x8;   // EXTENDEDKEY, KEYUP, SCANCODE
  // MOVE, the five buttons down/up, XDOWN/XUP, WHEEL, HWHEEL, VIRTUALDESK, ABSOLUTE
  public const int MouseFlags = 0x1 | 0x2 | 0x4 | 0x8 | 0x10 | 0x20 | 0x40 | 0x80 | 0x100 | 0x800 | 0x1000 | 0x4000 | 0x8000;
  public static byte[] Frame(byte type, byte[] payload) {
    if (payload.Length > Max) throw new ArgumentException("frame too long");
    var f = new byte[3 + payload.Length]; f[0] = type; f[1] = (byte)payload.Length; f[2] = (byte)(payload.Length >> 8);
    payload.CopyTo(f, 3); return f;
  }
  public static byte[] Ints(byte type, params int[] v) { return Frame(type, ToBytes(v)); }
  public static byte[] ToBytes(params int[] v) { var p = new byte[4 * v.Length]; for (int i = 0; i < v.Length; i++) BitConverter.GetBytes(v[i]).CopyTo(p, 4 * i); return p; }
  public static int[] ToInts(byte[] p) { var v = new int[p.Length / 4]; for (int i = 0; i < v.Length; i++) v[i] = BitConverter.ToInt32(p, 4 * i); return v; }
  // false at the end of the stream (the other side is gone); throws on a frame that is cut short or too long
  public static bool Read(Stream s, out byte type, out byte[] payload) {
    type = 0; payload = null;
    var h = new byte[3]; int got = Fill(s, h);
    if (got == 0) return false;
    if (got < 3) throw new IOException("frame cut short");
    int n = h[1] | h[2] << 8; if (n > Max) throw new IOException("frame too long");
    payload = new byte[n]; if (Fill(s, payload) < n) throw new IOException("frame cut short");
    type = h[0]; return true;
  }
  static int Fill(Stream s, byte[] b) { int o = 0; while (o < b.Length) { int r = s.Read(b, o, b.Length - o); if (r <= 0) break; o += r; } return o; }
  // What the helper accepts: a known type, the right size, only the flags DeskGlide Link uses
  public static bool Valid(byte type, byte[] p) {
    if (type == 'L') return p.Length == 0;
    if (p.Length != (type == 'K' ? 12 : type == 'M' ? 16 : -1)) return false;
    int[] v = ToInts(p);
    if (type == 'K') return v[0] >= 0 && v[0] <= 0xFF && v[1] >= 0 && v[1] <= 0xFF && (v[2] & ~KeyFlags) == 0;
    return (v[3] & ~MouseFlags) == 0;
  }
  public static Mon2[] Monitors(byte[] p) {   // a 'D' frame -> monitors, or null if it doesn't hold 1..16 real rectangles
    int[] v = ToInts(p); if (p.Length % 20 != 0 || v.Length / 5 < 1 || v.Length / 5 > 16) return null;
    var o = new Mon2[v.Length / 5];
    for (int i = 0; i < o.Length; i++) { o[i] = new Mon2 { L = v[5 * i], T = v[5 * i + 1], R = v[5 * i + 2], B = v[5 * i + 3], Dpi = v[5 * i + 4] }; if (o[i].R <= o[i].L || o[i].B <= o[i].T || o[i].Dpi < 48 || o[i].Dpi > 960) return null; }
    return o;
  }
}
