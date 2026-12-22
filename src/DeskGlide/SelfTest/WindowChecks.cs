using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Point = System.Windows.Point;

namespace DeskGlide;

// The window: readable colors in both themes, one page at a time, and the screen that has the mouse lit with the pointer on
// it. It opens off screen with made-up settings; nothing is sent or saved.
public static partial class SelfTest {
  static void WindowChecks() {
    static double Lum(string hex) {
      double C(int i) { double v = Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
      return 0.2126 * C(1) + 0.7152 * C(3) + 0.0722 * C(5);
    }
    static double Contrast(string a, string b) { double x = Lum(a), y = Lum(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
    foreach (var (name, t) in new[] { ("light", MainWindow.Light), ("dark", MainWindow.Dark) }) {
      var low = new List<string>();
      void Need(double min, string fores, string backs) { foreach (string f in fores.Split(' ')) foreach (string b in backs.Split(' ')) { double c = Contrast(t[f], t[b]); if (c < min) low.Add(f + " on " + b + " " + c.ToString("0.0")); } }
      Need(4.5, "Fg Fg2", "Bg NavOn Card Inset Btn Field"); Need(4.5, "Good Warn Bad", "Bg Card"); Need(4.5, "AccentFg", "Accent"); Need(4.5, "OnMouse", "Mouse");
      Need(3, "Line2", "Card Field"); Need(3, "Accent", "Bg Card Inset"); Need(1.5, "Mouse", "Card Bg");
      Check(low.Count == 0, "window: contrast, " + name + (low.Count > 0 ? ": " + string.Join(", ", low) : ""));
    }

    string dir = Path.Combine(Path.GetTempPath(), "DeskGlide-window-" + Environment.ProcessId), fail = null, step = "start"; var bad = new List<string>();
    Directory.CreateDirectory(dir);
    var th = new Thread(() => {
      try {
        var core = new AppCore(new AppOptions { ConfigDir = dir, Name = "DESKTOP", Shot = "none" }, null);
        core.C = new Config { Peer = "LAPTOP", Link = true, KmHost = "DESKTOP", Layout = new() { ["DESKTOP"] = "left" } }; core.S.Key = new byte[32]; core.C.SetupDone = true; core.C.Agreed = AppCore.Policy;
        core.Demo("me"); step = "new window";
        var w = new MainWindow(core, false, true); step = "show"; w.ShowWindow(); step = "shown";
        T Get<T>(string n) where T : class { return (T)w.FindName(n); }
        void Still() {   // the glide is only for the eye
          foreach (FrameworkElement e in Get<Canvas>("Desk").Children) { e.BeginAnimation(Canvas.LeftProperty, null); e.BeginAnimation(Canvas.TopProperty, null); }
        }
        void Drag(double dx, double dy, string dir, double at) {   // the other PC's screen let go dx, dy from this one's
          step = "drag " + dir; Border me = Get<Border>("BoxMe"), peer = Get<Border>("BoxPeer"); Still();
          w.DragPeer(Canvas.GetLeft(me) + dx, Canvas.GetTop(me) + dy); w.DropPeer(); w.Refresh(); Still();
          var l = core.CurrentLayout().Show; double x = Canvas.GetLeft(peer) - Canvas.GetLeft(me), y = Canvas.GetTop(peer) - Canvas.GetTop(me);
          if (l.Dir != dir || l.At != at) bad.Add("dragged " + dir + " landed " + l.Dir + " " + l.At);
          if (dir == "left" ? x > -me.Width : dir == "right" ? x < me.Width : dir == "up" ? y > -me.Height : y < me.Height) bad.Add("not drawn " + dir);
          var desk = new Rect(Get<Canvas>("Desk").RenderSize); if (!desk.Contains(new Rect(Canvas.GetLeft(peer), Canvas.GetTop(peer), peer.Width, peer.Height)) || !desk.Contains(new Rect(Canvas.GetLeft(me), Canvas.GetTop(me), me.Width, me.Height))) bad.Add(dir + ": off the desk");
          if (Get<FrameworkElement>("Landing").IsVisible) bad.Add("the landing bar stays");
        }
        void Mouse(string on, string off) {
          step = on; w.UpdateLayout(); w.Refresh(); w.UpdateLayout();
          Border lit = Get<Border>(on), other = Get<Border>(off); var p = Get<System.Windows.Shapes.Path>("Pointer");
          if (!Equals(lit.Background, w.Resources["Mouse"]) || !Equals(other.Background, w.Resources["Card"])) bad.Add(on + " isn't the one lit");
          Still();
          var box = new Rect(Canvas.GetLeft(lit), Canvas.GetTop(lit), lit.Width, lit.Height);
          if (p.Visibility != Visibility.Visible) bad.Add("no pointer on " + on);
          if (!box.Contains(new Point(Canvas.GetLeft(p), Canvas.GetTop(p)))) bad.Add("the pointer isn't on " + on);
        }
        Mouse("BoxMe", "BoxPeer"); core.S.Active = "peer"; Mouse("BoxPeer", "BoxMe");
        Drag(700, 0, "right", 0); Drag(-900, 80, "left", 0.52); Drag(600, 400, "down", 0.75); Drag(-219, -300, "up", -0.75); Drag(2, -154, "up", 0);
        string[] pages = { "Home", "Keys", "Mon", "Sound", "Files", "Pair", "Set", "Help" };
        foreach (string n in pages) {
          step = n; Get<RadioButton>("N" + n).IsChecked = true;
          var open = pages.Where(x => Get<StackPanel>("P" + x).Visibility == Visibility.Visible).ToArray();
          if (open.Length != 1 || open[0] != n) bad.Add(n + " opens " + string.Join("+", open));
        }
        // a new user: nothing runs and the guide goes no further before "Agree and continue"
        step = "consent"; core.C.Agreed = 0; w.ShowWizard(5);
        if (Get<FrameworkElement>("WAgree").Visibility != Visibility.Visible || Get<FrameworkElement>("W4").Visibility == Visibility.Visible) bad.Add("the guide passes the privacy page without agreeing");
        core.C.Agreed = AppCore.Policy; w.ShowWizard(5);
        if (Get<FrameworkElement>("WAgree").Visibility == Visibility.Visible) bad.Add("the guide stays on the privacy page after agreeing");
        var fresh = new AppCore(new AppOptions { ConfigDir = Path.Combine(dir, "new"), Name = "DESKTOP", Shot = "none" }, null); fresh.Start(); fresh.Tick();
        if (!fresh.Waiting || !fresh.NeedsSetup || fresh.udp != null || fresh.S.Link != null || fresh.S.MsgWin != null) bad.Add("something runs before the user agrees");
        step = "hide"; w.Hide();
      } catch (Exception e) { fail = e.ToString(); }
      step += ", shutdown"; System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); step += ", ended";
    }) { IsBackground = true };
    th.SetApartmentState(ApartmentState.STA); th.Start();
    // handle this thread's messages meanwhile, like the app's main thread does: Windows ends the window's thread only once this one answers
    for (long t0 = Environment.TickCount64; !th.Join(10) && Environment.TickCount64 - t0 < 20000;) System.Windows.Forms.Application.DoEvents();
    if (th.IsAlive) fail = "it didn't finish (at: " + step + ")";
    try { Directory.Delete(dir, true); } catch { }
    Check(fail == null, "window: opens" + (fail != null ? ": " + fail : ""));
    Check(bad.Count == 0, "window: one page at a time, the screen with the mouse is lit, the other one can be dragged" + (bad.Count > 0 ? ": " + string.Join(", ", bad) : ""));
  }
}
