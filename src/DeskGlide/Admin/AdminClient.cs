using System.ServiceProcess;
using System.Text.Json.Nodes;

namespace DeskGlide;

// Admin control, set up from the app: DeskGlide.exe --service-setup / --service-remove / --service-repair, run elevated in their own console
// window after one Windows prompt. The setup copies this same DeskGlide.exe into C:\Program Files\DeskGlide (only
// administrators can change it) and registers it as the service (--service); the service never runs anything from a folder
// a user can change, its helper included (DeskGlide.exe --helper from the same folder). Like any installer, it trusts
// DeskGlide.exe as it is when you approve Windows' prompt.
public static class AdminClient {
  public static string SvcDir { get { return SvcStore.AppDir; } }
  public static bool Installed { get { return SvcPipe.Installed; } }
  const string DisplayName = "DeskGlide admin control";
  const string Description = "Lets DeskGlide on your other PC control this PC's admin windows, UAC prompts and lock screen. Turn it off in DeskGlide.";
  static readonly string[] Old5 = { "DeskGlideService.exe", "DeskGlideHelper.exe", "DeskGlide.cs", "DeskGlideService.cs", "DeskGlideHelper.cs" };   // DeskGlide 5 compiled the service there

  // This exe again, elevated (Windows asks). false if the permission wasn't given.
  public static bool RunElevated(string args, bool wait) {
    try {
      using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath, args) { UseShellExecute = true, Verb = "runas" });
      if (wait) p?.WaitForExit();
      return true;
    } catch { return false; }
  }

  public static int Run(AppOptions o) {
    AllocConsole(); Console.Title = "DeskGlide admin control";
    int rc = 0;
    try {
      if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
        throw new InvalidOperationException("Admin control is set up from the DeskGlide window, which asks Windows for permission first.");
      if (o.ServiceRemove) Remove();
      else if (o.ServiceRepair) { InstallService(); Say("Admin control is repaired. Its pairing is kept.", ConsoleColor.Green); }   // the key stays in ProgramData
      else { InstallService(); Pair(o); Console.WriteLine(); Say("Admin control is on.", ConsoleColor.Green); }
    } catch (Exception e) { Say("Admin control: " + e.Message, ConsoleColor.Red); rc = 1; }
    if (o.ServiceRepair && rc == 0) Thread.Sleep(2500);   // one click: nothing to answer, so it closes by itself
    else Ask("Press Enter to close");
    return rc;
  }

  // Why admin control needs repairing (Rules.AdminRepair), or null. Every few seconds from the app: the installed exe's
  // version is read again only when its file time changes.
  static DateTime svcAt = DateTime.MaxValue; static Version svcVer;
  static readonly Version AppVer = FileVer(Environment.ProcessPath); static readonly DateTime AppWrite = File.GetLastWriteTimeUtc(Environment.ProcessPath);
  static Version FileVer(string exe) { try { var v = FileVersionInfo.GetVersionInfo(exe); return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart); } catch { return null; } }
  public static string RepairReason(bool answers) {
    string exe = SvcPipe.Exe; bool has = File.Exists(exe);
    DateTime w = has ? File.GetLastWriteTimeUtc(exe) : DateTime.MinValue;
    if (w != svcAt) { svcAt = w; svcVer = has ? FileVer(exe) : null; }
    return Rules.AdminRepair(Installed, !has && File.Exists(Path.Combine(SvcDir, "DeskGlideService.exe")), answers, svcVer, w, AppVer, AppWrite);
  }
  static void Say(string text, ConsoleColor c) { var was = Console.ForegroundColor; Console.ForegroundColor = c; Console.WriteLine(text); Console.ForegroundColor = was; }
  static string Ask(string prompt) { Console.Write(prompt + ": "); return Console.ReadLine() ?? ""; }   // as Read-Host
  static bool Yes(string answer) { return System.Text.RegularExpressions.Regex.IsMatch(answer, @"^\s*y", System.Text.RegularExpressions.RegexOptions.IgnoreCase); }

  static ServiceController Find() { return Array.Find(ServiceController.GetServices(), s => s.ServiceName.Equals(SvcPipe.Name, StringComparison.OrdinalIgnoreCase)); }
  static void StopService(ServiceController s) { s.Refresh(); if (s.Status != ServiceControllerStatus.Stopped) { s.Stop(); s.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20)); } }
  static string Tool(string exe, params string[] args) {   // runs a Windows tool; its output, or throws with it
    var si = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
    foreach (string a in args) si.ArgumentList.Add(a);
    using var p = Process.Start(si);
    string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd(); p.WaitForExit();
    if (p.ExitCode != 0) throw new InvalidOperationException(exe + " failed: " + o.Trim());
    return o;
  }

  static void InstallService() {
    Console.WriteLine("Installing the DeskGlide service...");
    using var old = Find();
    if (old != null) StopService(old);
    Directory.CreateDirectory(SvcDir);
    // Program Files already lets only administrators change it; this makes sure: SYSTEM and Administrators full, Users read
    Tool("icacls.exe", SvcDir, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F", "*S-1-5-32-545:(OI)(CI)RX", "/Q");
    foreach (string f in Old5) File.Delete(Path.Combine(SvcDir, f));
    for (int i = 0; ; i++) {   // Windows says "stopped" a moment before the service's process, and its helper, are gone
      try { File.Copy(Environment.ProcessPath, SvcPipe.Exe, true); break; }
      catch (Exception e) when (i < 20 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(500); }
    }
    string runtime = Path.Combine(SvcDir, "runtime"); try { Directory.Delete(runtime, true); } catch { }   // what an older version unpacked
    Tool("icacls.exe", SvcDir, "/setowner", "*S-1-5-32-544", "/T", "/Q");
    string bin = "\"" + SvcPipe.Exe + "\" --service";
    if (old == null) Tool("sc.exe", "create", SvcPipe.Name, "binPath=", bin, "DisplayName=", DisplayName, "start=", "auto");
    else Tool("sc.exe", "config", SvcPipe.Name, "binPath=", bin);   // DeskGlide 5's service ran DeskGlideService.exe
    // DeskGlide.exe unpacks its DLLs before it runs: for the service into its own protected folder, not SYSTEM's temp folder,
    // where on older Windows 10 any user can put files. The helper inherits this.
    using (var rk = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + SvcPipe.Name, true))
      rk.SetValue("Environment", new[] { "DOTNET_BUNDLE_EXTRACT_BASE_DIR=" + runtime }, RegistryValueKind.MultiString);
    Tool("sc.exe", "description", SvcPipe.Name, Description);
    Tool("sc.exe", "failure", SvcPipe.Name, "reset=", "86400", "actions=", "restart/5000/restart/5000/restart/60000");
    using (var s = Find()) s.Start();
    var t0 = DateTime.UtcNow;
    while (SvcPipe.Call(SvcPipe.Name, "status", 1000, true) == null && (DateTime.UtcNow - t0).TotalSeconds < 15) Thread.Sleep(300);
    if (SvcPipe.Call(SvcPipe.Name, "status", 1000, true) == null) throw new InvalidOperationException("The service doesn't answer. Its log: " + Path.Combine(SvcStore.Dir, "service.log"));
    Console.WriteLine("The service is running.");
  }

  // The setup's half of the exchange (AppCore.AdminPairing is the other): the hash of its public key, the first answer, then
  // the key itself until the other PC says it shows the number. The service's key, or null if nobody answered.
  internal static byte[] Exchange(UdpClient u, byte[] key, string me, string id, IPEndPoint to, int seconds, out string check) {
    check = null; u.Client.ReceiveTimeout = 500;
    using var p = new SvcPair(); byte[] mine = p.Pub;
    JsonObject Ask(string adm, string field, byte[] v, string want, int secs) {   // sent every 2 s until the wanted reply comes
      byte[] b = Encoding.UTF8.GetBytes(Dg.Seal(key, new JsonObject { ["n"] = me, ["adm"] = adm, ["id"] = id, [field] = Convert.ToBase64String(v) }.ToJsonString()));
      for (var end = DateTime.UtcNow.AddSeconds(secs); DateTime.UtcNow < end;) {
        u.Send(b, b.Length, to);
        for (var until = DateTime.UtcNow.AddSeconds(2); DateTime.UtcNow < until;) {
          var ep = new IPEndPoint(IPAddress.Any, 0); byte[] raw;
          try { raw = u.Receive(ref ep); } catch { continue; }
          string json = Dg.Open(key, Encoding.UTF8.GetString(raw)); if (json == null) continue;
          if (JsonNode.Parse(json) is JsonObject m && Ps.Str(m["adm"]) == want && Ps.Str(m["id"]) == id) return m;
        }
      }
      return null;
    }
    var a = Ask("commit", "c", SvcPair.Commit(mine), "answer", seconds); if (a == null) return null;
    byte[] theirs; try { theirs = Convert.FromBase64String(Ps.Str(a["pub"])); } catch { return null; }
    byte[] k = p.Finish(mine, theirs, theirs, out check);   // the first answer counts: the key is fixed before ours is known
    return k != null && Ask("reveal", "pub", mine, "shown", 20) != null ? k : null;
  }

  // The service's own key: an ECDH exchange with the other PC under the pairing key, confirmed by the user comparing a number
  // on both screens (SvcPair). The key then goes to the service over its pipe, which takes it only from an elevated administrator.
  static void Pair(AppOptions o) {
    byte[] key = Convert.FromBase64String(o.SetupKey ?? ""); var ip = IPAddress.Parse(o.SetupPeer ?? "");
    string peer = o.SetupPeerName ?? "";
    if (!System.Text.RegularExpressions.Regex.IsMatch(peer, "^[A-Za-z0-9._-]{1,63}$")) throw new ArgumentException("bad PC name " + peer);
    byte[] k = null; string chk = null, id = Dg.Hex(Dg.Random(8));
    var to = new IPEndPoint(ip, o.PeerPort);
    using (var u = new UdpClient(0)) {
      Console.WriteLine("Pairing with " + peer + " (" + ip + "). This version of DeskGlide, or a newer one, must be running there...");
      k = Exchange(u, key, o.Name, id, to, 120, out chk);
      if (k == null) throw new InvalidOperationException(peer + " didn't answer. Install this version of DeskGlide there too and keep it running, then turn admin control on again.");
      Console.WriteLine(); Say("      " + chk, ConsoleColor.Cyan); Console.WriteLine();
      if (!Yes(Ask("DeskGlide on " + peer + " shows a number now. Is it " + chk + "? Type y and press Enter if it is")))
        throw new InvalidOperationException("Not paired: the numbers must match. If they didn't, a program on this PC or your network may be in between.");
      string r = SvcPipe.Call(SvcPipe.Name, "pair " + Convert.ToBase64String(k) + " " + o.SetupPeer + " " + peer, 5000, true);
      if (r != "ok") throw new InvalidOperationException("The service didn't take the pairing: " + (r ?? SvcPipe.LastError));
      byte[] done = Encoding.UTF8.GetBytes(Dg.Seal(key, new JsonObject { ["n"] = o.Name, ["adm"] = "done", ["id"] = id, ["proof"] = Convert.ToBase64String(SvcPair.Proof(k, id)) }.ToJsonString()));
      for (int i = 0; i < 3; i++) { u.Send(done, done.Length, to); Thread.Sleep(300); }
    }
    Console.WriteLine("Paired. " + peer + " can now use this PC's admin windows, UAC prompts and lock screen.");
    Console.WriteLine();
    Console.WriteLine("Ctrl+Alt+Del can't travel between PCs: Windows always handles it on the PC where it is pressed. DeskGlide can press it");
    Console.WriteLine("here when you press Ctrl+Alt+End on " + peer + ". That needs the Windows policy 'Disable or enable software Secure");
    Console.WriteLine("Attention Sequence' set to allow services (SoftwareSASGeneration = 1 under HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\");
    Console.WriteLine("Policies\\System). Other services on this PC could then press Ctrl+Alt+Del too (they already run as SYSTEM). Turning admin");
    Console.WriteLine("control off puts the old value back.");
    bool sas = Yes(Ask("Allow Ctrl+Alt+Del? Type y and press Enter to allow it, or just press Enter for no"));
    ServiceMain.Main(new[] { "-Sas", sas ? "on" : "off" });   // what DeskGlide 5 ran as DeskGlideService.exe -Sas
  }

  static void Remove() {
    if (Installed) ServiceMain.Main(new[] { "-Sas", "off" });   // the Ctrl+Alt+Del policy as it was before DeskGlide
    using (var s = Find()) if (s != null) { StopService(s); Tool("sc.exe", "delete", SvcPipe.Name); }
    foreach (var p in Process.GetProcesses()) using (p) {   // the helper (DeskGlide.exe --helper, or DeskGlide 5's DeskGlideHelper.exe) from that folder
      try { if ((p.ProcessName == "DeskGlide" || p.ProcessName == "DeskGlideHelper") && p.Id != Environment.ProcessId && p.MainModule.FileName.StartsWith(SvcDir + "\\", StringComparison.OrdinalIgnoreCase)) p.Kill(); } catch { }
    }
    Thread.Sleep(500);
    foreach (string d in new[] { SvcDir, SvcStore.Dir }) if (Directory.Exists(d)) Directory.Delete(d, true);
    string parent = Path.GetDirectoryName(SvcStore.Dir);
    if (Directory.Exists(parent) && Directory.GetFileSystemEntries(parent).Length == 0) Directory.Delete(parent);
    Console.WriteLine("Admin control removed: the service, its program folder and its key are gone.");
  }

  [DllImport("kernel32.dll")] static extern bool AllocConsole();
}
