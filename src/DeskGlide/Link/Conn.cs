namespace DeskGlide;

// The link's heartbeat, loss and reconnect timing (ms). Tick says what to send. Any packet from the other PC counts as alive;
// lost = 1.5 s plus the resend timeout without one. Fast: a PC has control, so a heartbeat every 100 ms (some Wi-Fi
// adapters doze between packets).
public class Conn {
  public const int Beat = 250, FastBeat = 100, LostAfter = 1500, MaxBackoff = 2000;
  public bool Up, Fast; public long LastRx; public int Slack; long nextHello, nextBeat; int backoff;
  public int Backoff { get { return backoff; } }
  public void Kick(long now) { backoff = 0; nextHello = now; }   // network change, wake-up, unlock: try now
  public bool Rx(long now) { LastRx = now; if (Up) return false; Up = true; backoff = 0; nextBeat = now; return true; }
  // 1 = send a hello, 2 = send a heartbeat, 4 = the link was just lost
  public int Tick(long now) {
    int r = 0;
    if (Up && now - LastRx > LostAfter + Slack) { Up = false; r |= 4; Kick(now); }
    if (Up) { if (now >= nextBeat) { nextBeat = now + (Fast ? FastBeat : Beat); r |= 2; } }
    else if (now >= nextHello) { r |= 1; backoff = backoff == 0 ? 100 : Math.Min(backoff * 2, MaxBackoff); nextHello = now + backoff; }
    return r;
  }
}
