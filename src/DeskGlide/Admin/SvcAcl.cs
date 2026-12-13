namespace DeskGlide;

public static class SvcAcl {
  public static readonly SecurityIdentifier System = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
  public static readonly SecurityIdentifier Admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
  public static readonly SecurityIdentifier Interactive = new SecurityIdentifier(WellKnownSidType.InteractiveSid, null);
  public static readonly SecurityIdentifier Network = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
  public static readonly SecurityIdentifier TrustedInstaller = new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");
  // The service's data folder: SYSTEM and Administrators only, nothing inherited from ProgramData (where users may write)
  public static DirectorySecurity AdminDir() {
    var d = new DirectorySecurity(); d.SetAccessRuleProtection(true, false);
    foreach (var s in new[] { System, Admins }) d.AddAccessRule(new FileSystemAccessRule(s, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
    return d;
  }
  // The control pipe: SYSTEM and Administrators full, the interactive user read/write (no new instances, so it can't stand
  // in for the service), nobody over the network. Console mode adds its own user so it can open the next instance.
  public const PipeAccessRights UserRights = PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize;
  public static PipeSecurity Pipe(bool service) {
    var p = new PipeSecurity(); p.SetAccessRuleProtection(true, false);
    p.AddAccessRule(new PipeAccessRule(Network, PipeAccessRights.FullControl, AccessControlType.Deny));
    p.AddAccessRule(new PipeAccessRule(System, PipeAccessRights.FullControl, AccessControlType.Allow));
    p.AddAccessRule(new PipeAccessRule(Admins, PipeAccessRights.FullControl, AccessControlType.Allow));
    p.AddAccessRule(new PipeAccessRule(Interactive, UserRights, AccessControlType.Allow));
    if (!service) p.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
    return p;
  }
  public static PipeSecurity Anon(bool service) {   // the helper's pipes: its inherited handles need no access check, so SYSTEM only
    if (!service) return null;
    var p = new PipeSecurity(); p.SetAccessRuleProtection(true, false);
    p.AddAccessRule(new PipeAccessRule(System, PipeAccessRights.FullControl, AccessControlType.Allow));
    return p;
  }
}
