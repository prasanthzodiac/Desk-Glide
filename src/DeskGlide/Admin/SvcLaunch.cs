namespace DeskGlide;

// Starting the helper with only its two pipe handles inherited (PROC_THREAD_ATTRIBUTE_HANDLE_LIST: none of the service's
// sockets or files leak into it). session: run as SYSTEM in that session, on winsta0\default (the helper then follows the
// input desktop); uint.MaxValue: as this process (console mode).
public static class SvcLaunch {
  public static IntPtr Start(string exe, string args, uint session, IntPtr stdin, IntPtr stdout, out string err) {
    err = null; IntPtr tok = IntPtr.Zero, dup = IntPtr.Zero, list = IntPtr.Zero, handles = IntPtr.Zero; bool listOk = false;
    try {
      if (session != uint.MaxValue) {
        if (!OpenProcessToken(GetCurrentProcess(), 0x1 | 0x2 | 0x8 | 0x80 | 0x100, out tok)) return Fail(out err, "OpenProcessToken");   // ASSIGN_PRIMARY, DUPLICATE, QUERY, ADJUST_DEFAULT, ADJUST_SESSIONID
        if (!DuplicateTokenEx(tok, 0x2000000, IntPtr.Zero, 2, 1, out dup)) return Fail(out err, "DuplicateTokenEx");   // MAXIMUM_ALLOWED, SecurityImpersonation, TokenPrimary
        if (!SetTokenInformation(dup, 12, ref session, 4)) return Fail(out err, "SetTokenInformation(TokenSessionId)");
      }
      IntPtr size = IntPtr.Zero; InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
      list = Marshal.AllocHGlobal(size);
      if (!InitializeProcThreadAttributeList(list, 1, 0, ref size)) return Fail(out err, "InitializeProcThreadAttributeList");
      listOk = true;
      handles = Marshal.AllocHGlobal(2 * IntPtr.Size); Marshal.WriteIntPtr(handles, 0, stdin); Marshal.WriteIntPtr(handles, IntPtr.Size, stdout);
      if (!UpdateProcThreadAttribute(list, 0, (IntPtr)0x20002, handles, (IntPtr)(2 * IntPtr.Size), IntPtr.Zero, IntPtr.Zero)) return Fail(out err, "UpdateProcThreadAttribute");
      var si = new STARTUPINFOEX(); si.StartupInfo.cb = Marshal.SizeOf(typeof(STARTUPINFOEX)); si.lpAttributeList = list;
      si.StartupInfo.dwFlags = 0x100; si.StartupInfo.hStdInput = stdin; si.StartupInfo.hStdOutput = stdout;   // STARTF_USESTDHANDLES
      si.StartupInfo.lpDesktop = @"winsta0\default";
      var cmd = new StringBuilder("\"" + exe + "\"" + (string.IsNullOrEmpty(args) ? "" : " " + args));
      const uint flags = 0x80000 | 0x08000000;   // EXTENDED_STARTUPINFO_PRESENT, CREATE_NO_WINDOW
      PROCESS_INFORMATION pi; string dir = Path.GetDirectoryName(exe);
      bool ok = dup != IntPtr.Zero ? CreateProcessAsUser(dup, exe, cmd, IntPtr.Zero, IntPtr.Zero, true, flags, IntPtr.Zero, dir, ref si, out pi)
                                   : CreateProcess(exe, cmd, IntPtr.Zero, IntPtr.Zero, true, flags, IntPtr.Zero, dir, ref si, out pi);
      if (!ok) return Fail(out err, "CreateProcess");
      CloseHandle(pi.hThread); return pi.hProcess;
    } finally {
      if (listOk) DeleteProcThreadAttributeList(list);
      if (list != IntPtr.Zero) Marshal.FreeHGlobal(list);
      if (handles != IntPtr.Zero) Marshal.FreeHGlobal(handles);
      if (dup != IntPtr.Zero) CloseHandle(dup);
      if (tok != IntPtr.Zero) CloseHandle(tok);
    }
  }
  static IntPtr Fail(out string err, string what) { err = what + " failed (error " + Marshal.GetLastWin32Error() + ")"; return IntPtr.Zero; }
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct STARTUPINFO {
    public int cb; public string lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
    public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
  }
  [StructLayout(LayoutKind.Sequential)] struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }
  [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
  [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
  [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr t);
  [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr t, uint access, IntPtr sa, int level, int type, out IntPtr dup);
  [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(IntPtr t, int cls, ref uint info, int len);
  [DllImport("kernel32.dll", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
  [DllImport("kernel32.dll", SetLastError = true)] static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr retSize);
  [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(IntPtr list);
  [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcessAsUser(IntPtr token, string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
  [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);
}
