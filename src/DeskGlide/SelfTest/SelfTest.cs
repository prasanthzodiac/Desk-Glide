using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DeskGlide;

// DeskGlide.exe --selftest [--quick]: DeskGlide.ps1 -Test's checks, ported. Runs in its own process and leaves a running
// DeskGlide alone: its files go to a temp folder (never %APPDATA%\DeskGlide or real shortcuts), its ports are derived from
// this process's id (never 6990-6993), and DeskGlide Link runs with NoInject (no hooks, no Raw Input, no SendInput).
// --quick skips the timing-sensitive parts: the link loopback and hotspot simulations and the service in console mode.
// --only link,window runs only the areas whose name contains one of those (several copies can run at once).
// 0 = every check passed; 1 = the first failure, printed as "self-check FAILED: ...".
public static partial class SelfTest {
  static string[] only;                          // --only: parts of area names; null = all
  static int n;                                  // checks passed
  static readonly AppState S = new AppState();   // the app's state, for the state message (DeskGlide.ps1's $S)
  static string Tmp;                             // everything the self-test writes goes under here
  static int Pid { get { return Environment.ProcessId; } }
  class Failed : Exception { public Failed(string m) : base(m) { } }

  public static int Run(string[] args) {
    if (GetStdHandle(-11) == IntPtr.Zero) AttachConsole(-1);   // a WinExe started from a console: print there (redirected output already works)
    bool quick = args.Any(a => Regex.IsMatch(a, "^(--|-|/)quick$", RegexOptions.IgnoreCase));
    int oi = Array.FindIndex(args, a => Regex.IsMatch(a, "^(--|-|/)only$", RegexOptions.IgnoreCase)); only = oi >= 0 && oi + 1 < args.Length ? args[oi + 1].Split(',') : null;
    bool noInject = Link.NoInject; Link.NoInject = true;
    n = 0; Tmp = Path.Combine(Path.GetTempPath(), "deskglide-selftest-" + Pid);
    try {
      Directory.CreateDirectory(Tmp);
      Area("rules", RulesChecks);
      Area("settings sync", SyncChecks);
      Area("audio", AudioChecks);
      Area("pairing and encryption", CryptoChecks);
      Area("update", UpdateChecks);
      Area("files and clipboard", TransferChecks);
      Area("drag across the edge", DragChecks);
      Area("link", LinkChecks);
      if (!quick) Area("link loopback", LoopbackChecks);
      Area("service", () => ServiceChecks(quick));
      if (only != null) { }
      else if (!quick) {
        Console.WriteLine("link loopback: moves p50/p99/max " + latMove + ", keys " + latKey + ", heartbeat RTT " + F2(rtt) + " ms, loss noticed after " + (int)lossMs + " ms, back after " + (int)backMs + " ms");
        Console.WriteLine("service: " + svcChecks + " security checks, loopback with this sender ok");
        Console.WriteLine("link hotspot (10% loss, 0..50 ms jitter, 300 ms outage): cursor jumps " + jumps + ", keys in order, recovered " + (int)recMs + " ms after the outage; " + hot);
      } else {
        Console.WriteLine("service: " + svcChecks + " security checks");
        Console.WriteLine("--quick: link loopback, hotspot and service console-mode tests skipped");
      }
      Area("install", InstallChecks);
      Area("config", ConfigChecks);
      Area("admin pairing", AdminPairChecks);
      Area("logs, diagnostics, fetch once", DiagChecks);
      Area("wake and health", WakeChecks);
      Area("alerts, media keys, mouse kept on one PC", AlertChecks);
      Area("awake, formatted copy, monitor", DeskChecks);
      Area("window", WindowChecks);
      Console.WriteLine("self-check ok (" + n + " checks)");
      return 0;
    } catch (Failed f) {
      Console.WriteLine(f.Message); return 1;
    } catch (Exception e) {   // anything unexpected is a failure too
      Console.WriteLine("self-check FAILED: " + e); return 1;
    } finally {
      Link.NoInject = noInject;
      try { Directory.Delete(Tmp, true); } catch { }
    }
  }

  static void Check(bool ok, string what) { if (!ok) throw new Failed("self-check FAILED: " + what); n++; }
  static void Area(string name, Action a) {
    if (only != null && !only.Any(o => name.Contains(o, StringComparison.OrdinalIgnoreCase))) return;
    int before = n; var t = Stopwatch.StartNew();
    a();
    Console.WriteLine(name + ": ok (" + (n - before) + " checks, " + t.ElapsedMilliseconds + " ms)");
  }

  // ---------- small helpers ----------
  static bool M(string s, string pattern) { return Regex.IsMatch(s ?? "", pattern, RegexOptions.IgnoreCase); }   // PowerShell's -match
  static bool Until(Func<bool> cond, int ms = 3000) { var t = Stopwatch.StartNew(); while (!cond() && t.ElapsedMilliseconds < ms) Thread.Sleep(5); return cond(); }
  static string H(byte[] b) { return b == null ? "" : Dg.Hex(b); }
  static string B64(byte[] b) { return Convert.ToBase64String(b); }
  static byte[] Seq(int from, int count) { var b = new byte[count]; for (int i = 0; i < count; i++) b[i] = (byte)(from + i); return b; }   // PowerShell's [byte[]](from..to)
  static byte[] Big() { var b = new byte[70000]; new Random(1).NextBytes(b); return b; }
  static string F2(double v) { return v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture); }
  static JsonObject Json(string s) { return JsonNode.Parse(s).AsObject(); }
  static Dictionary<string, string> Dict(string k, string v) { return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [k] = v }; }
  static readonly byte[] Pk = Dg.DeriveKey("abcd-efgh"), K2 = Dg.DeriveKey("ABCD EFGJ");   // the pairing key, and another PC's

  [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int which);
  [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
}
