namespace DeskGlide;

// Windows silently removes a low-level hook that is slow once. Raw Input still sees real input then, so: Raw Input reported
// some and the hook saw none of it within 200 ms = the hook is gone. Fed the counts of real (not injected) events; injects
// nothing, and with no input nothing happens. (Probes don't work: Windows drops zero-distance moves before the hooks.)
public class HookWatch {
  public const int Grace = 200;
  public const int Repeat = 10000;   // missing again this soon after a reinstall: really being removed (Link logs only then)
  long raw, hook, hookAt, since = -1;
  public HookWatch(long rawCount, long hookCount, long now) { raw = rawCount; hook = hookCount; hookAt = now; }
  public bool Tick(long rawCount, long hookCount, long now) {   // true = reinstall the hook
    if (hookCount != hook) { hook = hookCount; raw = rawCount; hookAt = now; since = -1; return false; }
    if (rawCount != raw) { raw = rawCount; if (since < 0 && now - hookAt > Grace) since = now; }   // just after a hook call: the same event
    if (since < 0 || now - since < Grace) return false;
    since = -1; hookAt = now; return true;
  }
}
