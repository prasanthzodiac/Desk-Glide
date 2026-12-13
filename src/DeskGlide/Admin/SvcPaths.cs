namespace DeskGlide;

// Can programs running as a user change this file or folder, or swap what holds it?
public static class SvcPaths {
  // write or add, append or add a folder, extended attributes, delete inside, attributes, delete, permissions, owner, GENERIC_ALL/WRITE
  const int Change = 0x2 | 0x4 | 0x10 | 0x40 | 0x100 | 0x10000 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000;
  const int Swap = 0x40 | 0x10000 | 0x40000 | 0x80000 | 0x10000000;   // a folder further up: what lets someone replace what's inside
  public static bool Trusted(SecurityIdentifier s) { return s != null && (s == SvcAcl.System || s == SvcAcl.Admins || s == SvcAcl.TrustedInstaller); }
  // null if only SYSTEM, Administrators and TrustedInstaller can; else why not. strict: how many levels from path up must be
  // unchangeable (2 for a program: it and its folder, where a planted DLL would load); above that, only swapping counts.
  public static string Writable(string path, int strict) {
    string p;
    try { p = Path.GetFullPath(path).TrimEnd('\\'); if (p.EndsWith(":")) p += "\\"; } catch { return "bad path " + path; }
    for (int level = 0; p != null; level++, p = Path.GetDirectoryName(p)) {
      FileAttributes a; try { a = File.GetAttributes(p); } catch { return p + " doesn't exist"; }
      if (level < strict && (a & FileAttributes.ReparsePoint) != 0) return p + " is a link";
      FileSystemSecurity sec;
      try {
        if ((a & FileAttributes.Directory) != 0) sec = new DirectoryInfo(p).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        else sec = new FileInfo(p).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
      } catch (Exception e) { return "can't read the permissions of " + p + ": " + e.Message; }
      var owner = sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
      if (!Trusted(owner)) return p + " belongs to " + Who(owner);
      int bad = level < strict ? Change : Swap;
      foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier))) {
        if (r.AccessControlType != AccessControlType.Allow || (r.PropagationFlags & PropagationFlags.InheritOnly) != 0) continue;
        var s = r.IdentityReference as SecurityIdentifier;
        if (!Trusted(s) && ((int)r.FileSystemRights & bad) != 0) return Who(s) + " can change " + p;
      }
    }
    return null;
  }
  static string Who(SecurityIdentifier s) { if (s == null) return "nobody"; try { return s.Translate(typeof(NTAccount)).Value; } catch { return s.Value; } }
}
