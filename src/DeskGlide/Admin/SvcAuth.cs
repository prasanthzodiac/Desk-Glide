namespace DeskGlide;

// Who may do what over the control pipe
public static class SvcAuth {
  public static readonly string[] AdminVerbs = { "pair", "unpair", "enable", "disable", "peer" };
  public static bool Allowed(string verb, bool elevatedAdmin) { return verb == "status" || verb == "panic" || (elevatedAdmin && Array.IndexOf(AdminVerbs, verb) >= 0); }
  // An administrator whose administrator rights are on (approved in a UAC prompt), not a user's or a filtered token
  public static bool ElevatedAdmin(WindowsIdentity id) {
    if (id == null || id.IsAnonymous || id.IsGuest) return false;
    int elev, n; if (!GetTokenInformation(id.Token, 20, out elev, 4, out n) || elev == 0) return false;   // TokenElevation
    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);   // CheckTokenMembership: enabled, not deny-only
  }
  [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr t, int cls, out int info, int len, out int ret);
}
