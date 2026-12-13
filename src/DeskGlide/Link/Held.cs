namespace DeskGlide;

// What the receiver injected and hasn't released: on leave or loss all of it goes up.
public class Held {
  readonly HashSet<int> keys = new HashSet<int>(); int buttons;   // key: scan | 0x100 extended, or 0x10000 | vk
  public void Key(int code, bool up) { if (up) keys.Remove(code); else keys.Add(code); }
  public void Button(int b, bool down) { if (down) buttons |= 1 << b; else buttons &= ~(1 << b); }
  public int Mods() { int m = 0; for (int b = 0; b < 8; b++) if (keys.Contains(KeyMap.Sc[b] | (KeyMap.Ext[b] ? 0x100 : 0))) m |= 1 << b; return m; }
  public List<int> TakeKeys() { var o = new List<int>(keys); keys.Clear(); return o; }
  public List<int> TakeButtons() { var o = new List<int>(); for (int b = 0; b < 5; b++) if ((buttons & 1 << b) != 0) o.Add(b); buttons = 0; return o; }
}
