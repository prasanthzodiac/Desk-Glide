namespace DeskGlide;

public static class KeyMap {
  // Every key packet carries all modifiers as bits: 0 LShift, 1 RShift, 2 LCtrl, 3 RCtrl, 4 LAlt, 5 RAlt, 6 LWin, 7 RWin
  public static readonly int[] Vk = { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C };
  public static readonly int[] Sc = { 0x2A, 0x36, 0x1D, 0x1D, 0x38, 0x38, 0x5B, 0x5C };
  public static readonly bool[] Ext = { false, false, false, true, false, true, true, true };
  public static int Apply(int mods, int vk, bool up) { int b = Array.IndexOf(Vk, vk); return b < 0 ? mods : up ? mods & ~(1 << b) : mods | (1 << b); }
  // What the receiver presses (bit | 0x100) or releases (bit) so its modifiers (have) match the sender's (want)
  public static List<int> Reconcile(int want, int have) {
    var o = new List<int>();
    for (int b = 0; b < 8; b++) { int w = (want >> b) & 1; if (w != ((have >> b) & 1)) o.Add(b | (w << 8)); }
    return o;
  }
  // AltGr arrives as a fake LCtrl (scan code 0x21D) plus RAlt; the receiver's own layout adds its own fake LCtrl
  public static bool FakeCtrl(int vk, int sc) { return vk == 0xA2 && (sc & 0x200) != 0; }
  // Modifier bits -> RegisterHotKey's (1 Alt, 2 Ctrl, 4 Shift, 8 Win)
  public static int HotMods(int mods) { return ((mods & 0x0C) != 0 ? 2 : 0) | ((mods & 0x30) != 0 ? 1 : 0) | ((mods & 3) != 0 ? 4 : 0) | ((mods & 0xC0) != 0 ? 8 : 0); }
}
