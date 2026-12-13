namespace DeskGlide;

// Relative movement (game mode): float deltas add up, whole pixels go out, the fraction stays for the next packet.
public class Coalescer {
  public double X, Y;
  public void Add(double dx, double dy) { X += dx; Y += dy; }
  public bool Take(out int dx, out int dy) { dx = (int)X; dy = (int)Y; X -= dx; Y -= dy; return dx != 0 || dy != 0; }
}
