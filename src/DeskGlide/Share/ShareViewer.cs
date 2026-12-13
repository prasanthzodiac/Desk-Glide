using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Image = System.Windows.Controls.Image;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using FontFamily = System.Windows.Media.FontFamily;

namespace DeskGlide;

// The viewing PC's window for the other PC's shared window: the picture scaled to fit (aspect kept, bars where the shapes
// differ), a status line (fps, kbit/s) and Stop. The mouse and keyboard inside it go to the shared window when the sharing
// PC allows it. Opens by itself when the other PC starts sharing; closing it stops the share there.
// Limits: the Windows key, Alt+Tab and Ctrl+Alt+Del stay with this PC (Windows keeps them); so does Alt+F4 while
// controlling (it goes to the shared window): close the viewer with its X or Stop.
public sealed class ShareViewer : Window {
  static ShareViewer open;
  readonly AppCore core; readonly string id;
  readonly ShareClient client = new();
  readonly Image img = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
  readonly Grid host = new() { ClipToBounds = true };
  readonly TextBlock status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
  readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
  readonly HashSet<int> keys = new(); int buttons, lx, ly; long lastMove; int pw, ph; bool control;
  BitmapSource pend;

  // Called whenever the app refreshes (twice a second): opens, retitles or closes the viewer as the other PC's 'sh' says
  public static void Sync(AppCore core) {
    if (!core.PeerOnline) return;   // a short outage: the viewer says "Reconnecting..." meanwhile
    var o = core.S.PeerShare;
    if (open != null) { if (o == null || o.Id != open.id) open.Close(); else open.Update(o); }
    if (open == null && o != null && o.Id != core.S.ShareClosed) { open = new ShareViewer(core, o); open.Show(); }
  }

