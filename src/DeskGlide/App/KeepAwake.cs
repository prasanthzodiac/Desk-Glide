namespace DeskGlide;

// The PC you aren't at would fall asleep, and its sound, alerts and connection with it: it stays awake while the other one is
// used. Only sleep is held off: its screen turns off and locks as usual.
public static partial class Rules {
  public const int IdleMax = 900;   // nobody at the other PC either for 15 minutes: then both may sleep
  public static bool StayAwake(Config c, AppState s, bool online, bool plugged, bool copying) {
    return copying || (c.KeepAwake && plugged && online && s.Active == "peer" && s.PeerIdle < IdleMax);
  }
}
public partial class AppCore {
  [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint size, time; }
  [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
  [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
  static int IdleSeconds() { var i = new LASTINPUTINFO { size = 8 }; return GetLastInputInfo(ref i) ? (int)(((uint)Environment.TickCount - i.time) / 1000) : 0; }
  bool awake;
  void TickAwake(bool online) {   // twice a second, always on the timer's thread: Windows counts it per thread
    bool plugged = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus != System.Windows.Forms.PowerLineStatus.Offline;
    bool want = Rules.StayAwake(C, S, online, plugged, Files.Status == "busy" || Files.Serving > 0);
    if (want == awake) return;
    awake = want; if (!O.NoInject) SetThreadExecutionState(want ? 0x80000001u : 0x80000000u);   // ES_CONTINUOUS | ES_SYSTEM_REQUIRED
  }
  public void SetKeepAwake(bool on) { if (C.KeepAwake != on) { C.KeepAwake = on; SaveConfig(); } }   // this PC only, not synced
}
