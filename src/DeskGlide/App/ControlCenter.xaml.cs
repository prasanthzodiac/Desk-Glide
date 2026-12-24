using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Button = System.Windows.Controls.Button;
using Brush = System.Windows.Media.Brush;

namespace DeskGlide;

// The panel over the tray: opened by a click on the icon, its hotkey or the Sound page; gone with Escape or a click elsewhere.
public partial class ControlCenter : Window {
  readonly AppCore core; string theme; bool refreshing; DateTime closed = DateTime.MinValue;
  readonly Dictionary<Border, string> shown = new();   // which cover each box has

  public ControlCenter(AppCore core, Action openWindow, bool shot = false) {
    this.core = core; InitializeComponent();
    IntPtr h = new WindowInteropHelper(this).EnsureHandle();
    int round = 2, tool = 0x80; DwmSetWindowAttribute(h, 33, ref round, 4);   // Windows 11: round corners and a shadow; Windows 10 leaves them square
    SetWindowLongW(h, -20, GetWindowLongW(h, -20) | tool);                       // not in Alt+Tab
    System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);
    theme = MainWindow.Themed(this, null, core.O.Theme);
    if (shot) { Left = -20000; Top = 0; ShowActivated = false; }
    else { Deactivated += (s, e) => Shut(); SizeChanged += (s, e) => Place(); }
    PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Shut(); e.Handled = true; } };
    Closing += (s, e) => { e.Cancel = true; Shut(); };

    Click(PeerPrev, () => core.Media("prev")); Click(PeerPlay, () => core.Media("play")); Click(PeerNext, () => core.Media("next"));
    Click(MePlay, () => core.MediaHere("play")); Click(MeNext, () => core.MediaHere("next"));
    Vol.ValueChanged += (s, e) => { if (!refreshing) core.Do(() => core.SetVolume((int)Vol.Value)); };
    Bright.ValueChanged += (s, e) => Look("bright", Bright, BrightPct); Speak.ValueChanged += (s, e) => Look("volume", Speak, SpeakPct);
    Quick(QStay, () => core.SetStay(!core.S.Stay));
    Quick(QMon, () => core.SetMonitor(!core.C.Monitor));
    Quick(QSound, () => core.SetAudio(Ps.Eq(core.C.Audio, "follow") ? "both" : Ps.Eq(core.C.Audio, "both") ? "off" : "follow"));
    Quick(QMic, () => core.SetMic(Ps.Eq(core.C.Mic, "off") ? "follow" : Ps.Eq(core.C.Mic, "follow") ? "always" : "off"));
    Quick(QAlert, () => core.SetAlerts(!core.C.Alerts));
    Quick(QPause, () => core.SetPaused(!core.C.Paused));
    Click(Go, () => { Shut(); core.GoToPeer(); });
    Click(Open, () => { Shut(); openWindow(); });
  }
  void Look(string key, Slider s, TextBlock pct) { if (refreshing) return; int v = (int)Math.Round(s.Value); pct.Text = v + "%"; core.Do(() => core.SetLook(key, v)); }
  void Click(Button b, Action a) { b.Click += (s, e) => core.Do(a); }
  void Quick(System.Windows.Controls.Primitives.ToggleButton b, Action a) {
    void Act(object s, RoutedEventArgs e) { if (refreshing) return; core.Do(a); Refresh(); }   // Refresh sets it to how it really stands
    b.Checked += Act; b.Unchecked += Act;   // not Click: a screen reader or voice control switches it without one
  }

  internal bool Dark { get { return theme == "dark"; } }
  public void Toggle() {
    if (IsVisible) { Shut(); return; }
    if ((DateTime.UtcNow - closed).TotalMilliseconds < 300) return;   // the click on the tray icon that closed it
    theme = MainWindow.Themed(this, theme, core.O.Theme);
    core.SetPanel(true); Opacity = 0; Show(); Refresh(); Place(); Activate(); PeerPlay.Focus();
    if (!SystemParameters.ClientAreaAnimation) { BeginAnimation(OpacityProperty, null); Opacity = 1; return; }
    var ease = new CubicEase { EasingMode = EasingMode.EaseOut }; var t = TimeSpan.FromMilliseconds(170); var up = new TranslateTransform(); Root.RenderTransform = up;
    BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, t) { EasingFunction = ease }); up.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, t) { EasingFunction = ease });
  }
  void Shut() { if (!IsVisible) return; closed = DateTime.UtcNow; Hide(); core.Do(() => core.SetPanel(false)); }
  // ponytail: bottom right of the main screen, where Windows' own panels open; a taskbar on another edge or screen isn't followed
  void Place() { var wa = SystemParameters.WorkArea; Left = wa.Right - ActualWidth - 12; Top = Math.Max(wa.Top, wa.Bottom - ActualHeight - 12); }

  public void Refresh() {
    if (!IsVisible || refreshing) return;
    refreshing = true; try { Fill(); } catch (Exception e) { core.Say("Control center: " + e.Message); } finally { refreshing = false; }
  }
  void Fill() {
    var C = core.C; var S = core.S; string peer = core.PeerLabel; bool online = core.PeerOnline, can = core.CanMedia;
    var p = S.PeerNow;
    PeerPc.Text = peer;
    PeerTitle.Text = !online ? "Not connected" : !core.CanNow ? "Update DeskGlide there" : p == null ? "Looking..." : p.Any ? p.Title : "Nothing playing";
    PeerArtist.Text = !online ? "Turn it on, or check the network." : !core.CanNow ? "Then you see here what plays." : p?.Any == true ? p.Artist : "";
    ShowIf(PeerArtist, PeerArtist.Text != "");
    PeerTitle.ToolTip = p?.Any == true ? p.Title : null;
    Keys(PeerPlay, p, "on the other PC"); PeerPrev.IsEnabled = PeerPlay.IsEnabled = PeerNext.IsEnabled = can;
    Cover(PeerCover, PeerNote, online && p?.Any == true && S.PeerArt?.Id == p.Art ? S.PeerArt : null);
    ShowIf(VolRow, online && Ps.Eq(C.Hp, core.Name) && !Ps.Eq(C.Audio, "off") && !C.Paused);   // its sound comes here only then
    if (S.VolAt == null && Vol.Value != C.Vol) Vol.Value = C.Vol;
    VolPct.Text = C.Vol + "%";

    var m = S.MyNow; ShowIf(MeCard, m?.Any == true);
    if (m?.Any == true) { MeTitle.Text = m.Title; MeTitle.ToolTip = m.Title; MePc.Text = "This PC" + (m.Artist != "" ? "  \u00B7  " + m.Artist : ""); Keys(MePlay, m, "on this PC"); var a = Player.Art ?? S.MyArt; Cover(MeCover, MeNote, a?.Id == m.Art ? a : null); }

    bool br = core.LookNow.TryGetValue("bright", out int bv), sp = core.LookNow.TryGetValue("volume", out int sv);
    ShowIf(LookCard, br || sp); ShowIf(BrightRow, br); ShowIf(SpeakRow, sp); SpeakRow.Margin = new Thickness(0, br ? 6 : 0, 0, 0);
    if (br && !Bright.IsMouseCaptureWithin) { Bright.Value = bv; BrightPct.Text = bv + "%"; } if (sp && !Speak.IsMouseCaptureWithin) { Speak.Value = sv; SpeakPct.Text = sv + "%"; }

    Set(QStay, S.Stay || S.PeerStay, S.Stay || S.PeerStay ? "It doesn't cross" : "It can cross"); QStay.IsEnabled = core.CanStay;
    Set(QMon, C.Monitor, C.Monitor ? "Follows the mouse" : "Stays");
    Set(QSound, !Ps.Eq(C.Audio, "off"), Ps.Eq(C.Audio, "both") ? "Hear both" : Ps.Eq(C.Audio, "off") ? "Off" : "Follows the mouse");
    Set(QMic, !Ps.Eq(C.Mic, "off"), Ps.Eq(C.Mic, "always") ? "Always" : Ps.Eq(C.Mic, "off") ? "Off" : "Follows the mouse");
    Set(QAlert, C.Alerts, C.Alerts ? "On" : "Off");
    Set(QPause, C.Paused, C.Paused ? "Paused" : "Running");

    Dot.Fill = (Brush)Resources[!online ? "Bad" : C.Paused ? "Warn" : "Good"]; State.Text = !online ? "Offline" : C.Paused ? "Paused" : "Connected";
    GoText.Text = "Go to " + peer; Go.IsEnabled = online && C.Link;
  }
  static void Keys(Button b, NowPlaying n, string where) { bool on = n?.Playing == true; b.Content = on ? "\uF8AE" : "\uF5B0"; AutomationProperties.SetName(b, (on ? "Pause, " : "Play, ") + where); }
  static void Set(System.Windows.Controls.Primitives.ToggleButton b, bool on, string state) { b.IsChecked = on; b.Tag = state; }
  static void ShowIf(UIElement e, bool c) { e.Visibility = c ? Visibility.Visible : Visibility.Collapsed; }
  void Cover(Border box, UIElement note, Player.Cover c) {
    if (shown.TryGetValue(box, out string had) && had == (c?.Id ?? "")) return;
    shown[box] = c?.Id ?? ""; ImageBrush br = null;
    if (c != null) try {   // it comes from the other PC: a picture Windows can't read is no picture
      var b = new BitmapImage(); b.BeginInit(); b.StreamSource = new MemoryStream(c.Jpeg); b.DecodePixelHeight = 200; b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit(); b.Freeze();
      br = new ImageBrush(b) { Stretch = Stretch.UniformToFill }; RenderOptions.SetBitmapScalingMode(br, BitmapScalingMode.HighQuality);
    } catch { }
    if (br != null) box.Background = br; else box.SetResourceReference(Border.BackgroundProperty, "Inset");
    note.Visibility = br != null ? Visibility.Hidden : Visibility.Visible;
  }
  // --shot --page center: with made-up music
  public void Demo() {
    static Player.Cover Pic(string id, string a, string b) {
      var dv = new DrawingVisual(); using (var g = dv.RenderOpen()) {
        g.DrawRectangle(new System.Windows.Media.LinearGradientBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(a), (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(b), 60), null, new Rect(0, 0, 200, 200));
        g.DrawEllipse(new SolidColorBrush(Colors.White) { Opacity = 0.85 }, null, new System.Windows.Point(138, 66), 30, 30); g.DrawRectangle(new SolidColorBrush(Colors.Black) { Opacity = 0.28 }, null, new Rect(0, 132, 200, 68)); }
      var r = new RenderTargetBitmap(200, 200, 96, 96, PixelFormats.Pbgra32); r.Render(dv); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(r)); using var ms = new MemoryStream(); e.Save(ms);
      return new Player.Cover { Id = id, Jpeg = Player.Small(ms.ToArray()) };
    }
    var S = core.S; S.PeerCx.AddRange(new[] { "media", "now", "alert" }); S.PeerArt = Pic("a", "#B4532A", "#2B2350"); S.MyArt = Pic("b", "#2F6F62", "#101E2B");
    S.PeerNow = new NowPlaying { Title = "Late Train Home", Artist = "The Paper Lanterns", Playing = true, Art = "a" }; S.MyNow = new NowPlaying { Title = "Design review, part 2", Artist = "Studio Notes", Art = "b" }; S.Link.Sender = true; core.LookNow["bright"] = 65; core.LookNow["volume"] = 30;
  }
  [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
  [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int i);
  [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr h, int i, int v);
}
