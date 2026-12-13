namespace DeskGlide;

// One exe, several modes: the app, the admin control service and its helper on the sign-in screen.
static class Program {
  [STAThread]
  static int Main(string[] args) {
    string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";
    string[] rest = args.Length > 0 ? args[1..] : args;
    switch (mode) {
      case "--service": return ServiceMain.Main(rest);
      case "--helper": return HelperMain.Main(rest);
      default: return 0;   // ponytail: the app itself is still being ported from DeskGlide.ps1
    }
  }
}
