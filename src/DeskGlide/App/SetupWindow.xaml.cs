using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace DeskGlide;

// The installer's and the uninstaller's window. Install.Run does the work, on a thread of its own so the window keeps answering.
// The privacy page isn't here: the setup guide asks, on every PC and in the Store version too, before anything runs.
public partial class SetupWindow : Window {
  public bool RunHere;   // "Run without installing"
  readonly AppOptions o; bool busy, done;
  internal string Theme;

  public SetupWindow(AppOptions o, string installed, bool shot = false) {
    this.o = o; InitializeComponent();
    new WindowInteropHelper(this).EnsureHandle(); Theme = MainWindow.Themed(this, null, o.Theme);
    using (var br = Dg.Brand()) Logo.Source = BitmapFrame.Create(br, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    if (shot) { WindowStartupLocation = WindowStartupLocation.Manual; Left = -20000; Top = 0; ShowActivated = false; ShowInTaskbar = false; }
    Ver.Text = "Version " + AppCore.Version + ". Made by prasanthzodiac, free and open source.";
    if (o.Uninstall) {
      Title = "Uninstall DeskGlide"; Head.Text = "Uninstall DeskGlide?"; Go.Content = "Uninstall"; Links.Visibility = Visibility.Hidden;
      About.Text = "This removes the program and its shortcuts from this PC." + (AdminClient.Installed ? " Admin control goes first: choose Yes when Windows asks." : "") + " The files you got from the other PC stay in Downloads\\DeskGlide.";
      Ask("Remove my settings too", "The pairing, the settings and the logs. Leave this off if you want to install DeskGlide again.", false);
    } else {
      string to = Rules.InstallVerb(installed, AppCore.Version);
      Head.Text = to + " DeskGlide"; Go.Content = to;
      About.Text = (installed != null ? "DeskGlide " + installed + " is on this PC. Your pairing and settings stay." : "One keyboard, mouse, monitor and headphones for two Windows PCs. Install it on both.")
        + " It is installed for you only and needs no administrator.";
      Ask("Desktop shortcut", "DeskGlide is in the Start menu either way.", installed == null || File.Exists(Install.AppLnks[1]));
    }
    Go.Click += (s, e) => { if (done) Close(); else Work(); }; No.Click += (s, e) => Close();
    Closing += (s, e) => e.Cancel = busy;   // half installed is worse than a few seconds more
    Privacy.Click += (s, e) => Web("PRIVACY.md"); License.Click += (s, e) => Web("LICENSE");
    Portable.Click += (s, e) => { if (busy || done) return; RunHere = true; Close(); };
  }
  void Ask(string text, string sub, bool on) { ChoiceText.Text = text; ChoiceSub.Text = sub; Choice.IsChecked = on; System.Windows.Automation.AutomationProperties.SetName(Choice, text); }
  static void Web(string page) { try { Process.Start(new ProcessStartInfo(AppCore.Home + "/blob/main/" + page) { UseShellExecute = true })?.Dispose(); } catch { } }

  void Work() {
    busy = true; Go.IsEnabled = No.IsEnabled = Choice.IsEnabled = false; Busy.Visibility = Visibility.Visible;
    bool yes = Choice.IsChecked == true; if (o.Uninstall) o.RemoveSettings = yes; else o.NoDesktop = !yes;
    Say(o.Uninstall ? "Removing DeskGlide..." : "Installing DeskGlide...", "Fg");
    var t = new Thread(() => {
      string bad = null; try { Install.Run(o); } catch (Exception e) { bad = e.Message; }
      if (bad == null && !o.Uninstall) {   // its first start unpacks .NET, which takes a few seconds: this window stays until DeskGlide is there
        Dispatcher.BeginInvoke(() => Say("Opening DeskGlide...", "Fg"));
        for (int i = 0; i < 100; i++) { if (EventWaitHandle.TryOpenExisting("Local\\DeskGlide-show-" + o.Port, out var up)) { up.Dispose(); Thread.Sleep(1000); break; } Thread.Sleep(200); }
      }
      Dispatcher.BeginInvoke(() => Ended(bad));
    }) { IsBackground = true };
    t.SetApartmentState(ApartmentState.STA); t.Start();   // the shortcuts are made with COM
  }
  void Ended(string bad) {
    busy = false; Busy.Visibility = Visibility.Hidden; Go.IsEnabled = No.IsEnabled = Choice.IsEnabled = true;
    if (bad != null) { Say(bad, "Bad"); Go.Content = "Try again"; return; }
    if (!o.Uninstall) { Close(); return; }   // DeskGlide itself has just opened, with its setup guide
    done = true; Head.Text = "DeskGlide is uninstalled"; About.Text = !Directory.Exists(o.ConfigDir) ? "The program, its shortcuts and your settings are gone from this PC." : "Your settings are kept in " + o.ConfigDir + ".";
    Choice.Visibility = Msg.Visibility = No.Visibility = Visibility.Collapsed; Go.Content = "Close";
  }
  void Say(string text, string color) {
    Msg.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, color); Msg.Visibility = Visibility.Visible; MainWindow.Tell(Msg, text);
  }
}
