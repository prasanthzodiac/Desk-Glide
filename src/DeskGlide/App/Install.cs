using System.Linq;

namespace DeskGlide;

// DeskGlide.exe --install / --uninstall [--silent]. DeskGlide runs from its own copy in %LOCALAPPDATA%\DeskGlide\app, so the
// downloaded folder can be moved or deleted and updates have one place to go. Shortcuts in Startup (runs it in the tray),
// the Start menu and on the Desktop (open the window; a second start only shows the running copy's window).
public static class Install {
  public static string AppDir(string dataDir) { return Path.Combine(dataDir, "app"); }
  public static string StartupLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "DeskGlide.lnk"); } }
  public static string[] AppLnks { get { return new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.Desktop }.Select(f => Path.Combine(Environment.GetFolderPath(f), "DeskGlide.lnk")).ToArray(); } }
  static readonly string[] Extras = { "README.md", "LICENSE" };   // copied with the exe when they're next to it

  // Installed from the Microsoft Store as an MSIX package (build/msix): the Store updates it, and its startup task replaces
  // the Startup shortcut. APPMODEL_ERROR_NO_PACKAGE (15700) = a plain exe.
  // The Store version has no admin control (the Store doesn't take services) and its own settings.
  static readonly string Family = PackageFamily();
  public static readonly bool Packaged = Family != null;
  static string PackageFamily() { uint n = 256; var s = new System.Text.StringBuilder(256); return GetCurrentPackageFamilyName(ref n, s) == 0 ? s.ToString() : null; }
  [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int GetCurrentPackageFamilyName(ref uint length, System.Text.StringBuilder name);

  // DeskGlide's folder in %APPDATA% or %LOCALAPPDATA%. Windows quietly keeps a package's files elsewhere, in the package's own
  // folder, which goes when it is uninstalled: named here in full, so Notepad finds the log there too.
  public static string DataFolder(Environment.SpecialFolder f) {
    return Path.Combine(Packaged ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", Family, "LocalCache", f == Environment.SpecialFolder.ApplicationData ? "Roaming" : "Local")
      : Environment.GetFolderPath(f), "DeskGlide");
  }
  // The package's startup task, as Windows' Settings has it: 2 on, 4 on by policy
  public static bool StartupTaskOn { get {
    try { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\" + Family + @"\DeskGlideStartup"); return k?.GetValue("State") is 2 or 4; } catch { return false; }
  } }

  public static bool SamePath(string a, string b) { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
  public static void Unblock(string path) { try { File.Delete(path + ":Zone.Identifier"); } catch { } }   // downloaded from the internet: without this Windows asks before every start

  public static void NewLnk(string path, string exe, string args) {
    dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
    dynamic sc = sh.CreateShortcut(path);
    sc.TargetPath = exe; sc.Arguments = args; sc.WorkingDirectory = Path.GetDirectoryName(exe);
    sc.IconLocation = exe + ",0"; sc.Description = "DeskGlide: one keyboard, mouse and monitor for two PCs"; sc.Save();
  }
  public static void SetStartup(bool on, string exe) { if (on) NewLnk(StartupLnk, exe, ""); else File.Delete(StartupLnk); }

  // The entry in Settings > Apps (and what the Microsoft Store looks for): this user's, so no admin rights. Written again
  // at every start of the installed copy, so its version follows DeskGlide's own updates.
  const string ArpKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DeskGlide";
  public static Dictionary<string, object> ArpValues(string exe, string version) {
    string q = "\"" + exe + "\"";
    return new Dictionary<string, object> {
      ["DisplayName"] = "DeskGlide", ["DisplayVersion"] = version, ["Publisher"] = "DeskGlide", ["DisplayIcon"] = exe + ",0",
      ["InstallLocation"] = Path.GetDirectoryName(exe), ["UninstallString"] = q + " --uninstall", ["QuietUninstallString"] = q + " --uninstall --silent",
      ["URLInfoAbout"] = "https://github.com/prasanthzodiac/Desk-Glide", ["NoModify"] = 1, ["NoRepair"] = 1,
      ["EstimatedSize"] = File.Exists(exe) ? (int)(new FileInfo(exe).Length / 1024) : 0
    };
  }
  public static void Register(string exe) {
    using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ArpKey);
    foreach (var v in ArpValues(exe, AppCore.Version)) k.SetValue(v.Key, v.Value);
  }

  // The folder of DeskGlide.exe itself. Not AppContext.BaseDirectory: for a single-file exe that is where it unpacks, under %TEMP%.
  public static string ExeDir { get { return Path.GetDirectoryName(Environment.ProcessPath); } }
  // cmd.exe arguments: delete that file as soon as it isn't running any more (tried every 2 s, for half an hour)
  public static string RemoveLater(string file) { return "/d /c for /l %i in (1,1,900) do (ping -n 3 127.0.0.1 >nul & del /q \"" + file + "\" & if not exist \"" + file + "\" exit)"; }

  // Returns the lines to show the user
  public static List<string> Run(AppOptions o) {
    var said = new List<string>();
    string appDir = AppDir(o.DataDir), exe = Path.Combine(appDir, "DeskGlide.exe"), self = Environment.ProcessPath;
    StopRunning(appDir);
    AppCore.RestoreMuted(Path.Combine(o.ConfigDir, "muted.txt"));
    if (o.Uninstall) {
      if (AdminClient.Installed) {   // admin control is installed: removing it needs Windows' permission
        said.Add("Removing admin control (Windows asks for permission)...");
        if (!AdminClient.RunElevated("--service-remove", true)) said.Add("Admin control stays installed: Windows' permission wasn't given.");
      }
      SetStartup(false, exe); foreach (string l in AppLnks) File.Delete(l);
      Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(ArpKey, false);
      try { Environment.CurrentDirectory = o.DataDir; } catch { }   // not in the folder that goes
      if (SamePath(Path.GetDirectoryName(self), appDir)) try {
        // Windows won't delete a running exe but does move it: out of the folder, and a hidden cmd deletes it once this copy has
        // quit (its message may stay open for a while). Under a name of its own, so a new install meanwhile is safe.
        string gone = Path.Combine(o.DataDir, "removed-" + Dg.Hex(Dg.Random(4)) + ".exe"); File.Move(self, gone);
        Process.Start(new ProcessStartInfo("cmd.exe", RemoveLater(gone)) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() })?.Dispose();
      } catch { }
      try { Directory.Delete(appDir, true); } catch { }
      said.Add("DeskGlide removed. Your settings are kept in " + o.ConfigDir);
      return said;
    }
    Directory.CreateDirectory(appDir);
    if (!SamePath(Path.GetDirectoryName(self), appDir)) {
      File.Copy(self, exe, true);
      foreach (string f in Extras) { string s = Path.Combine(Path.GetDirectoryName(self), f); if (File.Exists(s)) File.Copy(s, Path.Combine(appDir, f), true); }
    }
    using (var r = typeof(Install).Assembly.GetManifestResourceStream("notices.txt")) using (var w = File.Create(Path.Combine(appDir, "THIRD-PARTY-NOTICES.txt"))) r.CopyTo(w);   // the licenses inside ask for it; the exe may have come alone
    Unblock(exe); foreach (string f in Extras) Unblock(Path.Combine(appDir, f));
    SetStartup(true, exe); foreach (string l in AppLnks) NewLnk(l, exe, "--show-window"); Register(exe);
    // --silent (the Microsoft Store's install): no window, DeskGlide starts in the tray
    Process.Start(new ProcessStartInfo(exe, o.Silent ? "" : "--show-window") { UseShellExecute = false, WorkingDirectory = appDir })?.Dispose();
    said.Add("DeskGlide is installed in " + appDir + " and running. Its window is open, and its icon is in the taskbar tray. Open it again from the Start menu or the Desktop shortcut.");
    return said;
  }

  // Stop running copies: DeskGlide 6 (any DeskGlide.exe of this user but the admin control service's), and DeskGlide 5 and
  // older, which ran in PowerShell (also DeskGlide 1's deskglide.ps1 / deskglide-audio.ps1).
  static void StopRunning(string appDir) {
    int me = Environment.ProcessId;
    foreach (var p in Process.GetProcessesByName("DeskGlide")) using (p) {
      try { if (p.Id != me && p.SessionId == Process.GetCurrentProcess().SessionId && !p.MainModule.FileName.StartsWith(AdminClient.SvcDir, StringComparison.OrdinalIgnoreCase)) p.Kill(); } catch { }
    }
    // ponytail: the command lines of other processes need WMI, which .NET doesn't ship; PowerShell has it, once per install
    try {
      using var ps = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
        "-NoProfile -NonInteractive -Command \"Get-CimInstance Win32_Process -Filter \\\"Name = 'powershell.exe'\\\" | ? { $_.ProcessId -ne $PID -and $_.CommandLine -like '*deskglide*.ps1*' } | % { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }\"")
        { UseShellExecute = false, CreateNoWindow = true });
      ps.WaitForExit(20000);
    } catch { }
    Thread.Sleep(500);
  }
}
