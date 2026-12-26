using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Brush = System.Windows.Media.Brush;
using Point = System.Windows.Point;

namespace DeskGlide;

// The window (DeskGlide.ps1's New-Window, Update-Ui and their handlers), bound to AppCore by hand. Each user action goes
// through core.Do, which refreshes the window; the tick refreshes it twice a second too (core.Updated), only while visible.
public partial class MainWindow : Window {
  readonly AppCore core; readonly bool tray;   // tray: closing hides the window; without one (--console) it quits
  readonly (RadioButton Nav, FrameworkElement Page)[] pages;
  bool refreshing; string theme; bool told; Point? drag; Point held; bool moved, placed; double deskWidth; string monSig, healthSig;
  readonly Dictionary<string, MonRow> monRows = new();
  class MonRow { public CheckBox Cb; public TextBlock Me, MeIn, Peer, PeerIn; }
  readonly List<HRow> healthRows = new();
  class HRow { public DockPanel G; public Button Tile; public TextBlock Icon, Area, Text; public Button Fix; public string FixId; }
  readonly List<(TextBlock Mark, TextBlock Name)> wizSteps = new();

  // Neutral greys and black or white controls. Mouse, the logo's blue, is only the screen that has the mouse. Text is 4.5:1 or
  // better on every surface it is used on, the borders of boxes and switches (Line2) 3:1: SelfTest/WindowChecks.cs.
  internal static readonly Dictionary<string, string> Light = new() {
    ["Bg"] = "#ECEDEF", ["NavOn"] = "#FFFFFF", ["Card"] = "#FFFFFF", ["Line"] = "#ECEDEF", ["Line2"] = "#85898F", ["Inset"] = "#F1F2F4", ["Fg"] = "#17181B", ["Fg2"] = "#55585E",
    ["Btn"] = "#DFE1E4", ["Hover"] = "#0F17181B", ["Field"] = "#FFFFFF", ["Accent"] = "#17181B", ["AccentFg"] = "#FFFFFF", ["Mouse"] = "#1B58DB", ["OnMouse"] = "#FFFFFF",
    ["Good"] = "#0F7B0F", ["Warn"] = "#925600", ["Bad"] = "#C42B1C" };
  internal static readonly Dictionary<string, string> Dark = new() {
    ["Bg"] = "#141517", ["NavOn"] = "#26282B", ["Card"] = "#1F2124", ["Line"] = "#2E3034", ["Line2"] = "#7D8289", ["Inset"] = "#151618", ["Fg"] = "#F3F4F5", ["Fg2"] = "#AFB3B9",
    ["Btn"] = "#35383C", ["Hover"] = "#14FFFFFF", ["Field"] = "#17181A", ["Accent"] = "#F3F4F5", ["AccentFg"] = "#17181B", ["Mouse"] = "#1F5FE6", ["OnMouse"] = "#FFFFFF",
    ["Good"] = "#6CCB5F", ["Warn"] = "#F2C14B", ["Bad"] = "#FF99A4" };

  public MainWindow(AppCore core, bool tray, bool shot = false) {
    this.core = core; this.tray = tray;
    InitializeComponent();
    pages = new (RadioButton, FrameworkElement)[] { (NHome, PHome), (NKeys, PKeys), (NMon, PMon), (NSound, PSound), (NFiles, PFiles), (NPair, PPair), (NSet, PSet), (NHelp, PHelp) };
    System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(this);   // typing works under the WinForms message loop
    if (!shot) { var wa = SystemParameters.WorkArea; MinWidth = Math.Min(MinWidth, wa.Width); MinHeight = Math.Min(MinHeight, wa.Height); Width = Math.Min(Width, wa.Width); Height = Math.Min(Height, wa.Height); }   // small or scaled screens
    new WindowInteropHelper(this).EnsureHandle();
    using (var br = Dg.Brand()) Logo.Source = WizLogo.Source = BitmapFrame.Create(br, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    Ver.Text = "DeskGlide " + AppCore.Version + " on " + core.Name + (core.O.DryRun ? " (dry run)" : "");
    if (shot) { WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = 0; ShowActivated = false; ShowInTaskbar = false; }   // drawn off screen, never takes focus
    foreach (string step in new[] { "Welcome", "Privacy and permissions", "Pair the PCs", "Keyboard and mouse", "Monitor", "Headphones", "Done" }) {
      var row = new StackPanel { Orientation = Orientation.Horizontal };
      var mark = new TextBlock { Width = 28, VerticalAlignment = VerticalAlignment.Center }; var name = new TextBlock { Text = step };
      row.Children.Add(mark); row.Children.Add(name); WizSteps.Children.Add(new Border { Child = row, Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 2), CornerRadius = new CornerRadius(8) }); wizSteps.Add((mark, name));
    }
    Wire();
    Closing += (s, e) => { if (this.tray) { e.Cancel = true; Hide(); if (core.S.Wiz != 0 && !told) { told = true; core.Say("Setup isn't finished. DeskGlide is still here: double-click this icon to go on, or right-click it to quit.", "info"); } } else System.Windows.Forms.Application.Exit(); };   // the tray's Quit ends DeskGlide
    ApplyTheme();
  }

  public void ShowWindow() {
    var S = core.S;
    // the setup guide until it is done, from where it stopped. Paired before there was a page to agree to: that page
    int at = !core.Agreed ? (core.NeedsSetup ? 1 : 2) : !core.NeedsSetup ? 0 : core.Paired ? 4 : 3;
    if (S.Wiz == 0 && at != 0) ShowWizard(at);
    Show();
    if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
    if (ShowActivated) Activate();
    Refresh();
  }

