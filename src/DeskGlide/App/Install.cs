using System.Linq;

namespace DeskGlide;

// DeskGlide.exe --install / --uninstall [--silent]. DeskGlide runs from its own copy in %LOCALAPPDATA%\DeskGlide\app, so the
// downloaded folder can be moved or deleted and updates have one place to go. Shortcuts in Startup (runs it in the tray),
// the Start menu and on the Desktop (open the window; a second start only shows the running copy's window).
public static class Install {
  public static string QuitName(int port) { return "Local\\DeskGlide-quit-" + port; }   // the event that asks a running copy to quit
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
      ["DisplayName"] = "DeskGlide", ["DisplayVersion"] = version, ["Publisher"] = "prasanthzodiac", ["DisplayIcon"] = exe + ",0",
      ["InstallLocation"] = Path.GetDirectoryName(exe), ["UninstallString"] = q + " --uninstall", ["QuietUninstallString"] = q + " --uninstall --silent",
      ["URLInfoAbout"] = "https://github.com/prasanthzodiac/Desk-Glide", ["NoModify"] = 1, ["NoRepair"] = 1,
      ["EstimatedSize"] = File.Exists(exe) ? (int)(new FileInfo(exe).Length / 1024) : 0
    };
  }
  public static void Register(string exe) {
    using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ArpKey);
    foreach (var v in ArpValues(exe, AppCore.Version)) k.SetValue(v.Key, v.Value);
  }

  // The installed DeskGlide's version, or null
  public static string Installed(string dataDir) {
    if (!File.Exists(Path.Combine(AppDir(dataDir), "DeskGlide.exe"))) return null;
    using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ArpKey); return k?.GetValue("DisplayVersion") as string;
  }

  // The folder of DeskGlide.exe itself. Not AppContext.BaseDirectory: for a single-file exe that is where it unpacks, under %TEMP%.
  public static string ExeDir { get { return Path.GetDirectoryName(Environment.ProcessPath); } }
  // cmd.exe arguments: delete that file as soon as it isn't running any more (tried every 2 s, for half an hour)
  // Then what .NET unpacked from it under %TEMP%, unless DeskGlide was installed again meanwhile.
  public static string RemoveLater(string file, string app) {
    return "/d /c for /l %i in (1,1,900) do (ping -n 3 127.0.0.1 >nul & del /q \"" + file + "\" & if not exist \"" + file + "\" ((if not exist \"" + app + "\" rd /s /q \"" + Path.Combine(Path.GetTempPath(), ".net", "DeskGlide") + "\") & exit))";
  }
  // The installed copy, once it runs: downloads of finished updates, and what .NET unpacked from the versions before
  public static void CleanUp(string dataDir, string unpacked) {
    try { Directory.Delete(Path.Combine(dataDir, "update"), true); } catch { }
    var d = new DirectoryInfo(unpacked.TrimEnd('\\')); if (!Ps.Eq(d.Parent?.Parent?.Name, ".net")) return;
    foreach (var old in d.Parent.GetDirectories()) if (!SamePath(old.FullName, d.FullName))
      try { string gone = old.FullName.EndsWith(".old") ? old.FullName : old.FullName + ".old"; if (gone != old.FullName) old.MoveTo(gone); Directory.Delete(gone, true); } catch { }   // one still in use can't be renamed: left whole
  }

  // Only ever DeskGlide's own folder, whatever --config-dir says
  public static void RemoveSettings(string dir) { if (Path.GetFileName(dir.TrimEnd('\\')) == "DeskGlide") try { Directory.Delete(dir, true); } catch { } }

  // Returns the lines to show the user
  public static List<string> Run(AppOptions o) {
    var said = new List<string>();
    string appDir = AppDir(o.DataDir), exe = Path.Combine(appDir, "DeskGlide.exe"), self = Environment.ProcessPath;
    if (o.Uninstall && AdminClient.Installed) {   // admin control first, and nothing else goes without it: it would go on running with no app to turn it off
      AdminClient.RunElevated("--service-remove", true);
      if (AdminClient.Installed) throw new InvalidOperationException("Nothing was uninstalled. Admin control has to be removed first, and that needs an administrator's permission: uninstall again and choose Yes when Windows asks.");
    }
    StopRunning(o, appDir);
    AppCore.RestoreMuted(Path.Combine(o.ConfigDir, "muted.txt"));
    if (o.Uninstall) {
      SetStartup(false, exe); foreach (string l in AppLnks) File.Delete(l);
      Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(ArpKey, false);
      try { Environment.CurrentDirectory = o.DataDir; } catch { }   // not in the folder that goes
      if (SamePath(Path.GetDirectoryName(self), appDir)) try {
        // Windows won't delete a running exe but does move it: out of the folder, and a hidden cmd deletes it once this copy has
        // quit (its message may stay open for a while). Under a name of its own, so a new install meanwhile is safe.
        string gone = Path.Combine(o.DataDir, "removed-" + Dg.Hex(Dg.Random(4)) + ".exe"); File.Move(self, gone);
        Process.Start(new ProcessStartInfo("cmd.exe", RemoveLater(gone, exe)) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() })?.Dispose();
      } catch { }
      try { Directory.Delete(appDir, true); } catch { }
      try { Directory.Delete(Path.Combine(o.DataDir, "update"), true); } catch { }
      if (o.RemoveSettings) RemoveSettings(o.ConfigDir);
      said.Add("DeskGlide removed." + (Directory.Exists(o.ConfigDir) ? " Your settings are kept in " + o.ConfigDir : " Your settings are gone too."));
      return said;
    }
    Directory.CreateDirectory(appDir);
    // Start with Windows: as it was; on again when a paired DeskGlide comes back. A new user is asked first (AppCore.Agree)
    bool start = File.Exists(StartupLnk); if (!start && !File.Exists(exe)) try { start = File.Exists(Path.Combine(o.ConfigDir, "config.json")) && Config.Load(Path.Combine(o.ConfigDir, "config.json"), o.Name).Key != ""; } catch { }
    if (!SamePath(Path.GetDirectoryName(self), appDir)) {
      File.Copy(self, exe, true);
      foreach (string f in Extras) { string s = Path.Combine(Path.GetDirectoryName(self), f); if (File.Exists(s)) File.Copy(s, Path.Combine(appDir, f), true); }
    }
    using (var r = typeof(Install).Assembly.GetManifestResourceStream("notices.txt")) using (var w = File.Create(Path.Combine(appDir, "THIRD-PARTY-NOTICES.txt"))) r.CopyTo(w);   // the licenses inside ask for it; the exe may have come alone
    Unblock(exe); foreach (string f in Extras) Unblock(Path.Combine(appDir, f));
    if (start) SetStartup(true, exe); NewLnk(AppLnks[0], exe, "--show-window"); if (!o.NoDesktop) NewLnk(AppLnks[1], exe, "--show-window"); else File.Delete(AppLnks[1]); Register(exe);
    // --silent (the Microsoft Store's install): no window, DeskGlide starts in the tray
    Process.Start(new ProcessStartInfo(exe, o.Silent ? "" : "--show-window") { UseShellExecute = false, WorkingDirectory = appDir })?.Dispose();
    said.Add("DeskGlide is installed in " + appDir + " and running. Its window is open, and its icon is in the taskbar tray. Open it again from the Start menu or the Desktop shortcut.");
    return said;
  }

  // Stop running copies: DeskGlide 6 (any DeskGlide.exe of this user but the admin control service's), and DeskGlide 5 and
  // older, which ran in PowerShell (also DeskGlide 1's deskglide.ps1 / deskglide-audio.ps1).
  // Asked first (6.0 on): it puts back the monitor it took off the desktop, releases keys and unmutes. Killed after 5 s.
  static void StopRunning(AppOptions o, string appDir) {
    int me = Environment.ProcessId, session = Process.GetCurrentProcess().SessionId;
    bool asked = EventWaitHandle.TryOpenExisting(QuitName(o.Port), out var quit); if (asked) using (quit) quit.Set();
    var until = DateTime.UtcNow.AddSeconds(asked ? 5 : 0);
    foreach (var p in Process.GetProcesses()) using (p) {   // by the start of the name: it may run as DeskGlide-6.0.0.exe
      try {
        if (!p.ProcessName.StartsWith("DeskGlide", StringComparison.OrdinalIgnoreCase) || p.Id == me || p.SessionId != session || p.MainModule.FileName.StartsWith(AdminClient.SvcDir, StringComparison.OrdinalIgnoreCase)) continue;
        if (!p.WaitForExit(Math.Max(0, (int)(until - DateTime.UtcNow).TotalMilliseconds))) p.Kill();
      } catch { }
    }
    // ponytail: the command lines of other processes need WMI, which .NET doesn't ship; PowerShell has it, once per install
    try {
      using var ps = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
        "-NoProfile -NonInteractive -Command \"Get-CimInstance Win32_Process -Filter \\\"Name = 'powershell.exe'\\\" | ? { $_.ProcessId -ne $PID -and $_.CommandLine -match '(^|[\\\\/ ''\\x22])deskglide(-audio)?\\.ps1' } | % { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }\"")
        { UseShellExecute = false, CreateNoWindow = true });
      ps.WaitForExit(20000);
    } catch { }
    Thread.Sleep(500);
  }
}
