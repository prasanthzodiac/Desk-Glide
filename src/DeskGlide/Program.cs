namespace DeskGlide;

// One exe, several modes: the app, the admin control service and its helper on the sign-in screen, install and uninstall,
// and the elevated admin control setup the app starts.
static class Program {
  [STAThread]
  static int Main(string[] args) {
    string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";
    string[] rest = args.Length > 0 ? args[1..] : args;
    switch (mode) {
      case "--service": return ServiceMain.Main(rest);
      case "--helper": return HelperMain.Main(rest);
      case "--selftest": return SelfTest.Run(rest);   // its own process: the engine's test switches (Link.NoInject) are static
    }
    AppOptions o;
    try { o = AppOptions.Parse(args); } catch (Exception e) { Show(new List<string> { e.Message }, true); return 2; }
    if (o.Wait > 0) try { using var p = Process.GetProcessById(o.Wait); p.WaitForExit(30000); } catch { }   // the copy that installed this update quits first
    if (o.ServiceSetup || o.ServiceRemove || o.ServiceRepair) return AdminClient.Run(o);
    if (o.Install || o.Uninstall) {
      // exit codes for the Microsoft Store: 0 installed (or removed), 1 failed
      try { var said = Install.Run(o); if (!o.Silent) Show(said, false); return 0; } catch (Exception e) { if (!o.Silent) Show(new List<string> { "DeskGlide: " + e.Message }, true); return 1; }
    }
    if (o.Shot != null) return Shot(o);
    if (o.Logo != null) {   // build/Make-Release.ps1: the MSIX logos, drawn like the tray icon
      Directory.CreateDirectory(o.Logo);
      foreach (var (f, size, art) in new[] { ("Square44x44Logo.png", 44, 44), ("StoreLogo.png", 50, 50), ("Square150x150Logo.png", 150, 96) })
        using (var b = new System.Drawing.Bitmap(size, size)) using (var icon = Dg.DrawIcon(art, 0)) {
          using (var g = System.Drawing.Graphics.FromImage(b)) g.DrawImage(icon, (size - art) / 2, (size - art) / 2, art, art);
          b.Save(Path.Combine(o.Logo, f), System.Drawing.Imaging.ImageFormat.Png);
        }
      return 0;
    }
    return App(o);
  }

  static int App(AppOptions o) {
    if (o.Console && !AttachConsole(-1)) AllocConsole();   // --console: output to this console instead of the tray, for debugging
    Directory.CreateDirectory(o.ConfigDir);
    using var mutex = new Mutex(false, "Local\\DeskGlide-" + o.Port);   // one copy per user (DeskGlide 5 uses the same names)
    using var showEvt = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\DeskGlide-show-" + o.Port);
    bool owned; try { owned = mutex.WaitOne(0); } catch (AbandonedMutexException) { owned = true; }
    if (!owned) { showEvt.Set(); if (o.Console) Console.WriteLine("DeskGlide is already running; showing its window."); return 0; }
    if (Install.SamePath(Path.GetDirectoryName(Environment.ProcessPath), Install.AppDir(o.DataDir))) try { Install.Register(Environment.ProcessPath); } catch { }   // Settings > Apps shows this version
    var core = new AppCore(o, showEvt);
    Tray tray = null; MainWindow win = null;
    void ShowWin() { win ??= new MainWindow(core, tray != null); win.ShowWindow(); }   // made the first time it is shown
    try {
      if (!o.Console) tray = new Tray(core, ShowWin);   // --console: output to the console instead
      core.Updated += () => { tray?.Refresh(); win?.Refresh(); };
      core.ShowRequested += ShowWin;
      core.ExitRequested += System.Windows.Forms.Application.Exit;
      core.Start();
      var timer = new System.Windows.Forms.Timer { Interval = AppCore.TickMs };
      timer.Tick += (s, e) => core.Tick();
      timer.Start();
      if (o.ShowWindow || (!o.Console && core.S.Key == null)) ShowWin();   // first run: the setup guide
      System.Windows.Forms.Application.Run();   // message loop: the timer, hotkeys and clipboard changes (MsgWin)
      return 0;
    } catch (Exception e) {
      string msg = "DeskGlide stopped: " + e.Message;
      try { File.AppendAllText(core.LogPath, msg + "\r\n"); } catch { }
      if (o.Console) Console.Error.WriteLine(msg); else System.Windows.Forms.MessageBox.Show(msg, "DeskGlide", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
      return 1;
    } finally {
      core.Stop();
      tray?.Dispose();
      mutex.ReleaseMutex();
    }
  }

  // --shot <png> [--theme light|dark]: the window rendered off screen to a PNG, then quit. Safe beside a running DeskGlide:
  // no mutex, no core.Start (sockets, hooks, audio, hotkeys), and the settings are read from a copy in %TEMP%, so nothing
  // in %APPDATA%\DeskGlide is written. Peer state is what config.json remembers (not online).
  static int Shot(AppOptions o) {
    string png = Path.GetFullPath(o.Shot), dir = Path.Combine(Path.GetTempPath(), "DeskGlide-shot-" + Environment.ProcessId);
    Directory.CreateDirectory(dir);
    try {
      string cfg = Path.Combine(o.ConfigDir, "config.json");
      if (File.Exists(cfg)) File.Copy(cfg, Path.Combine(dir, "config.json"));
      o.ConfigDir = dir;
      var core = new AppCore(o, null);
      core.C = Config.Load(core.CfgPath, o.Name); core.S.Screen = o.Name;
      if (core.C.Key != "") core.S.Key = Convert.FromBase64String(core.C.Key);
      core.S.PeerInput = core.C.PeerIn; core.S.PeerInputs = core.C.PeerInputs;
      core.S.IconState = core.C.Paused || core.C.Peer == "" ? 3 : 0;
      core.RefreshMonitors();   // lists them only, no DDC/CI
      var win = new MainWindow(core, false, true);
      win.ShowWindow();
      var t = new System.Windows.Forms.Timer { Interval = 1500 };   // layout, fonts and images settle first
      t.Tick += (s, e) => { t.Stop(); try { win.SaveShot(png); } finally { System.Windows.Forms.Application.Exit(); } };
      t.Start();
      System.Windows.Forms.Application.Run();
      return File.Exists(png) ? 0 : 1;
    } finally { try { Directory.Delete(dir, true); } catch { } }
  }

  // --install / --uninstall: to the console that started them, else in a message box (double-clicked)
  static void Show(List<string> lines, bool error) {
    if (AttachConsole(-1)) { foreach (string l in lines) Console.WriteLine(l); return; }
    System.Windows.Forms.MessageBox.Show(string.Join("\n\n", lines), "DeskGlide", System.Windows.Forms.MessageBoxButtons.OK,
      error ? System.Windows.Forms.MessageBoxIcon.Error : System.Windows.Forms.MessageBoxIcon.Information);
  }
  [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
  [DllImport("kernel32.dll")] static extern bool AllocConsole();
}
