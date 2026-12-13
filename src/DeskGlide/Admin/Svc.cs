namespace DeskGlide;

public class Svc : System.ServiceProcess.ServiceBase {
  SvcCore core;
  public Svc() { ServiceName = SvcPipe.Name; CanStop = true; CanShutdown = true; CanHandleSessionChangeEvent = true; }
  // null if both programs sit where only administrators can change them; else why not. The helper is the same DeskGlide.exe
  // (--helper), still checked on its own: the path it is started from is what counts.
  public static string Check(string exe, string helper) { return SvcPaths.Writable(exe, 2) ?? SvcPaths.Writable(helper, 2); }
  protected override void OnStart(string[] args) {
    string exe = ServiceMain.Exe, helper = exe;
    string why = Check(exe, helper);
    if (why != null) throw new InvalidOperationException("DeskGlide's service runs only from a folder that only administrators can change: " + why);
    core = new SvcCore(new SvcOptions { Service = true, Data = SvcStore.Dir, Pipe = SvcPipe.Name, Helper = helper });
    core.Start();
  }
  protected override void OnStop() { if (core != null) core.Stop(); }
  protected override void OnShutdown() { OnStop(); }
  protected override void OnSessionChange(System.ServiceProcess.SessionChangeDescription d) { if (core != null) core.SessionChanged(); }
}
