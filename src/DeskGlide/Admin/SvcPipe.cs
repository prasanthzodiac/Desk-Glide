namespace DeskGlide;

// DeskGlide's optional SYSTEM service (DeskGlide.exe --service), seen from the app: one line out, one line back over its control
// pipe. Status and panic work for anyone; everything else the service accepts only from an elevated administrator.
public static class SvcPipe {
  public const string Name = "DeskGlideService";
  // The service is DeskGlide.exe itself, copied to Program Files and run with --service (DeskGlide 5 compiled a DeskGlideService.exe there)
  public static string Exe { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"DeskGlide\DeskGlide.exe"); } }
  public static bool Installed { get { return File.Exists(Exe) || File.Exists(Path.Combine(Path.GetDirectoryName(Exe), "DeskGlideService.exe")); } }   // DeskGlide 5's still answers on the same pipe
  // The reply, or null if nothing answered. service: the pipe's server must be a SYSTEM service, not a program that took
  // the pipe's name first; false only for the self-test's console-mode service.
  // Identification level: the service can check who asks, but can't act as the caller.
  public static string Call(string pipe, string line, int timeoutMs, bool service) {
    try {
      using (var c = new System.IO.Pipes.NamedPipeClientStream(".", pipe, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.None, System.Security.Principal.TokenImpersonationLevel.Identification)) {
        c.Connect(timeoutMs);
        if (service && !ServerIs(c.SafePipeHandle.DangerousGetHandle())) { LastError = "the pipe's server isn't DeskGlide's service"; return null; }
        var b = Encoding.UTF8.GetBytes(line.Replace("\n", " ") + "\n"); c.Write(b, 0, b.Length); c.Flush();
        var t = System.Threading.Tasks.Task.Run(() => new StreamReader(c, Encoding.UTF8).ReadLine());
        return t.Wait(timeoutMs + 2000) ? t.Result : null;
      }
    } catch (Exception e) { LastError = e.Message; return null; }
  }
  public static volatile string LastError;
  // A normal user can't open a SYSTEM service's process (5.2 checked its file path that way, so the app never reached the
  // service). The pipe's owner is readable, though: a pipe owned by SYSTEM or Administrators in session 0 was made by a
  // SYSTEM service or an admin, both of which could replace DeskGlide's service anyway. LOCAL/NETWORK SERVICE own their own.
  public static bool ServerIs(IntPtr pipe) {
    uint sess; if (!GetNamedPipeServerSessionId(pipe, out sess) || sess != 0) return false;   // only services run in session 0 (asked of the pipe: ProcessIdToSessionId needs the process too)
    IntPtr owner, sd; if (GetSecurityInfo(pipe, 6, 1, out owner, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out sd) != 0) return false;   // SE_KERNEL_OBJECT, OWNER
    try { return TrustedOwner(new System.Security.Principal.SecurityIdentifier(owner)); } finally { LocalFree(sd); }
  }
  public static bool TrustedOwner(System.Security.Principal.SecurityIdentifier s) {
    return s.IsWellKnown(System.Security.Principal.WellKnownSidType.LocalSystemSid) || s.IsWellKnown(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid);
  }
  // The app polls the service's status on its own thread, so a missing or busy service never stalls the window
  public static volatile string Last; static Thread watch;
  public static void Watch() {
    if (watch != null) return;
    watch = new Thread(() => { while (true) { Last = Installed ? Call(Name, "status", 500, true) : null; Thread.Sleep(2000); } });
    watch.IsBackground = true; watch.Start();
  }
  [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerSessionId(IntPtr pipe, out uint session);
  [DllImport("advapi32.dll")] static extern uint GetSecurityInfo(IntPtr h, int type, int info, out IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl, out IntPtr sd);
  [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
}
