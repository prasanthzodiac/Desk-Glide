namespace DeskGlide;

public class LossMeter {   // heartbeats that never arrived, per window of 40 (10 s)
  uint first; int got; bool any; public double Pct;
  public void Got(uint seq) {
    if (!any || (int)(seq - first) < 0) { first = seq; got = 0; any = true; }
    got++; int expected = (int)(seq - first) + 1;
    if (expected >= 40) { Pct = Math.Max(0, 100.0 * (expected - got) / expected); any = false; }
  }
}
