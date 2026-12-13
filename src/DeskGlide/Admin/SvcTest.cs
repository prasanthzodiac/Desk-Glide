namespace DeskGlide;

// DeskGlideService.exe -SelfTest: the security parts, as the current user, touching only temp folders and HKCU\Software\DeskGlideTest-*
public static class SvcTest {
  static int n;
  static void Check(bool ok, string what) { if (!ok) throw new Exception("service self-test FAILED: " + what); n++; }
  public static int Run() {
    // 1. the control pipe's authorization matrix: elevated administrator / a user or a non-elevated administrator / another user
    string[] verbs = { "status", "panic", "pair", "unpair", "enable", "disable", "peer", "shutdown", "" };
    var rows = new StringBuilder();
    foreach (var v in verbs) {
      bool admin = SvcAuth.Allowed(v, true), user = SvcAuth.Allowed(v, false);
      bool want = v == "status" || v == "panic" || Array.IndexOf(SvcAuth.AdminVerbs, v) >= 0;
      Check(admin == want, "elevated admin: " + v);
      Check(user == (v == "status" || v == "panic"), "user: " + v);
      rows.Append(string.Format("  {0,-9} elevated admin {1,-7} user/other user {2}\n", v == "" ? "(empty)" : v, admin ? "allowed" : "refused", user ? "allowed" : "refused"));
    }
    Console.Write("authorization matrix:\n" + rows);
    using (var me = WindowsIdentity.GetCurrent()) {
      Console.WriteLine("this process (" + me.Name + "): elevated administrator = " + SvcAuth.ElevatedAdmin(me));
      Check(!SvcAuth.ElevatedAdmin(WindowsIdentity.GetAnonymous()), "anonymous is no administrator");
    }
    // 2. ACLs
    string dirSddl = SvcAcl.AdminDir().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
    Check(dirSddl == "D:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)" || dirSddl == "D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)", "data folder ACL " + dirSddl);
    var pipe = SvcAcl.Pipe(true); string pipeSddl = pipe.GetSecurityDescriptorSddlForm(AccessControlSections.Access);
    Check(pipeSddl.StartsWith("D:P(D;;0x1f019f;;;NU)") && pipeSddl.Contains("(A;;0x1f019f;;;SY)") && pipeSddl.Contains("(A;;0x1f019f;;;BA)") && pipeSddl.Contains(";;;IU)"), "pipe ACL " + pipeSddl);   // 0x1f019f: a pipe's full control
    foreach (PipeAccessRule r in pipe.GetAccessRules(true, false, typeof(SecurityIdentifier))) {
      var s = (SecurityIdentifier)r.IdentityReference;
      Check(s == SvcAcl.Network ? r.AccessControlType == AccessControlType.Deny : SvcPaths.Trusted(s) || s == SvcAcl.Interactive, "pipe ACL holds only SYSTEM, Administrators, INTERACTIVE, NETWORK denied: " + s);
      if (s == SvcAcl.Interactive) Check((r.PipeAccessRights & PipeAccessRights.CreateNewInstance) == 0 && (r.PipeAccessRights & PipeAccessRights.ChangePermissions) == 0 && (r.PipeAccessRights & PipeAccessRights.ReadData) != 0, "interactive user: read/write only");
    }
    Check(SvcAcl.Anon(true).GetSecurityDescriptorSddlForm(AccessControlSections.Access) == "D:P(A;;0x1f019f;;;SY)", "helper pipes: SYSTEM only " + SvcAcl.Anon(true).GetSecurityDescriptorSddlForm(AccessControlSections.Access));
    Console.WriteLine("ACLs: data folder " + dirSddl + "; control pipe " + pipeSddl);
    // 3. paths: refuse to run from a folder a user can change
    string sys = Environment.GetFolderPath(Environment.SpecialFolder.System), pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    string tmp = Path.Combine(Path.GetTempPath(), "dg-svctest-" + Process.GetCurrentProcess().Id); Directory.CreateDirectory(tmp);
    string fake = Path.Combine(tmp, "DeskGlideService.exe"); File.WriteAllText(fake, "x");
    try {
      Check(SvcPaths.Writable(Path.Combine(sys, "cmd.exe"), 2) == null, "System32\\cmd.exe is admin-only: " + SvcPaths.Writable(Path.Combine(sys, "cmd.exe"), 2));
      Check(SvcPaths.Writable(pf, 1) == null, "Program Files is admin-only: " + SvcPaths.Writable(pf, 1));
      string why = Svc.Check(fake, Path.Combine(tmp, "DeskGlideHelper.exe"));
      Check(why != null, "a service exe in a user's temp folder is refused");
      Console.WriteLine("paths: " + fake + " refused (" + why + ")");
      Check(SvcPaths.Writable(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), 1) != null, "ProgramData itself lets users add folders");
      Check(SvcPaths.Writable(Path.Combine(pf, "no-such-DeskGlide-file.exe"), 2) != null, "a missing file is refused");
      Check(SvcPaths.Writable(ServiceMain.Exe, 2) != null || ServiceMain.Exe.StartsWith(pf, StringComparison.OrdinalIgnoreCase), "this test's own exe (in a user folder) is refused");
      string locked = Path.Combine(tmp, "admin-only"); new DirectoryInfo(locked).Create(SvcAcl.AdminDir());
      Check((SvcPaths.Writable(locked, 1) ?? "").Contains("belongs to"), "a folder with the right ACL but a user as owner is still refused: " + SvcPaths.Writable(locked, 1));
      var back = new DirectorySecurity(); back.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.FullControl, AccessControlType.Allow)); new DirectoryInfo(locked).SetAccessControl(back);
      // 4. the key: where it lives, DPAPI-protected (as SYSTEM in the service; this user here), nothing readable without it
      Check(SvcStore.Dir.Equals(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"DeskGlide\service"), StringComparison.OrdinalIgnoreCase), "key folder " + SvcStore.Dir);
      Check(SvcStore.AppDir.Equals(Path.Combine(pf, "DeskGlide"), StringComparison.OrdinalIgnoreCase) && SvcPipe.Exe.EndsWith(@"\DeskGlide\DeskGlideService.exe"), "program folder " + SvcStore.AppDir);
      Check(SvcStore.KeyFile(SvcStore.Dir) == Path.Combine(SvcStore.Dir, "pairing.key"), "key file");
      Console.WriteLine("key: " + SvcStore.KeyFile(SvcStore.Dir) + " (DPAPI as SYSTEM); programs: " + SvcStore.AppDir);
      var key = Dg.Random(32); SvcStore.SaveKey(tmp, key);
      byte[] disk = File.ReadAllBytes(SvcStore.KeyFile(tmp));
      Check(Dg.Hex(SvcStore.LoadKey(tmp)) == Dg.Hex(key) && !Dg.Hex(disk).Contains(Dg.Hex(key)), "key round trip, not plain on disk");
      File.WriteAllBytes(SvcStore.KeyFile(tmp), ProtectedData.Protect(new byte[32], null, DataProtectionScope.CurrentUser)); Check(SvcStore.LoadKey(tmp) == null, "a blob without the service's entropy is refused");
      File.WriteAllBytes(SvcStore.KeyFile(tmp), key); Check(SvcStore.LoadKey(tmp) == null, "a plain key file is refused");
      SvcStore.DeleteKey(tmp); Check(SvcStore.LoadKey(tmp) == null, "no key, not paired");
      var cfg = new Dictionary<string, string> { { "peer", "192.168.1.20" }, { "enabled", "0" } }; SvcStore.SaveSettings(tmp, cfg);
      Check(SvcStore.LoadSettings(tmp)["peer"] == "192.168.1.20" && SvcStore.LoadSettings(tmp)["enabled"] == "0", "settings round trip");
      // 5. the Ctrl+Alt+Del policy: set, kept once, restored
      string sub = @"Software\DeskGlideTest-" + Process.GetCurrentProcess().Id, bk = Path.Combine(tmp, "sas-previous.txt");
      try {
        var hk = Registry.CurrentUser;
        Check(!SasPolicy.Allowed(hk, sub), "SAS: off at first");
        SasPolicy.Enable(hk, sub, bk); Check(SasPolicy.Allowed(hk, sub) && (int)hk.OpenSubKey(sub).GetValue(SasPolicy.Value) == 1 && File.ReadAllText(bk) == "none", "SAS: absent -> 1, 'none' kept");
        SasPolicy.Enable(hk, sub, bk); Check(File.ReadAllText(bk) == "none", "SAS: turning it on twice keeps the original");
        SasPolicy.Restore(hk, sub, bk); Check(hk.OpenSubKey(sub).GetValue(SasPolicy.Value) == null && !File.Exists(bk), "SAS: restored to absent");
        using (var k = hk.CreateSubKey(sub)) k.SetValue(SasPolicy.Value, 2, RegistryValueKind.DWord);
        SasPolicy.Enable(hk, sub, bk); Check((int)hk.OpenSubKey(sub).GetValue(SasPolicy.Value) == 3, "SAS: Ease of Access (2) kept: 3");
        SasPolicy.Restore(hk, sub, bk); Check((int)hk.OpenSubKey(sub).GetValue(SasPolicy.Value) == 2, "SAS: restored to 2");
        SasPolicy.Restore(hk, sub, bk); Check((int)hk.OpenSubKey(sub).GetValue(SasPolicy.Value) == 2, "SAS: restore without a backup changes nothing");
        Check(SasPolicy.On(null) == 1 && SasPolicy.On(0) == 1 && SasPolicy.On(1) == 1 && SasPolicy.On(3) == 3, "SAS: values");
      } finally { Registry.CurrentUser.DeleteSubKeyTree(sub, false); }
      Console.WriteLine("SAS policy: set, kept once, restored (tested on HKCU\\" + sub + ")");
    } finally { try { Directory.Delete(tmp, true); } catch { } }
    // 6. the helper's frames
    var ms = new MemoryStream(); byte t; byte[] p;
    foreach (var f in new[] { HelperProto.Ints((byte)'K', 0x41, 0x1E, 0x8), HelperProto.Ints((byte)'M', 100, -20, 0, 0xC001), HelperProto.Frame((byte)'L', new byte[0]) }) ms.Write(f, 0, f.Length);
    ms.Position = 0;
    Check(HelperProto.Read(ms, out t, out p) && t == 'K' && HelperProto.Valid(t, p) && HelperProto.ToInts(p)[1] == 0x1E, "frame: key");
    Check(HelperProto.Read(ms, out t, out p) && t == 'M' && HelperProto.Valid(t, p) && HelperProto.ToInts(p)[1] == -20, "frame: mouse, negative coordinates");
    Check(HelperProto.Read(ms, out t, out p) && t == 'L' && HelperProto.Valid(t, p), "frame: lock");
    Check(!HelperProto.Read(ms, out t, out p), "frame: end of stream");
    Check(!HelperProto.Valid((byte)'K', HelperProto.ToBytes(0x41, 0x1E, 0x4)), "frame: KEYEVENTF_UNICODE refused");
    Check(!HelperProto.Valid((byte)'K', HelperProto.ToBytes(0x141, 0x1E, 0)), "frame: vk out of range refused");
    Check(!HelperProto.Valid((byte)'M', HelperProto.ToBytes(0, 0, 0, 0x2000)), "frame: unknown mouse flag (MOVE_NOCOALESCE) refused");
    Check(!HelperProto.Valid((byte)'K', new byte[8]) && !HelperProto.Valid((byte)'X', new byte[0]) && !HelperProto.Valid((byte)'L', new byte[1]), "frame: wrong size or type refused");
    bool threw = false; try { HelperProto.Read(new MemoryStream(new byte[] { (byte)'K', 0xFF, 0xFF }), out t, out p); } catch (IOException) { threw = true; }
    Check(threw, "frame: longer than 1 KB refused");
    threw = false; try { HelperProto.Read(new MemoryStream(new byte[] { (byte)'K', 12, 0, 1, 2 }), out t, out p); } catch (IOException) { threw = true; }
    Check(threw, "frame: cut short refused");
    threw = false; try { HelperProto.Frame((byte)'G', new byte[2000]); } catch (ArgumentException) { threw = true; } Check(threw, "frame: too long to send");
    var mon = HelperProto.Monitors(HelperProto.ToBytes(0, 0, 1920, 1080, 96, 1920, 0, 4480, 1440, 144));
    Check(mon != null && mon.Length == 2 && mon[1].R == 4480 && mon[1].Dpi == 144, "frame: monitors");
    Check(HelperProto.Monitors(HelperProto.ToBytes(0, 0, 0, 1080, 96)) == null && HelperProto.Monitors(new byte[7]) == null, "frame: bad monitors refused");
    Check(HelperMain.Norm(1919, 0, 1920) == Geo.Norm(1919, 0, 1920) && HelperMain.Norm(0, -1920, 3840) == Geo.Norm(0, -1920, 3840), "helper: absolute coordinates as Link's");
    Console.WriteLine("helper frames: key, mouse, lock, limits, monitors");
    // 7. pairing: both sides get the same key and number; a program in the middle gets other keys
    using (SvcPair b = new SvcPair(), a = new SvcPair(), m = new SvcPair()) {
      string cb, ca, cm1, cm2;
      byte[] kb = b.Finish(b.Pub, a.Pub, a.Pub, out cb), ka = a.Finish(b.Pub, a.Pub, b.Pub, out ca);
      Check(kb != null && Dg.Hex(kb) == Dg.Hex(ka) && cb == ca && System.Text.RegularExpressions.Regex.IsMatch(cb, @"^\d{3} \d{3}$"), "pairing: same key and number " + cb);
      byte[] k1 = b.Finish(b.Pub, m.Pub, m.Pub, out cm1), k2 = a.Finish(m.Pub, a.Pub, m.Pub, out cm2);
      Check(Dg.Hex(k1) != Dg.Hex(k2) && Dg.Hex(k1) != Dg.Hex(kb), "pairing: a program in the middle ends up with other keys");
      Check(b.Finish(b.Pub, a.Pub, new byte[72], out cm1) == null && b.Finish(b.Pub, a.Pub, new byte[5], out cm1) == null, "pairing: a bad public key refused");
      Check(Dg.Hex(SvcPair.Proof(kb, "x")) == Dg.Hex(SvcPair.Proof(ka, "x")) && Dg.Hex(SvcPair.Proof(kb, "x")) != Dg.Hex(SvcPair.Proof(k1, "x")), "pairing: proof");
      Console.WriteLine("pairing: both PCs show " + cb + "; with a program in the middle each side gets another key");
    }
    Console.WriteLine("service self-test ok (" + n + " checks)");
    return 0;
  }
}
