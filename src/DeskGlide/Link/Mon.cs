namespace DeskGlide;

public struct Mon {   // a monitor in physical pixels; R and B exclusive
  public int L, T, R, B, Dpi;
  public Mon(int l, int t, int r, int b, int dpi) { L = l; T = t; R = r; B = b; Dpi = dpi > 0 ? dpi : 96; }
  public bool Has(int x, int y) { return x >= L && x < R && y >= T && y < B; }
}