  void ShowPage(RadioButton nav) {
    foreach (var (n, page) in pages) {
      ShowIf(page, n == nav);
      if (n == nav && IsVisible && ShowActivated && SystemParameters.ClientAreaAnimation)   // the new page comes in: Windows' "Animation effects"
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
    Scroller.ScrollToTop(); Refresh();
  }
  // --shot --page: a page by the start of its name, or a step of the setup guide by its number
  public void ShowPage(string name) {
    if (int.TryParse(name, out int step)) { ShowWizard(step); Refresh(); return; }
    if (core.S.Wiz != 0) ShowWizard(0);
    foreach (var (n, _) in pages) if (((string)n.Content).StartsWith(name, StringComparison.OrdinalIgnoreCase)) n.IsChecked = true;
  }

  // ---------- user actions (DeskGlide.ps1's On ...) ----------
  void On(Action a) { if (!refreshing) core.Do(a); }   // Refresh setting a box isn't a click
  void Toggle(ToggleButton b, Action<bool> set) { b.Checked += (s, e) => On(() => set(true)); b.Unchecked += (s, e) => On(() => set(false)); }
  void Picked(ToggleButton b, Action a) { b.Checked += (s, e) => On(a); }
  void Click(ButtonBase b, Action a) { b.Click += (s, e) => On(a); }
  void Click(Hyperlink h, Action a) { h.Click += (s, e) => On(a); }
  void Commit(TextBox t, Action<string> a) {   // typed values apply when the box loses focus; not touched: nothing to apply (it may have changed underneath)
    string was = null; t.GotFocus += (s, e) => was = t.Text; t.LostFocus += (s, e) => { if (t.Text != was) On(() => a(t.Text)); };
  }
  void OnEnter(TextBox t, Action<string> a) { t.KeyDown += (s, e) => { if (e.Key == Key.Return) On(() => a(t.Text)); }; }

  void Wire() {
    foreach (var (n, _) in pages) n.Checked += (s, e) => ShowPage(n);
    ShowPage(NHome);
    Click(GoPair, () => NPair.IsChecked = true);
    Click(SwitchHome, core.SwitchMonitor);
    Toggle(MonToggle, core.SetMonitor);
    Toggle(PauseToggle, core.SetPaused);
    Toggle(DetachToggle, core.SetDetach);
    Toggle(WakeToggle, core.SetWake);
    Toggle(AlertToggle, core.SetAlerts);
    Toggle(AwakeToggle, core.SetKeepAwake);
    Toggle(StayToggle, core.SetStay);
    Click(OpenCenter, core.TogglePanel);
    Toggle(HpAutoToggle, core.SetHpAuto);
    Toggle(StartupToggle, core.SetStartup);
    Toggle(WizStartup, core.SetStartup);
    Picked(AFollow, () => core.SetAudio("follow")); Picked(ABoth, () => core.SetAudio("both")); Picked(AOff, () => core.SetAudio("off"));
    Picked(MFollow, () => core.SetMic("follow")); Picked(MAlways, () => core.SetMic("always")); Picked(MOff, () => core.SetMic("off"));
    Click(CableLink, core.OpenCablePage);
    Picked(HpMe, () => core.SetHp(core.Name)); Picked(HpPeer, () => core.SetHp(core.C.Peer));
    Vol.ValueChanged += (s, e) => On(() => core.SetVolume((int)Vol.Value));
    Click(SwitchNow, core.SwitchMonitor);
    Click(TestMon, core.CheckMonitor); Click(TrySwitch, core.TrySwitch); Click(CopyCheck, core.CopyCheck); Click(OpenMons, core.OpenMonitors);
    Click(ShowCode, core.ShowCode);
    Click(PairGo, () => core.PairEntered(CodeIn.Text)); OnEnter(CodeIn, core.PairEntered);
    Click(AddrGo, () => core.UseAddress(AddrIn.Text)); OnEnter(AddrIn, core.UseAddress);
    Commit(AddrSet, core.UseAddress);
    foreach (var t in new[] { AddrIn, AddrSet }) t.GotFocus += (s, e) => core.S.AddrErr = "";   // typing again: the old error goes
    Click(Unpair, core.UnpairClick);
    Click(PairCancel, core.Unpair);
    Commit(LogPath, core.SetLog);
    Click(BrowseLog, () => {
      var d = new OpenFileDialog { Title = "Choose the sharing app's log file", Filter = "Log files|*.log;*.txt|All files|*.*" };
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
    Commit(HkStay, core.SetHotkeyStay); OnEnter(HkStay, core.SetHotkeyStay);
    Commit(HkPanel, core.SetHotkeyPanel); OnEnter(HkPanel, core.SetHotkeyPanel);
    Commit(HkMedia, core.SetHotkeyMedia); OnEnter(HkMedia, core.SetHotkeyMedia);
    Commit(PanicKey, core.SetPanicKey); OnEnter(PanicKey, core.SetPanicKey);
    Click(OpenLog, core.OpenLog);
    Click(CopyDiag, core.CopyDiagnostics);
    Click(PeerLog, () => Tell(core.GetPeerLog()));
    Click(UpdateLink, core.StartUpdate);
    Click(Help, core.OpenHelp);
    Click(Privacy, core.OpenPrivacy);
    if (Install.Packaged) { ShowIf(SvcRow, false); ShowIf(CableLinkRow, false); }   // the Store version: no service, no links to drivers
    Picked(LayLeft, () => core.SetLayout("left")); Picked(LayRight, () => core.SetLayout("right"));
    Picked(LayUp, () => core.SetLayout("up")); Picked(LayDown, () => core.SetLayout("down"));
    Picked(KmMe, () => core.SetKmHost(core.Name)); Picked(KmPeer, () => core.SetKmHost(core.C.Peer));
    Toggle(LinkToggle, core.SetLink);
    Toggle(SvcToggle, w => Tell(core.ToggleAdmin(w, t => Ask(t, w))));
    Click(WizAdminGo, () => Tell(core.AdminSetup(true, t => Ask(t, true))));
    Toggle(GameToggle, core.SetGame);
    Toggle(LockToggle, core.SetLockSync);
    Speed.ValueChanged += (s, e) => On(() => core.SetLinkSpeed((int)Speed.Value));
    Click(WizNext, () => {
      bool asked = core.S.Wiz == 2 && !core.Agreed; if (asked) core.Agree();
      ShowWizard(core.S.Wiz >= 7 || (asked && core.Paired) ? 0 : core.S.Wiz + 1);   // paired already: straight to the window
    });
    Click(WizBack, () => ShowWizard(core.S.Wiz - 1));
    Click(WizSkip, () => { if (core.Agreed) ShowWizard(0); else if (MessageBox.Show(this, "DeskGlide can't work without this, so it closes now" + (Install.Packaged ? "." : " and won't start with Windows.") + " Open it again if you change your mind, or uninstall it in Windows Settings > Apps.", "DeskGlide", MessageBoxButton.OKCancel) == MessageBoxResult.OK) core.Decline(); });
    Click(AgreePrivacy, core.OpenPrivacy); ShowIf(AgreeUpdates, !Install.Packaged); if (Install.Packaged) { AgreeStart.Text = "Off"; AgreeStartHow.Text = "You can turn this on on the last page."; }   // the Store does the updates
    Click(FwGo, () => Tell(core.OpenFirewall())); Click(SetupAgain, () => ShowWizard(1));
    Picked(WLeft, () => core.SetLayout("left")); Picked(WRight, () => core.SetLayout("right")); Picked(WUp, () => core.SetLayout("up")); Picked(WDown, () => core.SetLayout("down"));
    Picked(OneMon, () => core.SetMonitor(true)); Picked(OwnMon, () => core.SetMonitor(false));
    Click(AgreeLicense, core.OpenLicense); Click(MadeBy, core.OpenAuthor); Click(HelpMadeBy, core.OpenAuthor);
    // a screen reader says "Sound: Off", not just "Off"
    foreach (var (label, rbs) in new[] { ("Keyboard and mouse plugged into", new[] { KmMe, KmPeer }), ("Sound", new[] { AFollow, ABoth, AOff }), ("Headphones plugged into", new[] { HpMe, HpPeer }),
      ("Microphone", new[] { MFollow, MAlways, MOff }), ("The other PC stands", new[] { LayLeft, LayRight, LayUp, LayDown }), ("The other PC stands", new[] { WLeft, WRight, WUp, WDown }) })
      foreach (var rb in rbs) rb.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new System.Windows.Data.Binding("Content") { Source = rb, StringFormat = label + ": {0}" });
    PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && drag != null) { moved = false; EndDrag(); Refresh(); e.Handled = true; } };   // Esc: back to where it was
    // drag the other PC's screen around this one, like Windows' display settings
    Desk.SizeChanged += (s, e) => Refresh();
    BoxPeer.MouseLeftButtonDown += (s, e) => { if (core.Paired) { drag = e.GetPosition(BoxPeer); moved = false; BoxPeer.CaptureMouse(); } };
    BoxPeer.MouseMove += (s, e) => { if (drag is Point d) { var p = e.GetPosition(Desk); DragPeer(p.X - d.X, p.Y - d.Y); } };
    BoxPeer.MouseLeftButtonUp += (s, e) => core.Do(DropPeer);
    BoxPeer.LostMouseCapture += (s, e) => { if (drag != null) { EndDrag(); Refresh(); } };   // another window took over: back to where it was
  }
  bool Ask(string text, bool on) {
    return MessageBox.Show(this, text, "DeskGlide: admin control", MessageBoxButton.OKCancel, on ? MessageBoxImage.Information : MessageBoxImage.Question) == MessageBoxResult.OK;
  }
  void Tell(string msg) { if (msg != null) MessageBox.Show(this, msg, "DeskGlide"); }

