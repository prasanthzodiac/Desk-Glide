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
      Need(4.5, "Fg Fg2", "Bg Side NavOn Card Desk Inset Btn Field"); Need(4.5, "Accent Good Warn Bad", "Bg Card"); Need(4.5, "Accent", "Side"); Need(4.5, "AccentFg", "Accent");
      Need(3, "Line2", "Card Field"); Need(3, "Accent", "Desk Inset"); Need(3, "Bad", "Side");
      Check(low.Count == 0, "window: contrast, " + name + (low.Count > 0 ? ": " + string.Join(", ", low) : ""));
    }

    string dir = Path.Combine(Path.GetTempPath(), "DeskGlide-window-" + Environment.ProcessId), fail = null; var bad = new List<string>();
    Directory.CreateDirectory(dir);
    var th = new Thread(() => {
      try {
        var core = new AppCore(new AppOptions { ConfigDir = dir, Name = "DESKTOP", Shot = "none" }, null);
        core.C = new Config { Peer = "LAPTOP", Link = true, KmHost = "DESKTOP", Layout = new() { ["DESKTOP"] = "left" } }; core.S.Key = new byte[32]; core.S.WizDone = true;
        core.Demo("me");
        var w = new MainWindow(core, false, true); w.ShowWindow();
        T Get<T>(string n) where T : class { return (T)w.FindName(n); }
        void Mouse(string on, string off) {
          w.UpdateLayout(); w.Refresh(); w.UpdateLayout();
          Border lit = Get<Border>(on), other = Get<Border>(off); var p = Get<System.Windows.Shapes.Path>("Pointer");
          if (!Equals(lit.Background, w.Resources["Accent"]) || !Equals(other.Background, w.Resources["Card"])) bad.Add(on + " isn't the one lit");
          var t = (TranslateTransform)p.RenderTransform; t.BeginAnimation(TranslateTransform.XProperty, null); t.BeginAnimation(TranslateTransform.YProperty, null);   // the glide is only for the eye
          var grid = Get<Grid>("LayoutGrid"); var box = new Rect(lit.TranslatePoint(new Point(), grid), lit.RenderSize);
          if (p.Visibility != Visibility.Visible) bad.Add("no pointer on " + on);
          if (on == "BoxMe" && !box.Contains(new Point(t.X, t.Y))) bad.Add("the pointer isn't on " + on);
        }
        Mouse("BoxMe", "BoxPeer"); core.S.Active = "peer"; Mouse("BoxPeer", "BoxMe");
        string[] pages = { "Home", "Keys", "Mon", "Sound", "Files", "Pair", "Set", "Help" };
        foreach (string n in pages) {
          Get<RadioButton>("N" + n).IsChecked = true;
          var open = pages.Where(x => Get<StackPanel>("P" + x).Visibility == Visibility.Visible).ToArray();
          if (open.Length != 1 || open[0] != n) bad.Add(n + " opens " + string.Join("+", open));
        }
        w.Hide();
      } catch (Exception e) { fail = e.ToString(); }
      System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
    }) { IsBackground = true };
    th.SetApartmentState(ApartmentState.STA); th.Start();
    if (!th.Join(20000)) fail = "it didn't finish";
    try { Directory.Delete(dir, true); } catch { }
    Check(fail == null, "window: opens" + (fail != null ? ": " + fail : ""));
    Check(bad.Count == 0, "window: one page at a time, the screen with the mouse is lit" + (bad.Count > 0 ? ": " + string.Join(", ", bad) : ""));
  }
}
