namespace DeskGlide;

// The sender keeps its PC awake (ES_SYSTEM_REQUIRED) only while real input went to the other PC in the last 5 minutes;
// after that Windows' own sleep and screen-off timers apply. The receiver needs nothing: injected input resets its idle timer.
public static class Awake {
  public const int Ms = 300000;
  public static bool Want(bool active, long lastInput, long now) { return active && now - lastInput < Ms; }
}
