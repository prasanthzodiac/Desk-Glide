// DeskGlide's optional SYSTEM service: lets DeskGlide Link on the other PC control admin windows, UAC prompts, the lock and
// sign-in screen, and Ctrl+Alt+Del on this PC. The security model (README, "Security model"):
// - It runs only from a folder that only administrators can change (C:\Program Files\DeskGlide), as LocalSystem.
// - It owns the receiving side of DeskGlide Link here: the UDP port, the session crypto and the reliable stream (class Link).
// - Its own key comes from a pairing the user confirms on both PCs, is stored DPAPI-protected as SYSTEM in
//   C:\ProgramData\DeskGlide\service (SYSTEM and Administrators only) and never goes back to user mode.
// - Its control pipe gives status and panic to the interactive user; pairing, unpairing, enable/disable and settings only to
//   an elevated administrator. Everything else is refused and logged.
// - Input reaches the desktop through its helper (DeskGlide.exe --helper, from the same folder), started in the console
//   session over two inherited anonymous pipes.
// It is DeskGlide.exe itself, copied to Program Files by the app's admin control setup (AdminClient) and run with --service.

namespace DeskGlide;

public static class ServiceMain {
  public static int Main(string[] args) {
    if (args.Length == 0) { System.ServiceProcess.ServiceBase.Run(new Svc()); return 0; }
    try {
      switch (args[0]) {
        case "-Console": return RunConsole(args);
        case "-SelfTest": return SvcTest.Run();
        case "-Sas": return Sas(args.Length > 1 ? args[1] : "");
      }
    } catch (Exception e) { Console.Error.WriteLine("DeskGlideService: " + e.Message); return 1; }
    Console.Error.WriteLine("DeskGlideService runs as a Windows service. Also: -SelfTest; -Sas on|off (as administrator); -Console -Data <folder> -Pipe <name> [-Port n] [-PeerPort n] [-NoInject] [-Helper <DeskGlide.exe>] [-SeedKey <base64>]");
    return 2;
  }
  public static string Exe { get { return Process.GetCurrentProcess().MainModule.FileName; } }
  // Test mode: the service's logic as the current user, with its own folder and pipe, until <Data>\stop appears. It has only
  // the user's rights, so it can't be used to gain any.
  static int RunConsole(string[] a) {
    var o = new SvcOptions { Service = false, Pipe = null, Helper = Exe };
    for (int i = 1; i < a.Length; i++) {
      string v = i + 1 < a.Length ? a[i + 1] : null;
      switch (a[i]) {
        case "-Data": o.Data = v; i++; break;
        case "-Pipe": o.Pipe = v; i++; break;
        case "-Port": o.Port = int.Parse(v); i++; break;
        case "-PeerPort": o.PeerPort = int.Parse(v); i++; break;
        case "-Helper": o.Helper = v; i++; break;
        case "-SeedKey": o.SeedKey = Convert.FromBase64String(v); i++; break;
        case "-NoInject": o.NoInject = true; break;
        default: throw new ArgumentException("unknown option " + a[i]);
      }
    }
    if (o.Data == null || o.Pipe == null || o.Pipe == SvcPipe.Name || Path.GetFullPath(o.Data).TrimEnd('\\').Equals(SvcStore.Dir, StringComparison.OrdinalIgnoreCase))
      throw new ArgumentException("console mode needs its own -Data folder and -Pipe name");
    var core = new SvcCore(o); core.Start();
    string stop = Path.Combine(o.Data, "stop");
    while (!File.Exists(stop)) Thread.Sleep(100);
    core.Stop(); File.Delete(stop); return 0;
  }
  // As administrator, from DeskGlide's setup: allow Ctrl+Alt+Del from services, or put back what was there before
  static int Sas(string v) {
    string why = SvcStore.Prepare(SvcStore.Dir, true); if (why != null) throw new InvalidOperationException(why);
    string backup = Path.Combine(SvcStore.Dir, "sas-previous.txt");
    if (v == "on") SasPolicy.Enable(Registry.LocalMachine, SasPolicy.KeyPath, backup);
    else if (v == "off") SasPolicy.Restore(Registry.LocalMachine, SasPolicy.KeyPath, backup);
    else throw new ArgumentException("-Sas on or -Sas off");
    Console.WriteLine("Ctrl+Alt+Del from DeskGlide: " + (SasPolicy.Allowed(Registry.LocalMachine, SasPolicy.KeyPath) ? "allowed" : "not allowed"));
    return 0;
  }
}
