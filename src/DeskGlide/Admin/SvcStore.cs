namespace DeskGlide;

// The service's own files: its key (DPAPI as SYSTEM: only the service can read it), settings and log
public static class SvcStore {
  public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"DeskGlide\service"); } }
  public static string AppDir { get { return Path.GetDirectoryName(SvcPipe.Exe); } }
  static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DeskGlide service key");
  // strict (the service): dir and its parent end up SYSTEM and Administrators only; whatever was there instead (ProgramData
  // lets users create folders, so a program could have made them first) is removed, never followed through a link.
  // null when done, else why not.
  public static string Prepare(string dir, bool strict) {
    if (!strict) { Directory.CreateDirectory(dir); return null; }
    foreach (string d in new[] { Path.GetDirectoryName(dir), dir })
      for (int i = 0; ; i++) {
        string why = SvcPaths.Writable(d, 1); if (why == null) break;
        if (i == 3) return "can't make " + d + " safe: " + why;
        if (Directory.Exists(d) || File.Exists(d)) Remove(d);
        try { new DirectoryInfo(d).Create(SvcAcl.AdminDir()); } catch { }
      }
    return null;
  }
  static void Remove(string p) {
    try {
      var a = File.GetAttributes(p);
      if ((a & FileAttributes.Directory) == 0) File.Delete(p);
      else if ((a & FileAttributes.ReparsePoint) != 0) Directory.Delete(p);   // the link itself, not where it points
      else Directory.Delete(p, true);   // doesn't recurse through links inside
    } catch { }
  }
  public static string KeyFile(string dir) { return Path.Combine(dir, "pairing.key"); }
  public static void SaveKey(string dir, byte[] key) { Atomic(KeyFile(dir), ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser)); }
  public static byte[] LoadKey(string dir) {
    try { var k = ProtectedData.Unprotect(File.ReadAllBytes(KeyFile(dir)), Entropy, DataProtectionScope.CurrentUser); return k.Length == 32 ? k : null; } catch { return null; }
  }
  public static void DeleteKey(string dir) { File.Delete(KeyFile(dir)); }
  public static Dictionary<string, string> LoadSettings(string dir) {
    var d = new Dictionary<string, string>();
    try { foreach (var l in File.ReadAllLines(Path.Combine(dir, "service.txt"))) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); } } catch { }
    return d;
  }
  public static void SaveSettings(string dir, Dictionary<string, string> d) {
    var s = new StringBuilder(); foreach (var kv in d) s.Append(kv.Key + "=" + kv.Value + "\r\n");
    Atomic(Path.Combine(dir, "service.txt"), Encoding.UTF8.GetBytes(s.ToString()));
  }
  static void Atomic(string path, byte[] b) {
    File.WriteAllBytes(path + ".tmp", b);
    if (File.Exists(path)) File.Replace(path + ".tmp", path, null); else File.Move(path + ".tmp", path);
  }
}
