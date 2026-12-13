namespace DeskGlide;

// How many 10 ms blocks of sound to gather before playing. Starts at 2 (20 ms). Running dry for a moment (under 300 ms:
// late packets, not the other PC going quiet) adds 2, up to 12 (120 ms); 30 s without that takes 1 back. On a cable it
// stays at 20 ms; on a busy Wi-Fi or a phone hotspot it grows until the sound is smooth.
public class JitterBuf {
  public const int Min = 2, Max = 12;
  public int Target = Min, Gaps; int starvedAt = -1, calmAt = Environment.TickCount;
  public void Starved(int now) { if (starvedAt < 0) starvedAt = now; }
  public void Resumed(int now) {
    if (starvedAt >= 0 && now - starvedAt < 300) { Gaps++; Target = Math.Min(Max, Target + 2); calmAt = now; }
    starvedAt = -1;
  }
  public void Tick(int now) { if (Target > Min && now - calmAt > 30000) { Target--; calmAt = now; } }
}
