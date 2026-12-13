using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;

namespace DeskGlide;

// The window (DeskGlide.ps1's New-Window, Update-Ui and their handlers), bound to AppCore by hand. Each user action goes
// through core.Do, which refreshes the window; the tick refreshes it twice a second too (core.Updated), only while visible.
public partial class MainWindow : Window {
  readonly AppCore core; readonly bool tray;   // tray: closing hides the window; without one (--console) it quits
  readonly BitmapSource[] logos;               // the logo per S.IconState
  bool refreshing; bool? dark; Point? drag; string monSig;
  readonly Dictionary<string, MonRow> monRows = new();
  class MonRow { public CheckBox Cb; public TextBlock Me, MeIn, Peer, PeerIn; }
  readonly List<HRow> healthRows = new();
  class HRow { public Grid G; public System.Windows.Shapes.Ellipse Dot; public TextBlock Area, Text; public Button Fix; public string FixId; }

  static readonly Dictionary<string, string> Light = new() {
    ["Bg"] = "#F3F3F3", ["Card"] = "#FFFFFF", ["Line"] = "#E5E5E5", ["Line2"] = "#C8C8C8", ["Inset"] = "#F5F5F5", ["Fg"] = "#1B1B1B", ["Fg2"] = "#5E5E5E",
    ["Btn"] = "#FDFDFD", ["Hover"] = "#0D000000", ["Field"] = "#FFFFFF", ["Accent"] = "#005FB8", ["AccentFg"] = "#FFFFFF", ["AccentSoft"] = "#1F005FB8",
    ["Good"] = "#0F7B0F", ["Warn"] = "#9D5D00", ["Bad"] = "#C42B1C" };
  static readonly Dictionary<string, string> Dark = new() {
    ["Bg"] = "#202020", ["Card"] = "#2B2B2B", ["Line"] = "#383838", ["Line2"] = "#5A5A5A", ["Inset"] = "#242424", ["Fg"] = "#FFFFFF", ["Fg2"] = "#C5C5C5",
    ["Btn"] = "#373737", ["Hover"] = "#17FFFFFF", ["Field"] = "#1F1F1F", ["Accent"] = "#60CDFF", ["AccentFg"] = "#000000", ["AccentSoft"] = "#3360CDFF",
    ["Good"] = "#6CCB5F", ["Warn"] = "#FCE100", ["Bad"] = "#FF99A4" };

  public MainWindow(AppCore core, bool tray, bool shot = false) {
    this.core = core; this.tray = tray;
    InitializeComponent();
    System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);   // typing works under the WinForms message loop
    new WindowInteropHelper(this).EnsureHandle();
    logos = Enumerable.Range(0, 4).Select(i => (BitmapSource)BitmapFrame.Create(new MemoryStream(Dg.IconPng(176, i)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad)).ToArray();
    WizLogo.Source = logos[0]; BigLogo.Source = logos[0];
    Ver.Text = "DeskGlide " + AppCore.Version + "  -  " + core.Name + (core.O.DryRun ? "  -  dry run" : "");
    if (shot) { WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = 0; if (core.S.Key != null) Height = 1500; ShowActivated = false; ShowInTaskbar = false; }   // drawn off screen, never takes focus
    Wire();
    Closing += (s, e) => { if (this.tray) { e.Cancel = true; Hide(); } else System.Windows.Forms.Application.Exit(); };   // the tray's Quit ends DeskGlide
    ApplyTheme();
  }

  public void ShowWindow() {
    var S = core.S;
    if (S.Key == null && !S.WizDone && S.Wiz == 0) ShowWizard(1);   // first run: the setup guide
    Show();
    if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
    if (ShowActivated) Activate();
    Refresh();
  }

  // ---------- user actions (DeskGlide.ps1's On ...) ----------
  void On(Action a) { if (!refreshing) core.Do(a); }   // Refresh setting a box isn't a click
  void Toggle(ToggleButton b, Action<bool> set) { b.Checked += (s, e) => On(() => set(true)); b.Unchecked += (s, e) => On(() => set(false)); }
  void Picked(ToggleButton b, Action a) { b.Checked += (s, e) => On(a); }
  void Click(ButtonBase b, Action a) { b.Click += (s, e) => On(a); }
  void Click(Hyperlink h, Action a) { h.Click += (s, e) => On(a); }
  void Commit(TextBox t, Action<string> a) { t.LostFocus += (s, e) => On(() => a(t.Text)); }   // typed values apply when the box loses focus
  void OnEnter(TextBox t, Action<string> a) { t.KeyDown += (s, e) => { if (e.Key == Key.Return) On(() => a(t.Text)); }; }

