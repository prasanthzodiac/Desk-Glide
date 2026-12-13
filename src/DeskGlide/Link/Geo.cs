namespace DeskGlide;

// Screen geometry: where the pointer leaves one PC and enters the other. Edges are 'l', 'r', 'u', 'd'.
public static class Geo {
  public static int Find(Mon[] ms, int x, int y) { for (int i = 0; i < ms.Length; i++) if (ms[i].Has(x, y)) return i; return -1; }
  public static int F(double v) { return (int)Math.Floor(v); }
  public static char Opp(char d) { return d == 'l' ? 'r' : d == 'r' ? 'l' : d == 'u' ? 'd' : 'u'; }
  static bool Side(char d) { return d == 'l' || d == 'r'; }   // a left or right edge: positions along it are y
  static void Span(Mon[] ms, bool side, out int a, out int b) {   // the whole desktop along such an edge: [a, b)
    a = int.MaxValue; b = int.MinValue;
    foreach (var m in ms) { a = Math.Min(a, side ? m.T : m.L); b = Math.Max(b, side ? m.B : m.R); }
  }
  public static void Bounds(Mon[] ms, out int x, out int y, out int w, out int h) {
    int l = int.MaxValue, t = int.MaxValue, r = int.MinValue, b = int.MinValue;
    foreach (var m in ms) { l = Math.Min(l, m.L); t = Math.Min(t, m.T); r = Math.Max(r, m.R); b = Math.Max(b, m.B); }
    x = l; y = t; w = r - l; h = b - t;
  }
  // Where along this PC's 'dir' edge the pointer leaves (0..1 over the whole desktop), or -1: it isn't pushing out through
  // an outer edge (another monitor is there), or it is in a corner's dead zone.
  public static double Leave(Mon[] ms, int x, int y, double dx, double dy, char dir, int dead) {
    int i = Find(ms, x, y); if (i < 0) return -1;
    Mon m = ms[i];
    bool o = dir == 'r' ? dx > 0 && x >= m.R - 1 && Find(ms, m.R, y) < 0
           : dir == 'l' ? dx < 0 && x <= m.L && Find(ms, m.L - 1, y) < 0
           : dir == 'd' ? dy > 0 && y >= m.B - 1 && Find(ms, x, m.B) < 0
           : dir == 'u' && dy < 0 && y <= m.T && Find(ms, x, m.T - 1) < 0;
    if (!o) return -1;
    bool s = Side(dir); int at = s ? y : x, lo = s ? m.T : m.L, hi = s ? m.B : m.R;
    if (at < lo + dead || at >= hi - dead) return -1;
    int a, b; Span(ms, s, out a, out b);
    return (at - a + 0.5) / (b - a);
  }
  // The strip where a file drag is caught before it crosses (App/Drag.cs): along this PC's 'dir' edge of the monitor under
  // the pointer, width pixels deep, without the corners' dead zones; only when that edge is an outer one there (Link crosses
  // it) and the pointer is within near pixels of it
  public static bool Catch(Mon[] ms, int x, int y, char dir, int near, int width, int dead, out Mon zone) {
    zone = default; int i = Find(ms, x, y); if (i < 0) return false;
    Mon m = ms[i];
    bool outer = dir == 'r' ? Find(ms, m.R, y) < 0 : dir == 'l' ? Find(ms, m.L - 1, y) < 0 : dir == 'd' ? Find(ms, x, m.B) < 0 : Find(ms, x, m.T - 1) < 0;
    int dist = dir == 'r' ? m.R - 1 - x : dir == 'l' ? x - m.L : dir == 'd' ? m.B - 1 - y : y - m.T;
    bool s = Side(dir); int at = s ? y : x, lo = (s ? m.T : m.L) + dead, hi = (s ? m.B : m.R) - dead;
    if (!outer || dist > near || at < lo || at >= hi) return false;
    zone = dir == 'r' ? new Mon(m.R - width, lo, m.R, hi, m.Dpi) : dir == 'l' ? new Mon(m.L, lo, m.L + width, hi, m.Dpi)
         : dir == 'd' ? new Mon(lo, m.B - width, hi, m.B, m.Dpi) : new Mon(lo, m.T, hi, m.T + width, m.Dpi);
    return true;
  }
  // Where the pointer enters through this PC's 'side' edge at f (0..1): on the outermost monitor there, at the same relative
  // position, so a pointer leaving halfway down one PC's screens enters halfway down the other's.
  public static void Entry(Mon[] ms, char side, double f, out int x, out int y) {
    bool s = Side(side); int a, b; Span(ms, s, out a, out b);
    int at = Math.Max(a, Math.Min(b - 1, a + F(f * (b - a)))), best = 0; long bMiss = long.MaxValue, bOut = long.MaxValue;
    for (int i = 0; i < ms.Length; i++) {
      Mon m = ms[i]; int lo = s ? m.T : m.L, hi = s ? m.B : m.R;
      long miss = at < lo ? lo - at : at >= hi ? at - hi + 1 : 0, outer = side == 'l' ? m.L : side == 'r' ? -m.R : side == 'u' ? m.T : -m.B;
      if (miss < bMiss || (miss == bMiss && outer < bOut)) { bMiss = miss; bOut = outer; best = i; }
    }
    Mon w = ms[best];
    if (s) { x = side == 'l' ? w.L : w.R - 1; y = Math.Max(w.T, Math.Min(w.B - 1, at)); }
    else { y = side == 'u' ? w.T : w.B - 1; x = Math.Max(w.L, Math.Min(w.R - 1, at)); }
  }
  // Moves the pointer (x, y) by (dx, dy) over the monitors ms; off every monitor it stays on its own, clamped.
  // Returns where along the 'back' edge it leaves (see Leave), or -1. back '\0' = never leaves.
  public static double Move(Mon[] ms, ref double x, ref double y, double dx, double dy, char back, int dead) {
    if (ms.Length == 0) return -1;
    double nx = x + dx, ny = y + dy;
    if (Find(ms, F(nx), F(ny)) >= 0) { x = nx; y = ny; return -1; }
    int i = Find(ms, F(x), F(y)); Mon m = ms[i < 0 ? 0 : i];
    x = Math.Max(m.L, Math.Min(m.R - 1, nx)); y = Math.Max(m.T, Math.Min(m.B - 1, ny));
    return back == '\0' ? -1 : Leave(ms, F(x), F(y), dx, dy, back, dead);
  }
  public static int DpiAt(Mon[] ms, double x, double y) { int i = Find(ms, F(x), F(y)); return i < 0 ? 96 : ms[i].Dpi; }
  // Mouse counts on the sender -> pixels on the receiver: the user's speed times the receiver's DPI over the sender's
  public static double Scale(int speedPct, int dpiFrom, int dpiTo) { return speedPct / 100.0 * (dpiTo > 0 ? dpiTo : 96) / (dpiFrom > 0 ? dpiFrom : 96); }
  // A pixel -> SendInput's 0..65535 across the virtual desktop (MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK). Windows takes
  // pixel = n * size / 65536; aiming at the pixel's centre lands on it whether Windows truncates or rounds (the old
  // round(v * 65535 / (size - 1)) landed one pixel short in places).
  public static int Norm(int v, int origin, int size) { return size <= 1 ? 0 : (int)Math.Min(65535, ((long)(v - origin) * 65536 + 32768) / size); }
  // A point -> the nearest point on a monitor, so every edge row (the taskbar's too) is reachable and nothing lands off-screen
  public static void Clamp(Mon[] ms, ref int x, ref int y) {
    if (ms.Length == 0 || Find(ms, x, y) >= 0) return;
    long best = long.MaxValue; int bx = x, by = y;
    foreach (var m in ms) {
      int cx = Math.Max(m.L, Math.Min(m.R - 1, x)), cy = Math.Max(m.T, Math.Min(m.B - 1, y));
      long d = (long)(cx - x) * (cx - x) + (long)(cy - y) * (cy - y);
      if (d < best) { best = d; bx = cx; by = cy; }
    }
    x = bx; y = by;
  }
}
