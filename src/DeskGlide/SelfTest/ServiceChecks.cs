using System.Linq;
using System.Text.RegularExpressions;

namespace DeskGlide;

// Admin control: the service's own security self-test (SvcTest, in this process), then (not with --quick) the service in
// console mode: DeskGlide.exe --service -Console as this user, a temp folder, its own pipe and test ports, -NoInject (its
// helper, DeskGlide.exe --helper, logs what it would inject), receiving from an engine here over loopback.
public static partial class SelfTest {
  static int svcChecks;

  static void ServiceChecks(bool quick) {
    var sw = new StringWriter(); var stdout = Console.Out; string err = null;
    Console.SetOut(sw);
    try { SvcTest.Run(); } catch (Exception e) { err = e.Message; } finally { Console.SetOut(stdout); }
    string text = sw.ToString(); var m = Regex.Match(text, @"service self-test ok \((\d+) checks\)");
    Check(err == null && m.Success, "service self-test: " + (err ?? text.Trim().Split('\n').LastOrDefault()));
    svcChecks = int.Parse(m.Groups[1].Value);
    foreach (string l in text.Split('\n')) if (Regex.IsMatch(l, @"^(  \w|authorization|this process|paths|pairing)")) Console.WriteLine("  " + l.TrimEnd('\r'));
    if (quick) return;

    string exe = Environment.ProcessPath;
    Check(Ps.Eq(Path.GetFileName(exe), "DeskGlide.exe"), "service: the self-test runs from DeskGlide.exe, which is also the service (" + exe + ")");
    Check(Link.NoInject, "service: NoInject is on");
    int lp = 47300 + Pid % 400;
    string sd = Path.Combine(Tmp, "svc"), sl = Path.Combine(sd, "service.log"), pipe = "DeskGlideTest-" + Pid;
    Directory.CreateDirectory(sd);
    bool Logged(string pat) {
      try { using var fs = new FileStream(sl, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return M(new StreamReader(fs).ReadToEnd(), pat); } catch { return false; }
    }
    string Tail() { try { using var fs = new FileStream(sl, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); return string.Join(" | ", new StreamReader(fs).ReadToEnd().Split('\n').Select(x => x.Trim()).Where(x => x != "").TakeLast(4)); } catch { return ""; } }
    var sp = Process.Start(new ProcessStartInfo(exe, "--service -Console -Data \"" + sd + "\" -Pipe " + pipe + " -Port " + (lp + 1) + " -PeerPort " + lp + " -NoInject -SeedKey " + B64(Pk)) { UseShellExecute = false, CreateNoWindow = true });
    var helpers = new List<Process>(); Link A = null; bool exited, helperLeft;
    try {
      A = TestLink(One, "PC-A"); A.Sender = true; A.Dir = 'r'; A.SetCursor(1900, 540); A.Start(lp, lp + 1);
      // the helper can take 8+ s to start on a busy PC
      Check(Until(() => A.Up && A.HasRemote, 15000) && Until(() => Logged("helper: input desktop: "), 5000), "service: connected; its helper follows the input desktop and reports the monitors (up " + A.Up + ", monitors " + A.HasRemote + "; log: " + Tail() + ")");
      helpers = Process.GetProcessesByName("DeskGlide").Where(p => ParentOf(p) == sp.Id).ToList();   // its helper: DeskGlide.exe --helper, a child of this test's service only
      A.FeedMouse(30, 0, 0, 0); Check(Until(() => A.Active) && Until(() => Logged(@"would inject mouse -?\d+,-?\d+ data 0 flags C001")), "service: across the edge, an absolute move through the helper");
      A.FeedKey(0x41, 0x1E, 0, 1); A.FeedKey(0x41, 0x1E, 0x80, 2);
      Check(Until(() => Logged("would inject key vk 00 sc 1E flags 8") && Logged("would inject key vk 00 sc 1E flags 10")), "service: a key down and up by scan code");
      A.FeedKey(0xA2, 0x1D, 0, 3); A.FeedKey(0xA4, 0x38, 0, 4); A.FeedKey(0x23, 0x4F, 1, 5); A.FeedKey(0x23, 0x4F, 0x81, 6);
      Check(Until(() => Logged(@"would press Ctrl\+Alt\+Del \(SendSAS\)")) && !Logged("sc 4F"), "service: Ctrl+Alt+End presses Ctrl+Alt+Del (SendSAS), End itself not injected");
      string s1 = SvcPipe.Call(pipe, "status", 2000, false);
      Check(M(s1, "^ok enabled=1 paired=1 link=1 up=1 controlled=1 helper=1"), "service pipe: status for a normal user: " + s1);
      bool elevated; using (var me = WindowsIdentity.GetCurrent()) elevated = SvcAuth.ElevatedAdmin(me);
      if (elevated) Console.WriteLine("  running elevated: 'pairing and settings refused for a non-elevated user' not checked");
      else {
        var deny = new[] { "pair " + B64(new byte[32]) + " - -", "unpair", "disable", "enable", "peer 1.2.3.4", "bogus" }.Select(v => SvcPipe.Call(pipe, v, 2000, false)).ToList();
        Check(deny.All(r => r == "refused") && Logged("refused 'pair' from .*only an elevated administrator"), "service pipe: pairing and settings refused for a non-elevated user, and logged");
      }
      Check(SvcPipe.Call(pipe, "status", 2000, true) == null, "service pipe: the app talks only to the installed service in session 0");
      // as a normal user (5.2 couldn't, so the app never saw its service): Windows' service control manager passes, a LOCAL SERVICE pipe doesn't
      Check(ServerOk("ntsvcs") && !ServerOk("eventlog"), "service pipe: a SYSTEM service is recognised by its pipe owner, other services are not");
      Check(SvcPipe.Call(pipe, "panic", 2000, false) == "ok" && Until(() => M(SvcPipe.Call(pipe, "status", 2000, false), "controlled=0")) && Until(() => Logged("sc 1D flags 10") && Logged("sc 38 flags 10")), "service pipe: panic ends control, releases the held Ctrl and Alt");
      byte[] bad = LinkProto.Seal(Dg.DeriveKey("zzzz-zzzz"), 0, Seq(1, 8), new byte[20], 20, LinkProto.Version);
      using (var u = new UdpClient()) for (int i = 0; i < 200; i++) u.Send(bad, bad.Length, "127.0.0.1", lp + 1);
      Thread.Sleep(300);
      string s2 = SvcPipe.Call(pipe, "status", 2000, false); var rm = Regex.Match(s2 ?? "", @"refused=(\d+)");
      Check(rm.Success && int.Parse(rm.Groups[1].Value) >= 150 && M(s2, "up=1"), "service: a flood of 200 hellos under another key dropped unchecked past the rate limit, session up (" + s2 + ")");
    } finally {
      A?.Stop();
      try { File.WriteAllText(Path.Combine(sd, "stop"), ""); } catch { }
      exited = sp.WaitForExit(8000);
      if (!exited) try { sp.Kill(true); } catch { }
      Thread.Sleep(300);
      helperLeft = helpers.Any(h => !h.HasExited);
      foreach (var h in helpers) try { if (!h.HasExited) h.Kill(); } catch { }   // never leave one behind, even after a failure
    }
    Check(exited, "service: stops cleanly");
    Check(!helperLeft, "service: its helper exits with it");
  }

  [StructLayout(LayoutKind.Sequential)] struct BasicInfo { public IntPtr ExitStatus, Peb, Affinity, Priority, Pid, Parent; }   // PROCESS_BASIC_INFORMATION
  [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int cls, ref BasicInfo info, int len, out int ret);
  static int ParentOf(Process p) { try { var b = new BasicInfo(); return NtQueryInformationProcess(p.Handle, 0, ref b, Marshal.SizeOf(b), out _) == 0 ? (int)b.Parent : -1; } catch { return -1; } }
  static bool ServerOk(string name) {
    using var c = new NamedPipeClientStream(".", name, PipeDirection.InOut);
    try { c.Connect(1000); return SvcPipe.ServerIs(c.SafePipeHandle.DangerousGetHandle()); } catch { return false; }
  }
}
