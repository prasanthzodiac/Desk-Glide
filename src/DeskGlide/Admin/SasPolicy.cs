namespace DeskGlide;

// Ctrl+Alt+Del from a service: Windows allows SendSAS only with the policy "Disable or enable software Secure Attention
// Sequence" (SoftwareSASGeneration) set to services (1) or services and Ease of Access apps (3). DeskGlide remembers what
// was there before and puts it back when admin control is turned off.
public static class SasPolicy {
  public const string KeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", Value = "SoftwareSASGeneration";
  public static int On(int? before) { return before == 2 || before == 3 ? 3 : 1; }   // keep Ease of Access apps if they had it
  public static bool Allowed(RegistryKey hive, string sub) {
    try { using (var k = hive.OpenSubKey(sub)) { object v = k == null ? null : k.GetValue(Value); return v is int && ((int)v == 1 || (int)v == 3); } } catch { return false; }
  }
  public static void Enable(RegistryKey hive, string sub, string backup) {
    using (var k = hive.CreateSubKey(sub)) {
      object v = k.GetValue(Value); int? before = v is int ? (int?)(int)v : null;
      if (!File.Exists(backup)) File.WriteAllText(backup, before.HasValue ? before.Value.ToString() : "none");   // the value from before DeskGlide, once
      k.SetValue(Value, On(before), RegistryValueKind.DWord);
    }
  }
  public static void Restore(RegistryKey hive, string sub, string backup) {
    if (!File.Exists(backup)) return;   // DeskGlide never changed it
    string was = File.ReadAllText(backup).Trim(); int n;
    using (var k = hive.CreateSubKey(sub)) {
      if (int.TryParse(was, out n)) k.SetValue(Value, n, RegistryValueKind.DWord); else k.DeleteValue(Value, false);
    }
    File.Delete(backup);
  }
}