  // ---------- the desk: both screens, the other PC's placed by hand ----------
  const double Gap = 6;
  static Point Beside(Lay l, double w, double h, double gap) {   // the other screen's corner, from this one's
    return l.Dir switch { "left" => new(-w - gap, l.At * h), "up" => new(l.At * w, -h - gap), "down" => new(l.At * w, h + gap), _ => new(w + gap, l.At * h) };
  }
  void PlaceDesk(Lay lay, Border on) {   // both screens in the middle of the desk, and the pointer on the one with the mouse
    if (drag != null || Desk.ActualWidth == 0) return;
    double w = BoxMe.Width, h = BoxMe.Height; var by = Beside(lay ?? new Lay { Dir = "right" }, w, h, lay == null ? 28 : Gap);   // apart until a side is picked
    var me = new Point(Math.Round((Desk.ActualWidth - w - by.X) / 2), Math.Round((Desk.ActualHeight - h - by.Y) / 2)); var peer = new Point(me.X + by.X, me.Y + by.Y);
    bool glide = placed && SystemParameters.ClientAreaAnimation && deskWidth == Desk.ActualWidth;   // Windows' "Animation effects"; not while the window is resized
    placed = true; deskWidth = Desk.ActualWidth;
    Move(BoxMe, me, glide); Move(BoxPeer, peer, glide);
    Panel.SetZIndex(Pointer, on == BoxPeer ? 2 : 0);   // a screen dragged over this one covers its pointer
    Pointer.Visibility = on != null ? Visibility.Visible : Visibility.Hidden;
    if (on != null) { var p = on == BoxMe ? me : peer; Move(Pointer, new Point(p.X + w - 52, p.Y + 16), glide); }
  }
  static void Move(FrameworkElement e, Point to, bool glide) {
    if (to.Equals(e.Tag)) return;   // already there, or on its way
    e.Tag = to;
    foreach (var (prop, v) in new[] { (Canvas.LeftProperty, to.X), (Canvas.TopProperty, to.Y) }) {
      double from = (double)e.GetValue(prop); e.BeginAnimation(prop, null); e.SetValue(prop, v);
      if (glide && !double.IsNaN(from)) e.BeginAnimation(prop, new DoubleAnimation(from, v, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
  }
  Lay DropAt() { return Rules.Drop(held.X - Canvas.GetLeft(BoxMe), held.Y - Canvas.GetTop(BoxMe), BoxMe.Width, BoxMe.Height); }
  internal void DragPeer(double x, double y) {   // it follows the mouse inside the desk; a bar shows the edge it will sit against
    if (!moved && Math.Abs(x - Canvas.GetLeft(BoxPeer)) + Math.Abs(y - Canvas.GetTop(BoxPeer)) < 4) return;   // a click isn't a drag
    moved = true; held = new Point(x, y);   // as held, even past the desk's edge
    Move(BoxPeer, new Point(Math.Clamp(x, 0, Math.Max(0, Desk.ActualWidth - BoxPeer.Width)), Math.Clamp(y, 0, Math.Max(0, Desk.ActualHeight - BoxPeer.Height))), false);
    if (Pointer.IsVisible && core.S.Active == "peer") Move(Pointer, new Point(Canvas.GetLeft(BoxPeer) + BoxPeer.Width - 52, Canvas.GetTop(BoxPeer) + 16), false);
    var l = DropAt(); double w = BoxMe.Width, h = BoxMe.Height, mx = Canvas.GetLeft(BoxMe), my = Canvas.GetTop(BoxMe); bool side = l.Dir is "left" or "right";
    const double thick = 4; double len = side ? h : w, from = Math.Max(0, l.At) * len; len -= Math.Abs(l.At) * len;
    Landing.Width = side ? thick : len; Landing.Height = side ? len : thick; Landing.Visibility = Visibility.Visible;
    Move(Landing, side ? new Point(l.Dir == "left" ? mx - 1 - thick : mx + w + 1, my + from) : new Point(mx + from, l.Dir == "up" ? my - 1 - thick : my + h + 1), false);
  }
  void EndDrag() { drag = null; Landing.Visibility = Visibility.Hidden; BoxPeer.ReleaseMouseCapture(); }
  internal void DropPeer() {   // let go: on that side of this PC, as far along it
    var l = DropAt(); bool go = moved; moved = false; EndDrag();
    if (go) core.SetLayout(l.Dir, l.At);
  }

  internal void ShowWizard(int step) {
    if (!core.Agreed && step != 1) step = 2;   // nothing past this page without a yes
    var S = core.S; S.Wiz = step; bool inWiz = step > 0;
    foreach (var (panel, wiz, main) in new (FrameworkElement, Border, Border)[] { (PairPanel, PairHostWiz, PairHostMain), (HpPanel, HpHostWiz, HpHostMain), (KmPanel, KmHostWiz, KmHostMain) }) {
      var to = inWiz ? wiz : main;   // the setup guide borrows these from the pages
      if (panel.Parent != to) { ((Border)panel.Parent).Child = null; to.Child = panel; }
    }
    ShowIf(Wiz, inWiz); ShowIf(Main, !inWiz);
    if (!inWiz) { core.EndSetup(); return; }
    var pages = new[] { W1, WAgree, W2, W3, W4, W5, W6 };
    for (int i = 1; i <= pages.Length; i++) {
      ShowIf(pages[i - 1], i == step); var (mark, name) = wizSteps[i - 1];
      mark.Text = i < step ? "\uE73E" : i.ToString(); mark.FontFamily = i < step ? new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") : name.FontFamily;
      foreach (var t in new[] { mark, name }) { t.FontWeight = i == step ? FontWeights.SemiBold : FontWeights.Normal; t.SetResourceReference(TextBlock.ForegroundProperty, i <= step ? "Fg" : "Fg2"); }
      ((Border)WizSteps.Children[i - 1]).SetResourceReference(Border.BackgroundProperty, i == step ? "NavOn" : "Bg");
    }
    WizBack.Visibility = step > 1 ? Visibility.Visible : Visibility.Hidden;
    WizSkip.Visibility = step < 7 && (step == 2 || core.Agreed) ? Visibility.Visible : Visibility.Hidden;
    WizSkip.Content = core.Agreed ? "Skip setup" : "I don't agree";
    WizNext.Content = step == 1 ? "Get started" : step == 2 && !core.Agreed ? "Agree and continue" : step == 7 ? "Finish" : "Next";
    WizScroll.ScrollToTop();
    if (IsActive) { var h = pages[step - 1].Children.OfType<TextBlock>().First(t => t.Style == (Style)Resources["Big"]); h.Focusable = true; h.FocusVisualStyle = null; h.Focus(); }   // a screen reader reads the new page's title
  }
  internal static void Tell(TextBlock t, string s) {   // a text that changes by itself: a screen reader says it
    if (t.Text == s) return;
    t.Text = s; if (s != "") System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(t)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
  }

  // ---------- theme: follows Windows' app theme, live (or --theme light/dark) ----------
  void ApplyTheme() { theme = Themed(this, theme, core.O.Theme); }
  // Gives a window its colors if they aren't had already; returns what it has now: "light", "dark" or "contrast ..."
  internal static string Themed(Window w, string had, string forced) {
    bool d = !string.IsNullOrEmpty(forced) ? Ps.Eq(forced, "dark")
      : Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int v && v == 0;
    bool hc = SystemParameters.HighContrast && string.IsNullOrEmpty(forced); string want = hc ? "contrast " + System.Windows.SystemColors.WindowColor + System.Windows.SystemColors.HighlightColor : d ? "dark" : "light";
    if (want == had) return want;
    if (hc) {   // Windows' contrast themes: their own colors
      foreach (string k in Light.Keys) w.Resources[k] = k switch { "Accent" or "Mouse" => System.Windows.SystemColors.HighlightBrush, "AccentFg" or "OnMouse" => System.Windows.SystemColors.HighlightTextBrush, "Btn" => System.Windows.SystemColors.ControlBrush, "Hover" => System.Windows.Media.Brushes.Transparent,
        "Bg" or "NavOn" or "Card" or "Inset" or "Field" => System.Windows.SystemColors.WindowBrush, _ => System.Windows.SystemColors.WindowTextBrush };
      return want;
    }
    var bc = new BrushConverter();
    foreach (var kv in d ? Dark : Light) w.Resources[kv.Key] = bc.ConvertFromString(kv.Value);
    Dg.DarkTitle(new WindowInteropHelper(w).Handle, d, (d ? Dark : Light)["Bg"]);
    return want;
  }
  Brush B(string k) { return (Brush)Resources[k]; }
  static void ShowIf(UIElement e, bool c) { e.Visibility = c ? Visibility.Visible : Visibility.Collapsed; }
  static void Put(TextBox t, string v) { if (!t.IsFocused) t.Text = v; }   // not while the user types in it, nor while another window is in front (then only IsKeyboardFocused turns false)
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
    bool known = S.Active == "me" || S.Active == "peer"; var L = core.CurrentLayout(); var lay = L.Show; string dir = (lay?.Dir ?? "").ToLowerInvariant();
    string goes = (!C.Link && L.Syn != null ? L.Syn.Dir : dir).ToLowerInvariant();   // while another app moves the mouse, its layout says which edge
    string on = S.Active == "me" ? me : paired ? peer : S.ActiveName;
    Heading.Text = S.Key == null ? "Not paired yet" : pairing ? "Pairing..." : C.Paused ? "Paused" : !online ? "Looking for " + peer + "..." : known ? "The mouse is on " + on : "Connected to " + peer;
    string edge = (S.Active == "peer" ? goes switch { "left" => "right", "right" => "left", "up" => "down", _ => "up" } : goes) switch { "left" => "left", "right" => "right", "up" => "top", _ => "bottom" };   // the way back is the opposite edge
    Sub.Text = S.Key == null ? "Pair with your other PC to get started." : pairing ? "Waiting for the other PC..." : C.Paused ? "The monitor and sound stay as they are. Turn it off in Settings."
      : !online ? "Make sure it is on, running DeskGlide, and on the same network (or set its address in Settings)."
      : C.Link && C.KmHost == "" ? "Choose the PC your keyboard and mouse are plugged into, on the Keyboard & mouse page."
      : !known ? (C.Link ? "Waiting for keyboard and mouse sharing to connect." : "Waiting for your sharing app to report where the mouse is.")
      : lay == null ? "Drag " + peer + "'s screen to where it stands on your desk, or pick a side below."
      : "Move it off the " + edge + " edge of the screen to " + (S.Active == "me" ? "reach " : "come back to ") + (S.Active == "me" ? peer : me) + ".";
    Dot.Fill = B(C.Paused || S.Key == null ? "Fg2" : online ? "Good" : "Warn");
    NavState.Text = C.Paused ? "Paused" : S.Key == null ? "Not paired" : pairing ? "Pairing..." : online ? "Connected" : "Looking...";

    // the two screens
    BoxMeName.Text = me; Lit(BoxMe, S.Active == "me"); Lit(BoxPeer, S.Active == "peer");
    ShowIf(LayEdit, paired); ShowIf(SwitchHome, paired); ShowIf(GoPair, !paired);
    BoxPeerName.Text = paired ? peer : "Your other PC"; BoxPeerTag.Text = !paired ? "Not paired" : online ? "Connected" : "Not found";
    ((UIElement)BoxPeer.Child).Opacity = online || !paired ? 1 : 0.7; BoxPeer.Cursor = paired ? Cursors.SizeAll : null; BoxPeer.ToolTip = paired ? "Drag it to where " + peer + " stands on your desk" : null;
    string mon1 = S.Mons.Count > 0 ? S.Mons[0].Id : null;
    Facts(FactsMe, Ps.Eq(C.KmHost, me), Ps.Eq(C.Hp, me), core.MyInput);
    Facts(FactsPeer, paired && Ps.Eq(C.KmHost, C.Peer), paired && Ps.Eq(C.Hp, C.Peer), !paired ? 0 : mon1 != null ? Rules.PeerInputOf(S.PeerInputs, S.PeerInput, mon1) : S.PeerInput);
    PlaceDesk(lay, S.Active == "me" ? BoxMe : S.Active == "peer" ? BoxPeer : null);
    LayLabel.Text = "Drag to place, or pick a side";
    LayLeft.IsChecked = dir == "left"; LayRight.IsChecked = dir == "right"; LayUp.IsChecked = dir == "up"; LayDown.IsChecked = dir == "down";
    bool differs = !C.Link && L.Own != null && L.Syn != null && !Ps.Eq(L.Syn.Dir, L.Own.Dir);
    LayoutMsg.Text = differs ? "Your sharing app's layout differs. Turn on keyboard and mouse sharing to use this one." : ""; ShowIf(LayoutMsg, differs);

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
    ShowCheck(peer);

    // keyboard & mouse
    KmMe.Content = me; KmPeer.Content = peer; KmPeer.IsEnabled = paired;
    KmMe.IsChecked = Ps.Eq(C.KmHost, me); KmPeer.IsChecked = paired && Ps.Eq(C.KmHost, C.Peer);
    LinkToggle.IsChecked = C.Link; var l = S.Link; bool up = l != null && l.Up;
    LinkWhy.Text = Rules.LinkStatus(me, C, paired, online, S.PeerVer, l, S.Synergy, S.Svc);
    bool svcOn = Rules.SvcOn(S.Svc);
    ShowIf(LinkStats, up); var tips = new List<string>();
    if (up) {
      LinkStats.Inlines.Clear();
      if (l.Rtt >= 0) {
        string q = Rules.LinkQuality(l.Rtt, l.Jitter, l.Loss);
        LinkStats.Inlines.Add(new Run(q + " connection") { FontWeight = FontWeights.SemiBold });
        LinkStats.Inlines.Add(new Run(string.Format("   Latency (round trip) {0:0.0} ms   Jitter {1:0.0} ms   Packet loss {2:0.#}%", l.Rtt, l.Jitter, l.Loss)));
        if (q == "Poor") tips.Add("Use a direct Ethernet cable or your home router instead of a phone hotspot for the best experience.");
      } else LinkStats.Inlines.Add(new Run("Measuring the connection..."));
      if (l.Wireless && S.Psave) tips.Add("Your Wi-Fi saves power between packets; for smoother control set Power mode to Best performance or use a cable.");
    }
    if (S.HkErr != "") tips.Add(S.HkErr);   // the panic key among them
    if (S.AdminPend?.Check != null && (DateTime.UtcNow - S.AdminPend.At).TotalMinutes < 3) tips.Add("Admin control on " + peer + ": check that it shows " + S.AdminPend.Check + ", then confirm there.");
    LinkTip.Text = string.Join("\n", tips); ShowIf(LinkTip, tips.Count > 0);
    ShowIf(LinkMore, C.Link);
    if (S.SpeedAt == null && Speed.Value != C.LinkSpeed) Speed.Value = C.LinkSpeed;
    SpeedPct.Text = C.LinkSpeed + "%";
    GameToggle.IsChecked = C.Game; LockToggle.IsChecked = C.LockSync;
    bool busy = core.AdminBusy;
    SvcToggle.IsChecked = busy ? S.AdminWant : svcOn; SvcToggle.IsEnabled = svcOn || !Ps.Eq(C.KmHost, me);
    SvcWhy.Text = Rules.AdminStatus(me, C, S.Svc, core.AdminInstalled, busy, S.AdminWant, S.AdminKey != null);
    ShowIf(WizAdmin, !Install.Packaged && C.KmHost != "" && !Ps.Eq(C.KmHost, me) && !svcOn);

    // health
    var hs = Rules.Health(me, C, S, paired, online, DateTime.UtcNow, core.AdminInstalled, busy, core.AdminRepair);
    if (Install.Packaged) {   // from the Store: no service here, no links to drivers, and the Store does the updates
      hs.RemoveAll(h => h.Area == "Admin control" && h.Color == "off");
      foreach (var h in hs) if (h.Fix == "cable") h.Fix = null; else if (h.Area == "Updates" && h.Color != "warn") { h.Color = "good"; h.Text = "Updated by the Microsoft Store"; }
    }
    while (healthRows.Count < hs.Count) AddHealthRow();
    PlaceHealth(hs);
    for (int i = 0; i < healthRows.Count; i++) {
      var r = healthRows[i]; bool has = i < hs.Count; ShowIf(r.G, has); if (!has) continue;
      var h = hs[i]; bool act = Problem(h);
      ShowIf(r.Icon, act); r.Icon.Foreground = B(h.Color == "bad" ? "Bad" : "Warn"); r.Area.Foreground = B(act ? "Fg" : "Fg2"); r.Area.Width = act ? 138 : 166; r.Area.FontWeight = act ? FontWeights.SemiBold : FontWeights.Normal;
      r.Area.Text = h.Area; r.Text.Text = h.Text; r.Text.Foreground = B(h.Color == "off" ? "Fg2" : "Fg");
      System.Windows.Automation.AutomationProperties.SetName(r.Tile, h.Area + ": " + h.Text); r.G.ToolTip = h.Detail != "" ? h.Detail : null;
      r.FixId = h.Fix; r.Fix.Content = h.FixText; ShowIf(r.Fix, h.Fix != null);
    }
    var mon = hs.First(h => h.Area == "Monitor"); MonWhy.Text = mon.Text;
    foreach (var (nav, a, b) in new[] { (NKeys, "Keyboard & mouse", "Admin control"), (NMon, "Monitor", ""), (NSound, "Sound", "Microphone"), (NFiles, "Files", "") }) {
      var bad = hs.Find(h => h.Color == "bad" && (h.Area == a || h.Area == b));   // what the dot in the list is about, on hover
      nav.Tag = bad == null ? null : B("Bad"); nav.ToolTip = bad == null ? null : bad.Area + ": " + bad.Text;
    }

    // sound
    AFollow.IsChecked = Ps.Eq(C.Audio, "follow"); ABoth.IsChecked = Ps.Eq(C.Audio, "both"); AOff.IsChecked = Ps.Eq(C.Audio, "off");
    HpMe.Content = me; HpPeer.Content = peer; HpPeer.IsEnabled = paired;
    HpMe.IsChecked = Ps.Eq(C.Hp, me); HpPeer.IsChecked = paired && Ps.Eq(C.Hp, C.Peer); HpAutoToggle.IsChecked = C.HpAuto;
    VolLabel.Text = "Volume of " + (Ps.Eq(C.Hp, me) ? peer : paired && Ps.Eq(C.Hp, C.Peer) ? "this PC" : "the other PC");
    if (S.VolAt == null && Vol.Value != C.Vol) Vol.Value = C.Vol;
    VolPct.Text = C.Vol + "%";
    AudioWhy.Text = core.AudioText();

    // update (under the list), help
    UpdateText.Text = core.UpdateText(); UpdateLink.IsEnabled = S.Newer != null && S.Upd == null;
    PeerLogText.Text = peer + "'s log"; ShowIf(PeerLogRow, paired); PeerLog.Content = core.PeerLogBusy ? "Getting it..." : "Get log";
    PeerLog.IsEnabled = !core.PeerLogBusy;

    // files
    FilesToggle.IsChecked = C.Files; bool fetching = Files.Status == "busy";
    FileMsg.Text = core.FilesText(); FileMsg.Foreground = B(S.FileErr ? "Bad" : "Fg2");
    ShowIf(FileBar, fetching); ShowIf(CancelFetch, fetching);
    if (fetching && Files.Total > 0) FileBar.Value = (double)Files.Done / Files.Total;

    // microphone
    MFollow.IsChecked = Ps.Eq(C.Mic, "follow"); MAlways.IsChecked = Ps.Eq(C.Mic, "always"); MOff.IsChecked = Ps.Eq(C.Mic, "off");
    MicWhy.Text = Rules.MicStatus(me, C, paired, online, S.Active, S.PeerVer, S.PeerCable, S.Cable);
    ShowIf(CableRow, !Ps.Eq(C.Mic, "off") && paired && ((Ps.Eq(C.Hp, C.Peer) && S.Cable < 0) || (Ps.Eq(C.Hp, me) && !S.PeerCable)));

    // pairing
    double waited = (DateTime.UtcNow - S.PairStart).TotalSeconds;
    ShowIf(PairedBox, paired); PairedText.Text = paired ? "Paired with " + peer + "." : pairing ? "Waiting for the other PC..." : "Not paired yet.";
    Unpair.Content = core.UnpairArmed ? "Click again to unpair" : "Unpair";
    ShowIf(PairPanel, S.Wiz != 0 || !paired);
    ShowIf(PairChoose, !paired); ShowIf(PairIntro, S.Key == null && S.Wiz == 0); ShowIf(ShowCode, S.Key == null);
    ShowIf(CodeBox, pairing && S.Code != ""); Code.Text = S.Code;
    MyAddrs.Text = S.MyAddrs != "" ? "If the other PC can't find this one, type one of these addresses there:\n" + S.MyAddrs : "";
    ShowIf(AddrRow, pairing && S.Code == "" && (waited > 10 || C.PeerAddress != "")); ShowIf(FwRow, pairing && waited > 10);
    ShowIf(PairBusy, pairing); ShowIf(PairCancel, pairing);
    string pm = S.PairErr != "" ? S.PairErr : paired ? "\u2713  Paired with " + peer + "." : S.Key == null ? ""
      : S.BadCtl > S.BadAt + 1 ? "The other PC uses a different code. Check the code and type it again."
      : S.Code != "" ? "Type this code on the other PC. Waiting for it..." + (waited > 10 ? "\nIf the other PC says it is already paired, click Unpair there first." : "")
      : waited > 10 ? "Can't find the other PC yet. Check that it still shows the code, and that both PCs are on the same network. If they aren't, type the other PC's address below."
      : "Looking for the other PC...";
    Tell(PairMsg, S.AddrErr != "" ? S.AddrErr : pm); PairMsg.Foreground = B(S.AddrErr != "" || (pairing && S.PairErr == "" && S.BadCtl > S.BadAt + 1) ? "Bad" : S.PairErr != "" ? "Bad" : paired ? "Good" : "Fg");

    // settings
    bool startup = core.StartupOn;
    StartupToggle.IsChecked = startup; WizStartup.IsChecked = startup; PauseToggle.IsChecked = C.Paused; DetachToggle.IsChecked = C.Detach; WakeToggle.IsChecked = C.Wake; AlertToggle.IsChecked = C.Alerts; AwakeToggle.IsChecked = C.KeepAwake;
    StayToggle.IsChecked = S.Stay || S.PeerStay; StayToggle.IsEnabled = core.CanStay;
    StayWhy.Text = core.CanStay || !paired || C.KmHost == "" || Ps.Eq(C.KmHost, core.Name) ? "It doesn't cross the edge until you turn this off. " + C.HotkeyStay + " does the same, on either PC." : "Turn this on at " + C.KmHost + ", or press its key: its keyboard and mouse are the shared ones.";
    CenterWhy.Text = "What plays on both PCs, its buttons and volume, and quick switches. Click DeskGlide's icon by the clock, or press " + C.HotkeyPanel + "."; OpenCenter.IsEnabled = paired;
    SetWhy.Text = C.Paused ? "DeskGlide is paused: no switching and no sound." : startup ? "DeskGlide is running, and starts with Windows." : "DeskGlide is running. It doesn't start with Windows.";
    HkMsg.Text = S.HkErr; ShowIf(HkMsg, S.HkErr != "");
    Put(LogPath, C.SynergyLog); Put(AddrSet, C.PeerAddress); Put(Script, C.OnSwitch); Put(HkPeer, C.HotkeyPeer); Put(HkMe, C.HotkeyMe); Put(HkStay, C.HotkeyStay); Put(HkMedia, C.HotkeyMedia); Put(HkPanel, C.HotkeyPanel);
    Put(FileLimit, C.FileLimitMB.ToString()); Put(PanicKey, C.PanicKey);
    ShowIf(LogRow, !C.Link);   // only needed while another app shares the keyboard and mouse
    RoleText.Text = S.Server ? "This PC has its keyboard and mouse. Log: " + S.Log
      : C.SynergyLog != "" && !File.Exists(C.SynergyLog) ? "This file doesn't exist." : "The other PC has its keyboard and mouse." + (C.SynergyLog == "" ? " Empty means the usual place." : "");
    AddrHint.Text = S.AddrErr != "" ? S.AddrErr : C.PeerAddress != "" && S.FixedIp == null ? "Can't find " + C.PeerAddress + " yet." : "Only for PCs on different networks. Filled in once connected.";
    AddrHint.Foreground = B(S.AddrErr != "" ? "Bad" : "Fg2");

    // setup guide
    if (S.Wiz != 0) {
      WizNext.IsEnabled = S.Wiz switch { 3 => paired, 4 => C.KmHost != "" || !C.Link, _ => true };
      ShowIf(WizLay, paired); (dir switch { "left" => WLeft, "up" => WUp, "down" => WDown, _ => WRight }).IsChecked = true;   // right until another side is picked: where the pointer crosses
      OneMon.IsChecked = C.Monitor; OwnMon.IsChecked = !C.Monitor; ShowIf(LearnBox, C.Monitor);
      int mi = core.MyInput, pi = S.PeerInput;
      WMeName.Text = me + " (this PC)"; WMeInput.Text = mi != 0 ? Rules.InputName(mi) : "waiting...";
      WPeerName.Text = peer; WPeerInput.Text = pi != 0 ? Rules.InputName(pi) : "waiting...";
      MeTick.Text = mi != 0 ? tick : wait; MeTick.Foreground = B(mi != 0 ? "Good" : "Fg2");
      PeerTick.Text = pi != 0 ? tick : wait; PeerTick.Foreground = B(pi != 0 ? "Good" : "Fg2");
      Tell(W3Msg, !C.Monitor ? "Each PC keeps its own monitor. Only the mouse and keyboard move." : mi != 0 && pi != 0 ? "Both inputs learned. The monitor now follows your mouse."
        : S.Mons.Count == 0 || S.Ddc == false ? "This monitor doesn't let DeskGlide switch it. If its own on-screen menu has a DDC/CI setting, turn that on. The keyboard, mouse and sound work without it: click Next."
        : (mi == 0 ? "Keep the mouse on this PC for a few seconds." : "Now move the mouse off the " + dir switch { "left" => "left", "up" => "top", "down" => "bottom", _ => "right" } + " edge of the screen to " + peer + ". If the picture doesn't follow, press the monitor's input button.") + " You can also click Next and do this later.");
      string hp = C.Hp != "" ? "Headphones: on " + (Ps.Eq(C.Hp, me) ? "this PC" : C.Hp) + "." : "Headphones: not set. Choose them on the Sound page any time.";
      string km = C.KmHost != "" ? "Keyboard and mouse: plugged into " + (Ps.Eq(C.KmHost, me) ? "this PC" : C.KmHost) + ", shared " + (C.Link ? "by DeskGlide" : "by another app") + "."
        : "Keyboard and mouse: not set. Choose on the Keyboard & mouse page.";
      Summary.Text = (paired ? "Paired with " + peer + "." : "Not paired yet. Pair on the Pairing page.") + "\n" + km
        + (!C.Monitor ? "\nMonitor: each PC has its own." : mi != 0 && pi != 0 ? "\nMonitor: this PC on " + Rules.InputName(mi) + ", " + peer + " on " + Rules.InputName(pi) + "." : "\nMonitor: not learned yet. It follows the mouse once each PC has been on it.") + "\n" + hp;
    }
  }

  RadioButton HealthPage(string area) {
    return area switch { "Connection" => NPair, "Keyboard & mouse" or "Admin control" => NKeys, "Monitor" => NMon, "Sound" or "Microphone" => NSound, "Files" => NFiles, _ => NHelp };
  }

  void Lit(Border box, bool on) {   // the screen that has the mouse is the blue one
    box.Background = B(on ? "Mouse" : "Card"); TextElement.SetForeground(box, B(on ? "OnMouse" : "Fg"));
  }
  void Facts(WrapPanel p, bool keys, bool phones, int input) {   // what is plugged into a PC, on its screen
    string sig = keys + "," + phones + "," + input;
    if (sig.Equals(p.Tag)) return;
    p.Tag = sig; p.Children.Clear();
    void Fact(string icon, string text) {   // Segoe Fluent Icons
      var f = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 14, 0) };
      f.Children.Add(new TextBlock { Text = icon, FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 15, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
      f.Children.Add(new TextBlock { Text = text, FontSize = 13 }); p.Children.Add(f);
    }
    if (keys) Fact("\uE765", "Keyboard and mouse");
    if (phones) Fact("\uE7F6", "Headphones");
    if (input != 0) Fact("\uE7F4", Rules.InputName(input));
  }

  static bool Problem(HealthRow h) { return h.Color is "bad" or "warn"; }
  void PlaceHealth(List<HealthRow> hs) {   // problems first, a line each; what works, or is off, in two columns under them
    string sig = string.Join(",", hs.Select(Problem)); if (sig == healthSig) return;
    healthSig = sig; HealthList.RowDefinitions.Clear(); int row = 0, quiet = 0;
    var order = Enumerable.Range(0, hs.Count).OrderBy(i => Problem(hs[i]) ? 0 : 1).ToList();
    HealthList.Children.Clear();   // in the order they are read and tabbed through
    foreach (int i in order) {
      var g = healthRows[i].G; bool act = Problem(hs[i]); int col = act ? 0 : quiet++ % 2;
      if (col == 0) { HealthList.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); row++; }
      Grid.SetRow(g, row - 1); Grid.SetColumn(g, col); Grid.SetColumnSpan(g, act ? 2 : 1); g.Margin = new Thickness(0, 0, 0, act && row == hs.Count(Problem) ? 8 : 0); HealthList.Children.Add(g);
    }
  }
  void AddHealthRow() {   // a line of Home's Health: area and short text (a click opens its page), and a fix button when there is one
    var r = new HRow { G = new DockPanel() };
    r.Icon = Styled(new TextBlock { Text = "\uE7BA" }, "Glyph");   // a warning sign
    r.Area = new TextBlock { VerticalAlignment = VerticalAlignment.Top }; r.Text = new TextBlock { TextWrapping = TextWrapping.Wrap };
    var line = new DockPanel(); foreach (var e in new[] { r.Icon, r.Area, r.Text }) line.Children.Add(e);
    r.Tile = Styled(new Button { Content = line }, "Tile");
    r.Fix = new Button { Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(8, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    DockPanel.SetDock(r.Fix, Dock.Right); r.G.Children.Add(r.Fix); r.G.Children.Add(r.Tile);
    r.Tile.Click += (s, e) => HealthPage(r.Area.Text).IsChecked = true;
    r.Fix.Click += (s, e) => On(() => RunFix(r.FixId));
    healthRows.Add(r);
  }
  void RunFix(string id) {   // Rules.Health's fixes
    switch (id) {
      case "wake": core.WakePeer(); break;
      case "stay": core.SetStay(false); break;
      case "firewall": Tell(core.OpenFirewall()); break;
      case "monitor": core.SetMonitor(true); break;
      case "cable": core.OpenCablePage(); break;
      case "update": core.StartUpdate(); break;
      case "admin": core.RepairAdmin(); break;
    }
  }

  void BuildMonRows() {   // one row per monitor on the Monitor page, rebuilt when the monitors change
    string sig = string.Join(",", core.S.Mons.Select(m => m.Id + "=" + m.Name));
    if (sig == monSig) return;
    monSig = sig; MonList.Children.Clear(); monRows.Clear();
    foreach (var m in core.S.Mons) {
      var box = Styled(new Border(), "Row");
      var sp = new StackPanel(); box.Child = sp;
      var head = new StackPanel();
      head.Children.Add(new TextBlock { Text = m.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
      head.Children.Add(Styled(new TextBlock { Text = "Switch with the mouse" }, "Sub"));
      var cb = Styled(new CheckBox { Content = head, ToolTip = "Switch this monitor with the mouse" }, "Switch");
      System.Windows.Automation.AutomationProperties.SetName(cb, "Switch " + m.Name + " with the mouse");
      string id = m.Id; cb.Click += (s, e) => core.Do(() => core.SetMonitorSwitches(id, cb.IsChecked == true));
      sp.Children.Add(cb);
      var g = new UniformGrid { Rows = 1, Margin = new Thickness(-4, 12, -4, 0) };
      var row = new MonRow { Cb = cb };
      for (int i = 0; i < 2; i++) {
        var a = Styled(new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap }, "Sub"); var b = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold };
        var both = new StackPanel(); both.Children.Add(a); both.Children.Add(b);
        g.Children.Add(Styled(new Border { Padding = new Thickness(16, 11, 16, 13), Margin = new Thickness(4, 0, 4, 0), Child = both }, "InsetBox"));
        if (i == 0) { row.Me = a; row.MeIn = b; } else { row.Peer = a; row.PeerIn = b; }
      }
      sp.Children.Add(g); MonList.Children.Add(box); monRows[m.Id] = row;
    }
  }

  // --shot: the window's content rendered off screen, under a title bar drawn like Windows 11's
  public void SaveShot(string path, int scale = 1) {
    if (Main.IsVisible) Height += Scroller.ScrollableHeight;   // the whole page
    Picture(this, theme == "dark", path, scale);
  }
  List<CheckLine> checkShown;
  void ShowCheck(string peer) {
    var lines = core.CheckLines; ShowIf(CheckBox1, lines.Count > 0); TestMon.IsEnabled = !core.Checking;
    ShowIf(CheckKeys, core.CheckResult != ""); ShowIf(TryWhy, core.CheckResult != ""); TrySwitch.IsEnabled = core.CanTrySwitch;
    TryWhy.Text = core.Checking ? "Trying it: the screen shows " + peer + " for a few seconds, then comes back." : core.CanTrySwitch ? "Try a switch shows " + peer + " for about 6 seconds, then this PC again. If it doesn't come back, press the monitor's input button."
      : !core.PeerOnline ? "To try a switch, " + peer + " must be on and connected." : !core.C.Monitor || core.C.Paused ? "To try a switch, turn on Monitor follows mouse and make sure DeskGlide isn't paused." : "";
    if (ReferenceEquals(lines, checkShown)) return;
    checkShown = lines; CheckList.Children.Clear();
    foreach (var l in lines) {
      var row = new DockPanel { Margin = new Thickness(0, CheckList.Children.Count == 0 ? 0 : 9, 0, 0) };
      string glyph = l.Color == "good" ? "\uE73E" : l.Color == "bad" ? "\uE711" : l.Color == "warn" ? "\uE7BA" : "\uE946";
      var mark = Styled(new TextBlock { Text = glyph, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 14, 0) }, "Glyph"); mark.SetResourceReference(TextBlock.ForegroundProperty, l.Color == "good" ? "Good" : l.Color == "bad" ? "Bad" : l.Color == "warn" ? "Warn" : "Fg2");
      row.Children.Add(mark); row.Children.Add(Styled(new TextBlock { Text = l.Text }, "Body")); CheckList.Children.Add(row);
    }
  }
  internal static void Picture(Window win, bool dark, string path, int scale, int bar = 32) {   // bar: the title bar drawn above it, 0 = none
    var root = (Panel)win.Content; root.Background = win.Background;
    win.UpdateLayout();
    int w = (int)root.ActualWidth, h = (int)root.ActualHeight;
    var rtb = new RenderTargetBitmap(w * scale, h * scale, 96 * scale, 96 * scale, PixelFormats.Pbgra32); rtb.Render(root);
    var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
    using var ms = new MemoryStream(); enc.Save(ms);
    using var body = System.Drawing.Image.FromStream(ms);
    using var bmp = new Bitmap(w * scale, (h + bar) * scale);
    using (var g = Graphics.FromImage(bmp)) {
      g.ScaleTransform(scale, scale);
      g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; g.SmoothingMode = SmoothingMode.AntiAlias;
      g.Clear(ColorTranslator.FromHtml((dark ? Dark : Light)["Bg"])); g.DrawImage(body, 0, bar, w, h);
      if (bar == 0) { bmp.Save(path, ImageFormat.Png); return; }
      using (var br = Dg.Brand()) using (var ic = System.Drawing.Image.FromStream(br)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(ic, 10, 8, 16, 16); }
      using var fb = new SolidBrush(ColorTranslator.FromHtml((dark ? Dark : Light)["Fg"]));
      using var font = new Font("Segoe UI", 9); using var glyphs = new Font("Segoe Fluent Icons", 7.5f);
      g.DrawString(win.Title, font, fb, 34, 8);
      int i = 0; foreach (char c in "\uE8BB\uE922\uE921") g.DrawString(c.ToString(), glyphs, fb, w - 30 - 46 * i++, 11);   // close, maximize, minimize
    }
    bmp.Save(path, ImageFormat.Png);
  }
}
