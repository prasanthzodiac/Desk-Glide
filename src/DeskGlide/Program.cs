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
    }
    AppOptions o;
    try { o = AppOptions.Parse(args); } catch (Exception e) { Show(new List<string> { e.Message }, true); return 2; }
    if (o.Wait > 0) try { using var p = Process.GetProcessById(o.Wait); p.WaitForExit(30000); } catch { }   // the copy that installed this update quits first
    if (o.ServiceSetup || o.ServiceRemove) return AdminClient.Run(o);
    if (o.Install || o.Uninstall) {
      try { Show(Install.Run(o), false); return 0; } catch (Exception e) { Show(new List<string> { "DeskGlide: " + e.Message }, true); return 1; }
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
    var core = new AppCore(o, showEvt);
    try {
      core.Start();
      core.ExitRequested += System.Windows.Forms.Application.Exit;
      // TODO(window): create the tray icon and the window here (not with --console alone) and bind them to core:
      // Updated -> refresh the window and the tray menu (core.TrayText, S.IconState); Said -> a balloon for "error"/"info";
      // ShowRequested -> show the window. Show it now if o.ShowWindow or core.S.Key == null (first run: the setup guide).
      // The tray's Quit calls Application.Exit. Until then the app runs headless.
      var timer = new System.Windows.Forms.Timer { Interval = AppCore.TickMs };
      timer.Tick += (s, e) => core.Tick();
      timer.Start();
      System.Windows.Forms.Application.Run();   // message loop: the timer, hotkeys and clipboard changes (MsgWin)
      return 0;
    } catch (Exception e) {
      string msg = "DeskGlide stopped: " + e.Message;
      try { File.AppendAllText(core.LogPath, msg + "\r\n"); } catch { }
      if (o.Console) Console.Error.WriteLine(msg); else System.Windows.Forms.MessageBox.Show(msg, "DeskGlide", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
      return 1;
    } finally {
      core.Stop();
      mutex.ReleaseMutex();
    }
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