  ShareViewer(AppCore core, ShareOffer o, bool connect = true) {
    this.core = core; id = o.Id; pw = Math.Max(1, o.W); ph = Math.Max(1, o.H);
    bool dark = !string.IsNullOrEmpty(core.O.Theme) ? Ps.Eq(core.O.Theme, "dark")
      : Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int v && v == 0;
    Brush B(string light, string dk) { return (Brush)new BrushConverter().ConvertFromString(dark ? dk : light); }   // MainWindow's Bg, Card, Line, Fg, Fg2, Accent
    FontFamily = new FontFamily("Segoe UI"); FontSize = 12.5; Background = B("#F3F3F3", "#202020"); Foreground = B("#1B1B1B", "#FFFFFF");
    UseLayoutRounding = true; ShowActivated = false; WindowStartupLocation = WindowStartupLocation.CenterScreen; MinWidth = 320; MinHeight = 200;
    Icon = BitmapFrame.Create(new MemoryStream(Dg.IconPng(32, 0)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

    var stop = new Hyperlink(new Run("Stop sharing")) { Foreground = B("#005FB8", "#60CDFF") };
    stop.Click += (s, e) => Close();
    status.Foreground = B("#5E5E5E", "#C5C5C5");
    var bar = new DockPanel { Margin = new Thickness(12, 7, 12, 8) };
    var right = new TextBlock(stop) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    DockPanel.SetDock(right, Dock.Right); bar.Children.Add(right); bar.Children.Add(status);
    var barBox = new Border { Child = bar, Background = B("#FFFFFF", "#2B2B2B"), BorderBrush = B("#E5E5E5", "#383838"), BorderThickness = new Thickness(0, 1, 0, 0) };
    host.Background = Background; host.Children.Add(img);
    var root = new DockPanel(); DockPanel.SetDock(barBox, Dock.Bottom); root.Children.Add(barBox); root.Children.Add(host);
    Content = root;

    // big from the start (the announced size can be missing), then fitted to the first real picture
    if (pw < 200 || ph < 150) { pw = 1600; ph = 1000; }
    Fit();
    SizeChanged += (s, e) => { if (IsLoaded && fitted) userSized = true; };
    Update(o);

    host.MouseMove += (s, e) => { if (buttons == 0 && Share.Ms - lastMove < 8) return; lastMove = Share.Ms; Point('m', 0, 0, e); };
    host.MouseDown += (s, e) => { int b = Btn(e.ChangedButton); if (b < 0) return; Activate(); buttons |= 1 << b; host.CaptureMouse(); Point('b', b, 1, e); e.Handled = true; };
    host.MouseUp += (s, e) => { int b = Btn(e.ChangedButton); if (b < 0) return; buttons &= ~(1 << b); if (buttons == 0) host.ReleaseMouseCapture(); Point('b', b, 0, e); e.Handled = true; };
    host.MouseWheel += (s, e) => Point('w', e.Delta, 0, e);
    Deactivated += (s, e) => Release();
    SourceInitialized += (s, e) => {
      var h = new WindowInteropHelper(this).Handle; Dg.DarkTitle(h, dark);
      HwndSource.FromHwnd(h).AddHook(Hook);
    };
    client.Show = b => { if (Interlocked.Exchange(ref pend, b) == null) Dispatcher.BeginInvoke(() => Picture(Interlocked.Exchange(ref pend, null))); };
    Closed += (s, e) => {
      timer.Stop(); Release(); client.Stop();
      if (open == this) open = null;
      if (connect) try { core.ViewerClosed(id); } catch { }
    };
    if (!connect) return;   // --shot
    client.Start(core.OpenShare, () => core.S.Key, id);
    timer.Tick += (s, e) => Tick(); timer.Start();
  }

  // --shot --shot-viewer: the viewer drawn off screen with a made-up picture (no network, nothing of this PC's windows)
  public static bool Shot(AppCore core, string png) {
    var v = new ShareViewer(core, new ShareOffer { Id = "shot", T = "Quarterly report.xlsx - Excel", W = 1600, H = 1000, C = true }, false) { Left = -20000, Top = 0, Width = 900, Height = 520, ShowInTaskbar = false };
    var dv = new DrawingVisual();
    using (var dc = dv.RenderOpen()) {
      dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 1600, 1000));
      dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x21, 0x73, 0x46)), null, new Rect(0, 0, 1600, 60));
      var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xD4, 0xD4, 0xD4)), 1);
      for (int y = 100; y < 1000; y += 36) dc.DrawLine(pen, new System.Windows.Point(0, y), new System.Windows.Point(1600, y));
      for (int x = 60; x < 1600; x += 150) dc.DrawLine(pen, new System.Windows.Point(x, 100), new System.Windows.Point(x, 1000));
      for (int i = 0; i < 12; i++) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x4F, 0x81, 0xBD)), null, new Rect(900 + i * 50, 900 - i * 45, 36, i * 45 + 60));
    }
    var pic = new RenderTargetBitmap(1600, 1000, 96, 96, PixelFormats.Pbgra32); pic.Render(dv);
    v.Picture(pic); v.status.Text = "15 fps, 1850 kbit/s";
    v.Show();
    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) }; bool ok = false;
    t.Tick += (s, e) => {
      t.Stop();
      try {
        var root = (FrameworkElement)v.Content; var rtb = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32); rtb.Render(root);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb)); using (var f = File.Create(png)) enc.Save(f); ok = true;
      } finally { v.Close(); System.Windows.Forms.Application.Exit(); }
    };
    t.Start(); System.Windows.Forms.Application.Run();
    return ok;
  }

  void Update(ShareOffer o) { Title = core.PeerLabel + ": " + o.T; control = o.C; }
  void Picture(BitmapSource b) {
    if (b == null) return; img.Source = b; pw = b.PixelWidth; ph = b.PixelHeight;
    if (!fitted) { fitted = true; Fit(); }   // once, unless the user already resized it
  }
  bool fitted, userSized;
  // the picture at its real size (1:1 pixels), shrunk to fit 85% of this screen, centered
  void Fit() {
    if (userSized || WindowState != WindowState.Normal) return;
    var wa = SystemParameters.WorkArea; double dpi; using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiX / 96.0;
    double f = Math.Min(1, Math.Min(wa.Width * 0.85 / (pw / dpi), (wa.Height * 0.85 - 80) / (ph / dpi)));
    Width = Math.Max(MinWidth, pw / dpi * f + 16); Height = Math.Max(MinHeight, ph / dpi * f + 36 + 39);
    Left = wa.Left + (wa.Width - Width) / 2; Top = wa.Top + (wa.Height - Height) / 2;
    userSized = false;
  }
  void Tick() {
    if (client.Ended) { Close(); return; }
    long now = Share.Ms;
    status.Text = client.State != "" ? client.State
      : client.Meter.Text(now) + (control ? "" : "   View only: " + core.PeerLabel + " doesn't let this PC control the window.");
  }

  // ---------- the viewer's input -> the shared window ----------
  static int Btn(MouseButton b) { return b switch { MouseButton.Left => 0, MouseButton.Right => 1, MouseButton.Middle => 2, MouseButton.XButton1 => 3, MouseButton.XButton2 => 4, _ => -1 }; }
  void Point(char kind, int a, int b, MouseEventArgs e) {
    if (!control) return;
    var p = e.GetPosition(host);
    bool inside = Share.ToNorm(p.X, p.Y, host.ActualWidth, host.ActualHeight, pw, ph, out int x, out int y);
    if (!inside && buttons == 0 && kind != 'b') return;   // over the bars: nothing (a drag keeps going, clamped to the edge)
    lx = x; ly = y; client.Send(new Ev { Kind = kind, A = a, B = b, X = x, Y = y });
  }
  IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) {
    if (!control) return IntPtr.Zero;
    if (msg == 0x100 || msg == 0x101 || msg == 0x104 || msg == 0x105) {   // WM_KEYDOWN, WM_KEYUP, WM_SYSKEYDOWN, WM_SYSKEYUP
      int vk = (int)w & 0xFF, sc = (int)((long)l >> 16) & 0xFF; bool ext = ((long)l & 0x1000000) != 0, up = msg == 0x101 || msg == 0x105;
      int k = vk | (sc << 8) | (ext ? 1 << 16 : 0);
      if (up) keys.Remove(k); else keys.Add(k);
      client.Send(new Ev { Kind = 'k', A = vk, B = sc, C = (ext ? 1 : 0) | (up ? 2 : 0) });
      handled = true;   // Alt doesn't open this window's menu, F10 doesn't either
    } else if (msg == 0x20E && host.IsMouseOver) {   // WM_MOUSEHWHEEL
      var p = System.Windows.Input.Mouse.GetPosition(host);
      if (Share.ToNorm(p.X, p.Y, host.ActualWidth, host.ActualHeight, pw, ph, out int x, out int y)) client.Send(new Ev { Kind = 'W', A = (short)((long)w >> 16), X = x, Y = y });
      handled = true;
    }
    return IntPtr.Zero;
  }
  void Release() {   // focus left the viewer: nothing stays held on the other PC
    foreach (int k in keys) client.Send(new Ev { Kind = 'k', A = k & 0xFF, B = (k >> 8) & 0xFF, C = ((k >> 16) & 1) | 2 });
    keys.Clear();
    for (int b = 0; b < 5; b++) if ((buttons & (1 << b)) != 0) client.Send(new Ev { Kind = 'b', A = b, B = 0, X = lx, Y = ly });
    if (buttons != 0) { buttons = 0; host.ReleaseMouseCapture(); }
  }
}