  void Wire() {
    Toggle(MonToggle, core.SetMonitor);
    Toggle(PauseToggle, core.SetPaused);
    Toggle(DetachToggle, core.SetDetach);
    Toggle(WakeToggle, core.SetWake);
    Toggle(HpAutoToggle, core.SetHpAuto);
    Toggle(StartupToggle, core.SetStartup);
    Toggle(WizStartup, core.SetStartup);
    Picked(AFollow, () => core.SetAudio("follow")); Picked(ABoth, () => core.SetAudio("both")); Picked(AOff, () => core.SetAudio("off"));
    Picked(MFollow, () => core.SetMic("follow")); Picked(MAlways, () => core.SetMic("always")); Picked(MOff, () => core.SetMic("off"));
    Click(CableLink, core.OpenCablePage);
    Picked(HpMe, () => core.SetHp(core.Name)); Picked(HpPeer, () => core.SetHp(core.C.Peer));
    Vol.ValueChanged += (s, e) => On(() => core.SetVolume((int)Vol.Value));
    Click(SwitchNow, core.SwitchMonitor);
    Click(TestMon, core.TestMonitor);
    Click(ShowCode, core.ShowCode);
    Click(PairGo, () => core.PairEntered(CodeIn.Text)); OnEnter(CodeIn, core.PairEntered);
    Click(AddrGo, () => core.UseAddress(AddrIn.Text)); OnEnter(AddrIn, core.UseAddress);
    Commit(AddrSet, core.UseAddress);
    Click(Unpair, core.UnpairClick);
    Click(PairCancel, core.Unpair);
    Commit(LogPath, core.SetLog);
    Click(BrowseLog, () => {
      var d = new OpenFileDialog { Title = "Choose the Synergy log file", Filter = "Log files|*.log;*.txt|All files|*.*" };
      string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"synergy-dragon\logs");
      if (Directory.Exists(dir)) d.InitialDirectory = dir;
      if (d.ShowDialog(this) == true) core.SetLog(d.FileName);
    });
    Commit(Script, core.SetOnSwitch);
    Toggle(FilesToggle, core.SetFiles);
    Click(CancelFetch, core.CancelFetch);
    Click(OpenDrop, core.OpenDrop);
    Commit(FileLimit, core.SetFileLimit);
    Commit(HkPeer, core.SetHotkeyPeer); OnEnter(HkPeer, core.SetHotkeyPeer);
    Commit(HkMe, core.SetHotkeyMe); OnEnter(HkMe, core.SetHotkeyMe);
    Commit(PanicKey, core.SetPanicKey); OnEnter(PanicKey, core.SetPanicKey);
    Click(OpenLog, core.OpenLog);
    Click(CopyDiag, core.CopyDiagnostics);
    Click(PeerLog, () => Tell(core.GetPeerLog()));
    Click(UpdateLink, core.StartUpdate);
    Click(Help, core.OpenHelp);
    Picked(LayLeft, () => core.SetLayout("left")); Picked(LayRight, () => core.SetLayout("right"));
    Picked(LayUp, () => core.SetLayout("up")); Picked(LayDown, () => core.SetLayout("down"));
    Picked(KmMe, () => core.SetKmHost(core.Name)); Picked(KmPeer, () => core.SetKmHost(core.C.Peer));
    Toggle(LinkToggle, core.SetLink);
    Toggle(SvcToggle, w => Tell(core.ToggleAdmin(w, t => Ask(t, w))));
    Click(WizAdminGo, () => Tell(core.AdminSetup(true, t => Ask(t, true))));
    Toggle(GameToggle, core.SetGame);
    Toggle(LockToggle, core.SetLockSync);
    Speed.ValueChanged += (s, e) => On(() => core.SetLinkSpeed((int)Speed.Value));
    Click(WizNext, () => ShowWizard(core.S.Wiz >= 6 ? 0 : core.S.Wiz + 1));
    Click(WizBack, () => ShowWizard(core.S.Wiz - 1));
    Click(WizSkip, () => ShowWizard(0));
    Click(ShareGo, () => { if (core.Sharing) core.StopShare(); else OpenSharePicker(); });
    Click(ShareCancel, () => ShowIf(SharePick, false));
    Toggle(ShareCtl, core.SetShareControl);
    core.SharePickRequested += OpenSharePicker;   // the tray's "Share a window"
    // drag the other PC's screen around this one, like Windows' display settings
    BoxPeer.RenderTransform = new TranslateTransform(); BoxPeer.Cursor = Cursors.SizeAll;
    BoxPeer.MouseLeftButtonDown += (s, e) => { if (core.Paired) { drag = e.GetPosition(LayoutGrid); BoxPeer.CaptureMouse(); } };
    BoxPeer.MouseMove += (s, e) => {
      if (drag is not Point d) return;
      var p = e.GetPosition(LayoutGrid); var t = (TranslateTransform)BoxPeer.RenderTransform; t.X = p.X - d.X; t.Y = p.Y - d.Y;
    };
    BoxPeer.MouseLeftButtonUp += (s, e) => core.Do(DropPeer);
  }
  bool Ask(string text, bool on) {
    return MessageBox.Show(this, text, "DeskGlide: admin control", MessageBoxButton.OKCancel, on ? MessageBoxImage.Information : MessageBoxImage.Question) == MessageBoxResult.OK;
  }
  void Tell(string msg) { if (msg != null) MessageBox.Show(this, msg, "DeskGlide"); }

  // Share a window: the windows Alt+Tab would show, one row each (icon, title, app); a click shares it. Listed when opened,
  // not on every refresh. ponytail: a list instead of Windows' GraphicsCapturePicker: no COM window-owner dance, works the
  // same on Windows 10 and 11, and the other PC could ask for this list later.
  void OpenSharePicker() {
    if (core.Sharing) return;
    string text = core.ShareMenuText(out bool can);
    if (!can) { Tell(text + "."); return; }
    ShareList.Children.Clear();
    foreach (var w in Share.Windows()) {
      var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
      var ic = new System.Windows.Controls.Image { Width = 16, Height = 16, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Top };
      try { var h = Share.Icon(w.Hwnd); if (h != IntPtr.Zero) ic.Source = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16)); } catch { }
      var t = new StackPanel(); Grid.SetColumn(t, 1);
      t.Children.Add(new TextBlock { Text = w.Title, TextTrimming = TextTrimming.CharacterEllipsis });
      if (w.Process != "") t.Children.Add(Styled(new TextBlock { Text = w.Process }, "Sub"));
      g.Children.Add(ic); g.Children.Add(t);
      var b = Styled(new Button { Content = g, HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = w.Title }, "WinRow");
      IntPtr hw = w.Hwnd; Click(b, () => { ShowIf(SharePick, false); Tell(core.StartShare(hw)); });
      ShareList.Children.Add(b);
    }
    if (ShareList.Children.Count == 0) ShareList.Children.Add(Styled(new TextBlock { Text = "No windows to share. Open the app you want to show first.", Margin = new Thickness(10, 8, 10, 8) }, "Sub"));
    ShowIf(SharePick, true); ShareCard.BringIntoView();
  }

  void DropPeer() {   // the side of this PC's box where the other box was let go
    if (drag == null) return;
    drag = null; BoxPeer.ReleaseMouseCapture();
    var p = BoxPeer.TranslatePoint(new Point(BoxPeer.ActualWidth / 2, BoxPeer.ActualHeight / 2), LayoutGrid);
    var me = BoxMe.TranslatePoint(new Point(BoxMe.ActualWidth / 2, BoxMe.ActualHeight / 2), LayoutGrid);
    var t = (TranslateTransform)BoxPeer.RenderTransform; t.X = 0; t.Y = 0;
    double dx = p.X - me.X, dy = p.Y - me.Y;
    core.SetLayout(Math.Abs(dx) >= Math.Abs(dy) ? (dx < 0 ? "left" : "right") : (dy < 0 ? "up" : "down"));
  }

  void ShowWizard(int step) {
    var S = core.S; S.Wiz = step; bool inWiz = step > 0;
    foreach (var (panel, wiz, main) in new (FrameworkElement, Border, Border)[] { (PairPanel, PairHostWiz, PairHostMain), (HpPanel, HpHostWiz, HpHostMain), (KmPanel, KmHostWiz, KmHostMain) }) {
      var to = inWiz ? wiz : main;   // the setup guide borrows these from the cards
      if (panel.Parent != to) { ((Border)panel.Parent).Child = null; to.Child = panel; }
    }
    ShowIf(Wiz, inWiz); ShowIf(Main, !inWiz);
    if (!inWiz) { S.WizDone = true; return; }
    var pages = new[] { W1, W2, W3, W4, W5, W6 }; var dots = new[] { D1, D2, D3, D4, D5, D6 };
    for (int i = 1; i <= 6; i++) { ShowIf(pages[i - 1], i == step); dots[i - 1].SetResourceReference(System.Windows.Shapes.Shape.FillProperty, i <= step ? "Accent" : "Line2"); }
    WizBack.Visibility = step > 1 ? Visibility.Visible : Visibility.Hidden;
    WizSkip.Visibility = step < 6 ? Visibility.Visible : Visibility.Hidden;
    WizNext.Content = step == 1 ? "Get started" : step == 6 ? "Finish" : "Next";
    WizStep.Text = "Step " + step + " of 6";
  }

  // ---------- theme: follows Windows' app theme, live (or --theme light/dark) ----------
  void ApplyTheme() {
    bool d = !string.IsNullOrEmpty(core.O.Theme) ? Ps.Eq(core.O.Theme, "dark")
      : Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int v && v == 0;
    if (d == dark) return;
    dark = d; var bc = new BrushConverter();
    foreach (var kv in d ? Dark : Light) Resources[kv.Key] = bc.ConvertFromString(kv.Value);
    Dg.DarkTitle(new WindowInteropHelper(this).Handle, d);
  }
  Brush B(string k) { return (Brush)Resources[k]; }
  static void ShowIf(UIElement e, bool c) { e.Visibility = c ? Visibility.Visible : Visibility.Collapsed; }
  static void Put(TextBox t, string v) { if (!t.IsKeyboardFocused) t.Text = v; }   // not while the user types in it
  static T Styled<T>(T e, string style) where T : FrameworkElement { e.SetResourceReference(StyleProperty, style); return e; }

  // ---------- refresh (DeskGlide.ps1's Update-Ui) ----------
  public void Refresh() {
    if (!IsVisible || refreshing) return;   // hidden: nothing to draw, so it costs nothing
    refreshing = true;
    try { Fill(); } catch (Exception e) { core.Say("Window: " + e.Message, "error"); } finally { refreshing = false; }
  }

  void Fill() {
    ApplyTheme();
    var C = core.C; var S = core.S; string me = core.Name, peer = core.PeerLabel;
    bool online = core.PeerOnline, paired = core.Paired, pairing = core.Pairing;
    const string tick = "\uE73E", wait = "\uE712";   // Segoe Fluent Icons: check mark, clock

    // header
    Logo.Source = logos[S.IconState];
    Heading.Text = S.Key == null ? "Not paired" : pairing ? "Pairing..." : online ? "Connected to " + peer : "Looking for " + peer + "...";
    string mouse = S.Active == "me" ? "The mouse is on this PC (" + me + ")." : S.Active == "peer" ? "The mouse is on " + (paired ? peer : S.ActiveName) + "."
      : C.Link ? "Waiting for keyboard and mouse sharing to connect." : "Waiting for Synergy to report where the mouse is.";
    Sub.Text = C.Paused ? "Paused: the monitor and sound stay as they are. " + mouse : S.Key == null ? "Pair with your other PC to get started."
      : pairing ? "Waiting for the other PC..." : !online ? "Make sure " + peer + " is on, running DeskGlide, and on the same network (or set its address in Settings)." : mouse;
    Dot.Fill = B(C.Paused || S.Key == null ? "Fg2" : online ? "Good" : "Warn");

    // layout
    var L = core.CurrentLayout(); var lay = L.Show; string dir = (lay?.Dir ?? "").ToLowerInvariant();
    BoxMeName.Text = me; BoxMeTag.Text = "This PC" + (S.Active == "me" ? "  -  mouse" : "");
    BoxMe.BorderBrush = B("Accent"); BoxMe.Background = B(S.Active == "me" ? "AccentSoft" : "Inset");
    ShowIf(BoxPeer, paired); ShowIf(LayEdit, paired);
    if (drag == null) {
      var (row, col) = dir switch { "left" => (1, 0), "up" => (0, 1), "down" => (2, 1), _ => (1, 2) };
      Grid.SetRow(BoxPeer, row); Grid.SetColumn(BoxPeer, col);
    }
    BoxPeerName.Text = peer; BoxPeerTag.Text = S.Active == "peer" ? "mouse" : lay == null ? "drag me" : "";
    BoxPeer.Background = B(S.Active == "peer" ? "AccentSoft" : "Inset");
    LayLabel.Text = "Where is " + peer + "?";
    LayLeft.IsChecked = dir == "left"; LayRight.IsChecked = dir == "right"; LayUp.IsChecked = dir == "up"; LayDown.IsChecked = dir == "down";
    string edge = dir switch { "left" => "LEFT", "right" => "RIGHT", "up" => "TOP", _ => "BOTTOM" };
    LayoutCap.Text = !paired ? "Pair with your other PC to place its screen." : lay != null ? "Move the mouse off the " + edge + " edge of " + me + " to reach " + peer + "."
      : "Drag " + peer + "'s screen to the side of this PC where it sits, or pick a side below.";
    bool differs = !C.Link && L.Own != null && L.Syn != null && !Ps.Eq(L.Syn.Dir, L.Own.Dir);
    LayoutMsg.Text = differs ? "Synergy's layout differs. Turn on keyboard and mouse sharing to use this one." : ""; ShowIf(LayoutMsg, differs);

    // monitor
    MonToggle.IsChecked = C.Monitor;
    BuildMonRows();
    foreach (var m in S.Mons) {
      var r = monRows[m.Id]; r.Cb.IsChecked = !C.MonOff.Any(x => Ps.Eq(x, m.Id));
      r.Me.Text = me + " (this PC)"; r.MeIn.Text = Rules.InputName(C.InputOverride != 0 ? C.InputOverride : C.Inputs.GetValueOrDefault(m.Id));
      r.Peer.Text = peer; r.PeerIn.Text = paired ? Rules.InputName(Rules.PeerInputOf(S.PeerInputs, S.PeerInput, m.Id)) : "not paired";
    }
    SwitchNow.IsEnabled = core.SwitchPlan().Count > 0;
    SwitchNow.ToolTip = "Show " + peer + " on the monitor now";
    MonMsg.Text = S.MonMsg; MonMsg.Foreground = B(S.MonErr ? "Bad" : "Fg2"); ShowIf(MonMsg, S.MonMsg != "");

    // keyboard & mouse
    KmMe.Content = me; KmPeer.Content = peer; KmPeer.IsEnabled = paired;
    KmMe.IsChecked = Ps.Eq(C.KmHost, me); KmPeer.IsChecked = paired && Ps.Eq(C.KmHost, C.Peer);
    LinkToggle.IsChecked = C.Link; var l = S.Link; bool up = l != null && l.Up;
    LinkWhy.Text = Rules.LinkStatus(me, C, paired, online, S.PeerVer, l, S.Synergy, S.Svc);
    bool svcOn = Rules.SvcOn(S.Svc);
    LinkDot.Fill = B((up && !S.Synergy && string.IsNullOrEmpty(l.InjectError)) || (svcOn && S.Svc["up"] == "1" && !Ps.Eq(C.KmHost, me)) ? "Good" : C.Link ? "Warn" : "Fg2");
    ShowIf(LinkStats, up); var tips = new List<string>();
    if (up) {
      LinkStats.Inlines.Clear();
      if (l.Rtt >= 0) {
        string q = Rules.LinkQuality(l.Rtt, l.Jitter, l.Loss);
        LinkStats.Inlines.Add(new Run(q) { FontWeight = FontWeights.SemiBold, Foreground = B(q == "Good" ? "Good" : q == "Fair" ? "Warn" : "Bad") });
        LinkStats.Inlines.Add(new Run(string.Format("   Latency (round trip) {0:0.0} ms   Jitter {1:0.0} ms   Packet loss {2:0.#}%", l.Rtt, l.Jitter, l.Loss)));
        if (q == "Poor") tips.Add("Use a direct Ethernet cable or your home router instead of a phone hotspot for the best experience.");
      } else LinkStats.Inlines.Add(new Run("Measuring the connection..."));
      if (l.Wireless && S.Psave) tips.Add("Your Wi-Fi saves power between packets; for smoother control set Power mode to Best performance or use a cable.");
    }
    if (S.AdminPend != null && (DateTime.UtcNow - S.AdminPend.At).TotalMinutes < 3) tips.Add("Admin control on " + peer + ": check that it shows " + S.AdminPend.Check + ", then confirm there.");
    LinkTip.Text = string.Join("\n", tips); ShowIf(LinkTip, tips.Count > 0);
    ShowIf(LinkMore, C.Link);
    if (S.SpeedAt == null && Speed.Value != C.LinkSpeed) Speed.Value = C.LinkSpeed;
    SpeedPct.Text = C.LinkSpeed + "%";
    GameToggle.IsChecked = C.Game; LockToggle.IsChecked = C.LockSync;
    bool busy = core.AdminBusy;
    SvcToggle.IsChecked = busy ? S.AdminWant : svcOn; SvcToggle.IsEnabled = svcOn || !Ps.Eq(C.KmHost, me);
    SvcWhy.Text = Rules.AdminStatus(me, C, S.Svc, core.AdminInstalled, busy, S.AdminWant, S.AdminKey != null);
    ShowIf(WizAdmin, C.KmHost != "" && !Ps.Eq(C.KmHost, me) && !svcOn);

    // health
    var hs = Rules.Health(me, C, S, paired, online, DateTime.UtcNow, core.AdminInstalled, busy);
    while (healthRows.Count < hs.Count) AddHealthRow();
    for (int i = 0; i < healthRows.Count; i++) {
      var r = healthRows[i]; bool has = i < hs.Count; ShowIf(r.G, has); if (!has) continue;
      var h = hs[i];
      r.Dot.Fill = B(h.Color == "good" ? "Good" : h.Color == "warn" ? "Warn" : h.Color == "bad" ? "Bad" : "Fg2");
      r.Area.Text = h.Area; r.Text.Text = h.Text; r.G.ToolTip = h.Detail != "" ? h.Detail : null;
      r.FixId = h.Fix; r.Fix.Content = h.FixText; ShowIf(r.Fix, h.Fix != null);
    }

    // sound
    AFollow.IsChecked = Ps.Eq(C.Audio, "follow"); ABoth.IsChecked = Ps.Eq(C.Audio, "both"); AOff.IsChecked = Ps.Eq(C.Audio, "off");
    HpMe.Content = me; HpPeer.Content = peer; HpPeer.IsEnabled = paired;
    HpMe.IsChecked = Ps.Eq(C.Hp, me); HpPeer.IsChecked = paired && Ps.Eq(C.Hp, C.Peer); HpAutoToggle.IsChecked = C.HpAuto;
    VolLabel.Text = "Volume of " + (Ps.Eq(C.Hp, me) ? peer : paired && Ps.Eq(C.Hp, C.Peer) ? "this PC" : "the other PC");
    if (S.VolAt == null && Vol.Value != C.Vol) Vol.Value = C.Vol;
    VolPct.Text = C.Vol + "%";
    AudioWhy.Text = core.AudioText();
    AudioDot.Fill = B(Dg.SendMode == Dg.Sound || Dg.RecvMode == Dg.Sound ? "Good" : "Fg2");

    // update (footer)
    UpdateText.Text = core.UpdateText(); UpdateLink.IsEnabled = S.Newer != null && S.Upd == null;
    PeerLogText.Text = !paired ? "" : core.PeerLogBusy ? "Getting " + peer + "'s log..." : "Get " + peer + "'s log"; PeerLogGap.Text = paired ? "     " : "";
    PeerLog.IsEnabled = !core.PeerLogBusy;

    // files
    FilesToggle.IsChecked = C.Files; bool fetching = Files.Status == "busy";
    FileMsg.Text = core.FilesText(); FileMsg.Foreground = B(S.FileErr ? "Bad" : "Fg");
    ShowIf(FileBar, fetching); ShowIf(CancelBox, fetching);
    if (fetching && Files.Total > 0) FileBar.Value = (double)Files.Done / Files.Total;

    // microphone
    MFollow.IsChecked = Ps.Eq(C.Mic, "follow"); MAlways.IsChecked = Ps.Eq(C.Mic, "always"); MOff.IsChecked = Ps.Eq(C.Mic, "off");
    MicWhy.Text = Rules.MicStatus(me, C, paired, online, S.Active, S.PeerVer, S.PeerCable, S.Cable);
    MicDot.Fill = B(Dg.SendMode == Dg.Mic || Dg.RecvMode == Dg.Mic ? "Good" : "Fg2");
    ShowIf(CableRow, !Ps.Eq(C.Mic, "off") && paired && ((Ps.Eq(C.Hp, C.Peer) && S.Cable < 0) || (Ps.Eq(C.Hp, me) && !S.PeerCable)));

    // share a window
    string shText = core.ShareMenuText(out bool shCan);
    ShareIntro.Text = "Show one window of this PC in a window on " + peer + ", live, and use it there with its mouse and keyboard. The monitor doesn't switch.";
    ShareGo.Content = core.Sharing ? "Stop sharing" : "Share a window..."; ShareGo.IsEnabled = shCan;
    ShareMsg.Text = core.Sharing ? "Sharing \u201c" + Share.Short(S.MyShare.T, 60) + "\u201d. " + core.ShareStatus
      : shCan ? "" : !paired ? "Pair with your other PC first." : !online ? peer + " isn't connected."
      : peer + " needs a newer DeskGlide 6 to show shared windows. Update DeskGlide there.";
    ShowIf(ShareMsg, ShareMsg.Text != ""); if (!shCan || core.Sharing) ShowIf(SharePick, false);
    SharePickLabel.Text = "Pick the window to show on " + peer;
    ShareCtl.IsChecked = C.ShareControl; ShareCtlText.Text = "Let " + peer + " control the shared window";

    // pairing
    double waited = (DateTime.UtcNow - S.PairStart).TotalSeconds;
    ShowIf(PairedBox, paired); PairedText.Text = "Paired with " + peer;
    Unpair.Content = core.UnpairArmed ? "Click again to unpair" : "Unpair";
    ShowIf(PairPanel, S.Wiz != 0 || !paired);
    ShowIf(PairChoose, !paired); ShowIf(PairIntro, S.Key == null); ShowIf(ShowCode, S.Key == null);
    ShowIf(CodeBox, pairing && S.Code != ""); Code.Text = S.Code;
    MyAddrs.Text = S.MyAddrs != "" ? "If the other PC can't find this one, type one of these addresses there:\n" + S.MyAddrs : "";
    ShowIf(EntryBox, S.Code == "");
    ShowIf(AddrRow, pairing && S.Code == "" && (waited > 10 || C.PeerAddress != ""));
    ShowIf(PairBusy, pairing); ShowIf(PairCancel, pairing);
    PairMsg.Text = S.PairErr != "" ? S.PairErr : paired ? "\u2713  Paired with " + peer + "." : S.Key == null ? ""
      : S.Code != "" ? "Type this code on the other PC. Waiting for it..." + (waited > 30 ? " Still waiting: check the code, and that Windows Firewall allows DeskGlide on private networks." : "")
      : waited > 10 ? "Can't find the other PC on this network. If the PCs are on different networks (Tailscale, ZeroTier, a cable), type the other PC's address below."
      : "Looking for the other PC...";
    PairMsg.Foreground = B(S.PairErr != "" ? "Bad" : paired ? "Good" : "Fg");
    if (S.AddrErr != "") { PairMsg.Text = S.AddrErr; PairMsg.Foreground = B("Bad"); }

    // settings
    bool startup = core.StartupOn;
    StartupToggle.IsChecked = startup; WizStartup.IsChecked = startup; PauseToggle.IsChecked = C.Paused; DetachToggle.IsChecked = C.Detach; WakeToggle.IsChecked = C.Wake;
    HkMsg.Text = S.HkErr != "" ? S.HkErr : "The mouse stays where it is."; HkMsg.Foreground = B(S.HkErr != "" ? "Bad" : "Fg2");
    Put(LogPath, C.SynergyLog); Put(AddrSet, C.PeerAddress); Put(Script, C.OnSwitch); Put(HkPeer, C.HotkeyPeer); Put(HkMe, C.HotkeyMe);
    Put(FileLimit, C.FileLimitMB.ToString()); Put(PanicKey, C.PanicKey);
    RoleText.Text = C.Link ? "Not used: DeskGlide shares the keyboard and mouse itself." : S.Server ? "This PC is the Synergy server. Log: " + S.Log
      : C.SynergyLog != "" && !File.Exists(C.SynergyLog) ? "This file doesn't exist." : "This PC is a Synergy client." + (C.SynergyLog == "" ? " Empty means Synergy 3's log." : "");
    AddrHint.Text = S.AddrErr != "" ? S.AddrErr : C.PeerAddress != "" && S.FixedIp == null ? "Can't find " + C.PeerAddress + " yet." : "Only for PCs on different networks. Filled in once connected.";
    AddrHint.Foreground = B(S.AddrErr != "" ? "Bad" : "Fg2");

    // setup guide
    if (S.Wiz != 0) {
      WizNext.IsEnabled = S.Wiz != 2 || paired;
      int mi = core.MyInput, pi = S.PeerInput;
      WMeName.Text = me + " (this PC)"; WMeInput.Text = mi != 0 ? Rules.InputName(mi) : "waiting...";
      WPeerName.Text = peer; WPeerInput.Text = pi != 0 ? Rules.InputName(pi) : "waiting...";
      MeTick.Text = mi != 0 ? tick : wait; MeTick.Foreground = B(mi != 0 ? "Good" : "Fg2");
      PeerTick.Text = pi != 0 ? tick : wait; PeerTick.Foreground = B(pi != 0 ? "Good" : "Fg2");
      W3Msg.Text = mi != 0 && pi != 0 ? "Both inputs learned. The monitor now follows your mouse." : mi == 0 ? "Move the mouse to this PC and wait a few seconds."
        : "Now move the mouse to " + peer + ". If the screen doesn't follow, press the monitor's input button.";
      string hp = C.Hp != "" ? "Headphones: on " + (Ps.Eq(C.Hp, me) ? "this PC" : C.Hp) + "." : "Headphones: not set. Choose them in the Sound card any time.";
      string km = C.KmHost != "" ? "Keyboard and mouse: plugged into " + (Ps.Eq(C.KmHost, me) ? "this PC" : C.KmHost) + ", shared " + (C.Link ? "by DeskGlide" : "by Synergy") + "."
        : "Keyboard and mouse: not set. Choose in the Keyboard & mouse card.";
      Summary.Text = (paired ? "Paired with " + peer + "." : "Not paired yet. Pair in the Pairing card.") + "\n" + km
        + "\nMonitor: this PC on " + Rules.InputName(mi) + ", " + peer + " on " + Rules.InputName(pi) + ".\n" + hp;
    }
  }

  void AddHealthRow() {   // a line of the Health card: dot, area, short text, and a fix button under it when there is one
    var r = new HRow { G = new Grid { Margin = new Thickness(0, 6, 0, 0), Background = System.Windows.Media.Brushes.Transparent } };   // transparent: the tooltip shows anywhere on the line
    r.G.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); r.G.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(134) }); r.G.ColumnDefinitions.Add(new ColumnDefinition());
    r.G.RowDefinitions.Add(new RowDefinition()); r.G.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
    r.Dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 6, 10, 0), VerticalAlignment = VerticalAlignment.Top };
    r.Area = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
    r.Text = Styled(new TextBlock { Margin = new Thickness(0, 1.5, 0, 0) }, "Sub");
    r.Fix = new Button { Padding = new Thickness(10, 2, 10, 3), FontSize = 12.5, Margin = new Thickness(0, 5, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
    Grid.SetColumn(r.Area, 1); Grid.SetColumn(r.Text, 2); Grid.SetColumn(r.Fix, 1); Grid.SetColumnSpan(r.Fix, 2); Grid.SetRow(r.Fix, 1);
    r.G.Children.Add(r.Dot); r.G.Children.Add(r.Area); r.G.Children.Add(r.Text); r.G.Children.Add(r.Fix);
    r.Fix.Click += (s, e) => On(() => RunFix(r.FixId));
    HealthList.Children.Add(r.G); healthRows.Add(r);
  }
  void RunFix(string id) {   // Rules.Health's fixes
    switch (id) {
      case "wake": core.WakePeer(); break;
      case "firewall": Tell(core.OpenFirewall()); break;
      case "monitor": core.SetMonitor(true); break;
      case "cable": core.OpenCablePage(); break;
      case "update": core.StartUpdate(); break;
    }
  }

  void BuildMonRows() {   // one row per monitor in the Monitor card, rebuilt when the monitors change
    string sig = string.Join(",", core.S.Mons.Select(m => m.Id + "=" + m.Name));
    if (sig == monSig) return;
    monSig = sig; MonList.Children.Clear(); monRows.Clear();
    foreach (var m in core.S.Mons) {
      var box = Styled(new Border { Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8) }, "InsetBox");
      var sp = new StackPanel(); box.Child = sp;
      var head = new StackPanel();
      head.Children.Add(new TextBlock { Text = m.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
      head.Children.Add(Styled(new TextBlock { Text = "Switch with the mouse" }, "Sub"));
      var cb = Styled(new CheckBox { Content = head, ToolTip = "Switch this monitor with the mouse" }, "Switch");
      string id = m.Id; cb.Click += (s, e) => core.Do(() => core.SetMonitorSwitches(id, cb.IsChecked == true));
      sp.Children.Add(cb);
      var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
      g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
      var row = new MonRow { Cb = cb };
      for (int i = 0; i < 2; i++) {
        g.RowDefinitions.Add(new RowDefinition());
        var a = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, i * 4, 0, 0) };
        var b = new TextBlock { FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, i * 4, 0, 0) };
        Grid.SetRow(a, i); Grid.SetRow(b, i); Grid.SetColumn(b, 1); g.Children.Add(a); g.Children.Add(b);
        if (i == 0) { row.Me = a; row.MeIn = b; } else { row.Peer = a; row.PeerIn = b; }
      }
      sp.Children.Add(g); MonList.Children.Add(box); monRows[m.Id] = row;
    }
  }

  // --shot: the window's content rendered off screen, under a title bar drawn like Windows 11's
  public void SaveShot(string path) {
    var root = (Panel)Content; root.Background = Background;
    int w = (int)root.ActualWidth, h = (int)root.ActualHeight;
    var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rtb.Render(root);
    var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
    using var ms = new MemoryStream(); enc.Save(ms);
    using var body = System.Drawing.Image.FromStream(ms);
    const int bar = 32;
    using var bmp = new Bitmap(w, h + bar);
    using (var g = Graphics.FromImage(bmp)) {
      g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; g.SmoothingMode = SmoothingMode.AntiAlias;
      g.Clear(ColorTranslator.FromHtml(dark == true ? "#202020" : "#F3F3F3")); g.DrawImage(body, 0, bar, w, h);
      using (var ic = Dg.DrawIcon(16, 0)) g.DrawImage(ic, 10, 8);
      using var fb = new SolidBrush(ColorTranslator.FromHtml(dark == true ? "#FFFFFF" : "#1B1B1B"));
      using var font = new Font("Segoe UI", 9); using var glyphs = new Font("Segoe Fluent Icons", 7.5f);
      g.DrawString("DeskGlide", font, fb, 34, 8);
      int i = 0; foreach (char c in "\uE8BB\uE922\uE921") g.DrawString(c.ToString(), glyphs, fb, w - 30 - 46 * i++, 11);   // close, maximize, minimize
    }
    bmp.Save(path, ImageFormat.Png);
  }
}
