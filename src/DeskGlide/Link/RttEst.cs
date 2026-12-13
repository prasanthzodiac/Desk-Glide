namespace DeskGlide;

// Round trip (ms): smoothed, its variation (shown as jitter) and the resend timeout SRTT + 4 * RTTVAR, 10..200 ms (RFC 6298)
public class RttEst {
  public double Srtt = -1, Var;
  public void Add(double r) {
    if (Srtt < 0) { Srtt = r; Var = r / 2; return; }
    Var = 0.75 * Var + 0.25 * Math.Abs(Srtt - r); Srtt = 0.875 * Srtt + 0.125 * r;
  }
  public int Rto { get { return Srtt < 0 ? 50 : (int)Math.Max(10, Math.Min(200, Srtt + 4 * Var)); } }
}
