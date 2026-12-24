using System.Globalization;
using System.Reflection;

namespace DeskGlide;

// The app without its window (DeskGlide.ps1 minus the XAML and the tray): settings, the control channel, pairing, the
// monitor, sound, files and clipboard, DeskGlide Link, hotkeys and updates. Everything runs on the UI thread: Start, then
// Tick every 100 ms from a UI timer, then Stop. The window binds to C, S, the public methods and the events below; each
// UI action goes through Do, which logs a failure and refreshes the window.
public partial class AppCore {
  public static readonly string Version = typeof(AppCore).Assembly.GetName().Version.ToString(3);
  public static readonly string UpdateRepo = "prasanthzodiac/Desk-Glide";   // "owner/repo" on GitHub for auto-update (its latest release); empty = no update checks
  public const int TickMs = 100;

  public readonly AppOptions O;
  public readonly string Name;   // this PC's name ($env:COMPUTERNAME)
  public Config C;
  public readonly AppState S = new();
  public readonly string CfgPath, MutedPath, LogPath, OldLogPath;   // muted.txt: apps we muted, so a crash or kill doesn't leave them muted; old: the previous start's log
  public string TrayText = "DeskGlide";                // the tray icon's tooltip (63 characters at most)

  public event Action<string, string> Said;   // (log line, kind): kind "" = log only, "error" / "info" = also a balloon (info: pairing succeeded, files ready)
  public event Action Updated;                // the state changed: refresh the window and the tray menu
  public event Action ShowRequested;          // show the window (DeskGlide was started again; the other PC pairs its admin control)
  public event Action ExitRequested;          // quit the app (an update is installing)

  readonly EventWaitHandle showEvt; internal UdpClient udp;
  readonly List<string> recent = new(); const int RecentMax = 500;

  public AppCore(AppOptions o, EventWaitHandle showEvent) {
    O = o; Name = o.Name; showEvt = showEvent;
    CfgPath = Path.Combine(o.ConfigDir, "config.json"); MutedPath = Path.Combine(o.ConfigDir, "muted.txt"); LogPath = Path.Combine(o.ConfigDir, "deskglide.log");
    OldLogPath = Path.Combine(o.ConfigDir, "deskglide.old.log");
  }

  // ---------- log ----------
  public void Say(string text, string kind = "") {
    if (kind == "error") {
      if (text == S.LastErr && (DateTime.UtcNow - S.LastErrAt).TotalMinutes < 5) return;
      S.LastErr = text; S.LastErrAt = DateTime.UtcNow;
    }
    string line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + text;
    try { File.AppendAllText(LogPath, line + "\r\n"); } catch { }
    if ((logged += line.Length + 2) > 5 << 20) { logged = 0; RotateLog(LogPath, OldLogPath); }   // DeskGlide can run for months
    lock (recent) { recent.Add(line); if (recent.Count > RecentMax) recent.RemoveRange(0, recent.Count - RecentMax); }
    if (O.Console) Console.WriteLine(line);
    Said?.Invoke(line, kind ?? "");
  }
  public string[] RecentLines { get { lock (recent) return recent.ToArray(); } }   // the newest last
  void Once(string id, string text, string kind = "") { if (S.Told.Add(id)) Say(text, kind); }

  // A UI action: runs it, says what went wrong, then refreshes the window (DeskGlide.ps1's On)
  public void Do(Action a) { try { a(); } catch (Exception e) { Say(e.Message, "error"); } Updated?.Invoke(); }

  public void Demo(string active) {   // --shot --demo and the self-test: the window as if connected
    S.PeerAddr = IPAddress.Loopback; S.PeerSeen = DateTime.UtcNow.AddMinutes(1); S.PeerVer = 6; S.PeerCx = new() { "log" }; S.Active = active;
    S.Link = new Link { Up = true }; S.Ddc = true; C.UpdateAt = 1; C.Agreed = Policy; C.Input = 15;
    foreach (var m in S.Mons) { C.Inputs[m.Id] = 15; S.PeerInputs[m.Id] = 17; }
  }
  public EventWaitHandle QuitEvt;
  // What the setup guide's second page asks: raise it when PRIVACY.md changes in a way people have to agree to again.
  // PCs paired before that page existed keep working; the page comes up when their window is next opened.
  public const int Policy = 1;
  public bool Agreed { get { return C.Agreed >= Policy; } }
  public bool Waiting;   // a new user hasn't agreed yet: no network, no clipboard, nothing but the window and the tray
  public void Agree() {
    if (Agreed) return;
    if (Waiting) { Begin(); Waiting = false; if (!Install.Packaged && Install.SamePath(Install.ExeDir, Install.AppDir(O.DataDir))) SetStartup(true); }   // the page says so; the guide's last page turns it off
    C.Agreed = Policy; SaveConfig(); Say("Privacy policy and license accepted.");
  }
  public bool NeedsSetup { get { return !C.SetupDone && (C.Peer == "" || (C.Link && C.KmHost == "")); } }   // nobody finished or skipped the guide here, and something is missing
  public void EndSetup() { if (!C.SetupDone) { C.SetupDone = true; SaveConfig(); } }
  public void Decline() { if (!Install.Packaged) SetStartup(false); ExitRequested?.Invoke(); }   // nothing starts by itself any more
  public bool PeerOnline { get { return S.PeerAddr != null && (DateTime.UtcNow - S.PeerSeen).TotalSeconds < 10; } }
  public string PeerLabel { get { return C.Peer != "" ? C.Peer : "the other PC"; } }
  public bool Paired { get { return C.Peer != ""; } }
  public bool Pairing { get { return S.Key != null && C.Peer == ""; } }
  public int MyInput { get { return Rules.MyInput(C); } }
  string PcLabel(string screen) { return Ps.Eq(screen, S.Screen) ? Name : Ps.Eq(screen, C.Peer) ? C.Peer : (screen ?? "").ToUpperInvariant(); }
  int logged; DateTime lastTick = DateTime.MinValue;
  void SaveConfig() { try { C.Save(CfgPath); } catch (Exception e) { Say("The settings can't be saved: " + e.Message, "error"); } }   // a full disk mustn't stop the rest

  // ---------- start, tick, stop ----------
  public void Start() {
    Directory.CreateDirectory(O.ConfigDir);
    C = Config.Load(CfgPath, Name); S.PeerInput = C.PeerIn; S.PeerInputs = C.PeerInputs;   // known from before a restart
    RotateLog(LogPath, OldLogPath);
    try { File.WriteAllText(LogPath, "DeskGlide " + Version + " started " + DateTime.Now.ToString(CultureInfo.InvariantCulture) + (O.DryRun ? " [dry run]" : "") + "\r\n"); } catch { }
    if (C.WasBad) Say("The settings file was damaged. DeskGlide kept it as config.json.bad and started with new settings: pair your PCs again.", "error");
    SaveConfig();   // writes the upgraded format
    S.Screen = C.ScreenName != "" ? C.ScreenName : Name;
    Waiting = !Agreed && C.Key == "" && string.IsNullOrEmpty(O.PairCode);
    if (Waiting) Say("Waiting for the setup guide's privacy page."); else Begin();
  }
  void Begin() {
    Dg.AppId("DeskGlide");
    if (O.NoInject) Link.NoInject = true;
    RestoreMuted(MutedPath);
    udp = new UdpClient(); udp.Client.Bind(new IPEndPoint(IPAddress.Any, O.Port)); udp.EnableBroadcast = true;
    udp.Client.IOControl(-1744830452, new byte[4], null);   // SIO_UDP_CONNRESET off: ignore ICMP "port unreachable"
    Dg.StartAudio(O.AudioPort);
    if (O.Shot == null) Microsoft.Win32.SystemEvents.PowerModeChanged += Sleeping;
    S.MsgWin = new MsgWin(); if (O.Shot == null) ApplyHotkeys();
    S.MsgWin.ListenClipboard(); Files.Key = S.Key; Files.LogProvider = LogForPeer; Files.ArtProvider = id => { var a = Player.Art; return a != null && a.Id == id ? a.Jpeg : null; }; Files.Serve(O.Port + 1);   // files: TCP on the control port + 1
    if (C.Peer == "") C.Key = "";   // a pairing that wasn't finished before the restart: its code is gone from the screen, start over
    if (C.Key != "") S.Key = Convert.FromBase64String(C.Key);
    if (C.AdminKey != "") S.AdminKey = Convert.FromBase64String(C.AdminKey);
    SvcPipe.Watch();   // admin control: this PC's service, if installed
    if (!string.IsNullOrEmpty(O.PairCode)) SetKey(O.PairCode);
    ResolvePeer();
    Say("DeskGlide on " + Name + ", control port " + O.Port + " -> " + O.PeerPort + ", audio port " + O.AudioPort + (O.DryRun ? ", dry run" : "") + (O.NoBroadcast ? ", no broadcast" : "") + ".");
    RefreshMonitors(); S.MonAt = DateTime.UtcNow;
    Say("Monitors: " + string.Join(", ", S.Mons.ConvertAll(m => m.Name + " (" + m.Id + ")")));
    DetectRole();
    if (!S.Server && !C.Link) Say("No mouse switches in the sharing app's log: the other PC has the keyboard and mouse.");
    ReadLayout();
    if (S.Key == null) Say("Not paired yet: open the DeskGlide window to pair.");
  }

  // The PC that is controlled goes to sleep while it is on the monitor: hand the monitor to the PC with the keyboard and mouse
  void Sleeping(object sender, Microsoft.Win32.PowerModeChangedEventArgs e) {
    if (e.Mode == Microsoft.Win32.PowerModes.Suspend && S.Active == "me" && C.KmHost != "" && !Ps.Eq(C.KmHost, Name) && PeerOnline && C.Monitor && !C.Paused) Do(SwitchMonitor);
  }

  public void Stop() {
    Microsoft.Win32.SystemEvents.PowerModeChanged -= Sleeping;
    try { if (S.Link != null) S.Link.Stop(); } catch { }   // gives the keyboard and mouse back and releases every key
    Dg.SendMode = 0; Dg.RecvMode = 0;
    if (Dg.Detached) Dg.Reattach();   // never leave a monitor off the desktop
    if (Dg.Muted.Count > 0) Dg.MuteOthers(false, Environment.ProcessId);
    try { SaveMuted(); SaveConfig(); } catch { }   // the settings too: the other PC's last timestamp
  }

  // The timer: every 100 ms the mouse, hotkeys and clipboard; the rest twice a second
  public void Tick() {
    try { TickCore(); } catch (Exception e) { Say(e.Message + " (" + e.TargetSite?.Name + ")", "error"); }
  }
  void TickCore() {
    if (QuitEvt != null && QuitEvt.WaitOne(0)) { ExitRequested?.Invoke(); return; }   // the installer replaces or removes this copy
    if (showEvt != null && showEvt.WaitOne(0)) ShowRequested?.Invoke();   // DeskGlide was started again: show this copy instead
    if (Waiting) return;
    var now = DateTime.UtcNow;
    if (Rules.ClockBack(lastTick, now)) { S.LastSend = S.MonAt = S.RoleAt = DateTime.MinValue; if (S.PeerSeen > now) S.PeerSeen = now; }   // the clock was set back: don't wait until it catches up
    lastTick = now;
    ReceiveControl();
    S.Svc = Rules.SvcState(SvcPipe.Last);
    if (C.Link) PollLink();   // DeskGlide Link says where the mouse is; without it, Synergy's log does
    else {
      if (S.Link != null) PollLink();
      if (S.Server && File.Exists(S.Log)) {
        string text = Rules.ReadLines(S.Log, S.Pos, out S.Pos), t = Rules.GetTarget(text);
        if (t != null) { S.Want = Ps.Eq(t, S.Screen) ? "me" : "peer"; S.WantName = t; S.Since = now; }
      }
    }
    PollDrag();   // files dragged across the edge (Drag.cs)
    // wait a moment after the last switch so a bounce at the screen edge doesn't flicker the monitor
    if (S.Want != null && S.Want != S.Active && (now - S.Since).TotalMilliseconds >= (S.Link != null ? 250 : 400)) SetActive(S.Want, S.WantName);
    int hk = MsgWin.Pressed;
    if (hk == 3) { MsgWin.Pressed = 0; if (S.Link != null) S.Link.Panic(); else if (Rules.SvcOn(S.Svc)) SvcPipe.Call(SvcPipe.Name, "panic", 500, true); }   // the panic key while this PC has the keyboard and mouse
    else if (hk == 4) { MsgWin.Pressed = 0; SetStay(!S.Stay); }
    else if (hk == 5) { MsgWin.Pressed = 0; Media("play"); }
    else if (hk == 6) { MsgWin.Pressed = 0; TogglePanel(); }
    else if (hk != 0) { MsgWin.Pressed = 0; ShowPc(hk == 1 ? "peer" : "me"); }
    if (MsgWin.ClipChanged) CheckClipboard(); else OfferCopied();
    if (S.N++ % 5 != 0) return;   // the rest twice a second

    bool online = PeerOnline;
    if ((now - S.LastSend).TotalSeconds >= 2) SendState();
    if ((now - S.RoleAt).TotalSeconds >= 60) {
      S.RoleAt = now;
      if (!S.Server && !C.Link) DetectRole();
      if (PeerOnline) SaveConfig();   // PeerT: after a crash or a power cut, at most the last minute could be played back
      if (C.PeerAddress != "" && S.FixedIp == null) ResolvePeer();
    }
    if (S.N % 30 == 1) ReadLayout();   // every 3 s
    if (S.N % 30 == 0 && !Install.Packaged) AdminRepair = AdminClient.RepairReason(SvcPipe.Last != null);   // every 3 s, not at the first tick: the pipe is asked first
    PollFetch(); PollClip(); PollPeerLog(); Files.Key = S.Key;
    if (Files.ServeError != "") { Say("Sending copied files stopped: " + Files.ServeError); Files.ServeError = ""; }
    if (Files.ListenError != "") Once("filesport", "The other PC can't fetch copied files from here: " + Files.ListenError + " (TCP port " + (O.Port + 1) + ")", "error");
    if (C.Link && O.Shot == null && (now - S.SynAt).TotalSeconds >= 10) { S.SynAt = now; S.Synergy = SynergyRunning(); }
    if (S.SpeedAt != null && (now - S.SpeedAt.Value).TotalMilliseconds >= 400) { S.SpeedAt = null; SaveConfig(); }   // speed slider: save when it stops
    PollUpdate();
    CheckSwitch();
    if (O.Shot == null) { PollAlerts(now, online); TickMedia(now); TickAwake(online); TickCheck(now); TickLook(now); LookFollow(); }
    if (S.VolAt != null && (now - S.VolAt.Value).TotalMilliseconds >= 400) { S.VolAt = null; Changed(); }   // slider: sync when it stops moving

    if ((now - S.MonAt).TotalSeconds >= 30) { S.MonAt = now; RefreshMonitors(); }
    LearnInput(now);
    if (online && (MyInput == 0 || S.PeerInput == 0))
      Once("inputs", "Almost done: show each PC on the monitor once. Move the mouse to it and, if the screen does not follow, press the monitor's input button.");

    TickAudio(now, online);

    S.IconState = C.Paused || C.Peer == "" ? 3 : S.Active == "me" ? 1 : S.Active == "peer" ? 2 : 0;
    string act = S.Active == "me" ? "this PC" : S.Active == "peer" ? PeerLabel : "?";
    string pair = S.Key == null ? "not paired" : C.Peer == "" ? "pairing..." : online ? "paired, " + C.Peer : C.Peer + " not found";
    string status = "DeskGlide" + (C.Paused ? " (paused)" : "") + ": " + pair + "\nMouse on: " + act;
    TrayText = status.Substring(0, Math.Min(63, status.Length));
    Updated?.Invoke();
    if (O.Console && (now - S.StatAt).TotalSeconds >= 5) {
      S.StatAt = now; var l = S.Link;
      Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0:HH:mm:ss} [{1}] control ok {2} bad {3} | audio sent {4} ok {5} bad {6}{7}", DateTime.Now, status.Replace("\n", ", "), S.OkCtl, S.BadCtl, Dg.Sent, Dg.Got, Dg.Bad,
        l != null ? string.Format(CultureInfo.InvariantCulture, " | link {0}, rtt {1:0.00} ms, loss {2:0}%", l.Up ? "up" : "down", l.Rtt, l.Loss) : ""));
    }
  }
  static bool SynergyRunning() {
    foreach (var p in Process.GetProcesses()) using (p) if (System.Text.RegularExpressions.Regex.IsMatch(p.ProcessName, "^(synergy|deskflow|barrier|input-leap)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return true;
    return false;
  }

  void SetActive(string nw, string screen) {
    if (nw == S.Active) return;
    string old = S.Active; S.Active = nw; S.ActiveName = screen ?? ""; S.ActiveSince = DateTime.UtcNow; S.InputOk = false;
    Say("Mouse is on " + (nw == "me" ? "this PC" : C.Peer != "" ? C.Peer : screen) + ".");
    if (S.Server) SendState();   // tell the peer right away; it wakes its screen when the mouse arrives there
    if (nw == "me" && old != null) Dg.WakeDisplay();   // so the monitor doesn't switch to a sleeping screen
    if (nw == "me") { ReattachMonitors(); FetchFiles(); FetchClip(); LookArrived(); }
    if (nw == "me" && old == "peer" && C.Monitor && !C.Paused && (S.Link?.Up == false || !PeerOnline)) TakeMonitors();
    // The PC on screen sends the switch: many monitors ignore DDC from an input they aren't showing.
    if (old == "me" && nw == "peer" && C.Monitor && !C.Paused && !(S.Wiz is > 0 and < 5)) SwitchMonitor();   // not before the setup guide has asked whether they share one
    if (C.OnSwitch != "") {
      string pc = nw == "me" ? Name : C.Peer != "" ? C.Peer : screen;
      try { Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + C.OnSwitch + " \"" + pc + "\"\"") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden })?.Dispose(); }
      catch (Exception e) { Say("Your switch script didn't start: " + e.Message, "error"); }
    }
  }

  // ---------- settings from the window and the tray ----------
  // A setting changed here: newest settings win on both PCs
  void Changed() { C.SyncAt = Math.Max(C.SyncAt + 1, Ps.NowMs);   // newer than the last change, even one made on a PC whose clock is ahead
    SaveConfig(); Updated?.Invoke(); SendState(); }
  public void SetMonitor(bool on) { if (C.Monitor != on) { C.Monitor = on; Changed(); } }   // Monitor follows mouse
  public void SetPaused(bool on) { if (C.Paused != on) { C.Paused = on; Changed(); } }
  public void SetDetach(bool on) { if (C.Detach != on) { C.Detach = on; SaveConfig(); if (!on) ReattachMonitors(); } }
  public void SetAudio(string a) { if (!Ps.Eq(C.Audio, a)) { C.Audio = a; Changed(); } }   // "follow", "both" or "off"
  public void SetMic(string m) { if (!Ps.Eq(C.Mic, m)) { C.Mic = m; Changed(); } }       // "follow", "always" or "off"
  public void SetHp(string pc) { if (!string.IsNullOrEmpty(pc) && !Ps.Eq(C.Hp, pc)) { C.Hp = pc; Changed(); } }   // the PC with the headphones: Name or C.Peer
  public void SetVolume(int v) { if (v != C.Vol) { C.Vol = v; S.VolAt = DateTime.UtcNow; } }   // synced once the slider stops
  public void SetKmHost(string pc) { if (!string.IsNullOrEmpty(pc) && !Ps.Eq(C.KmHost, pc)) { C.KmHost = pc; Changed(); } }   // the PC the keyboard and mouse are plugged into
  public void SetLink(bool on) { if (C.Link != on) { C.Link = on; Changed(); } }
  public void SetLockSync(bool on) { if (C.LockSync != on) { C.LockSync = on; Changed(); } }
  public void SetGame(bool on) { if (C.Game != on) { C.Game = on; SaveConfig(); } }
  public void SetLinkSpeed(int v) { if (v != C.LinkSpeed) { C.LinkSpeed = v; S.SpeedAt = DateTime.UtcNow; } }   // saved once the slider stops
  public void SetOnSwitch(string script) { C.OnSwitch = (script ?? "").Trim(); SaveConfig(); }
  public void SetFiles(bool on) {
    if (C.Files == on) return;
    C.Files = on; SaveConfig(); if (!on) { S.Offer = null; Files.Offer(null); Clip.Offer("", null); S.ClipOffer = null; S.ClipSig = ""; } SendState();
  }
  public void SetFileLimit(string text) {   // MB, 1..1048576; anything else is ignored
    if (int.TryParse((text ?? "").Trim(), out int n) && n >= 1 && n <= 1048576) { C.FileLimitMB = n; SaveConfig(); }
  }
  public void SetMonitorSwitches(string id, bool on) {   // a monitor's "Switch with the mouse" box
    C.MonOff.RemoveAll(x => Ps.Eq(x, id)); if (!on) C.MonOff.Add(id); C.MonOff.RemoveAll(string.IsNullOrEmpty); Changed();
  }
  // From the Store (MSIX): its startup task is off until turned on in Windows' Settings, which the switch opens
  public bool StartupOn { get { return Install.Packaged ? Install.StartupTaskOn : File.Exists(Install.StartupLnk); } }
  public void SetStartup(bool on) { if (Install.Packaged) Open("ms-settings:startupapps"); else if (StartupOn != on) Install.SetStartup(on, Environment.ProcessPath); }

  // ---------- opening things ----------
  static void Open(string what, string args = null) { Process.Start(new ProcessStartInfo(what, args ?? "") { UseShellExecute = true })?.Dispose(); }
  public void OpenCablePage() { Open("https://vb-audio.com/Cable/"); }
  public void OpenLog() { Open("notepad.exe", "\"" + LogPath + "\""); }
  public void OpenDrop() { Directory.CreateDirectory(O.DropDir); Open("explorer.exe", "\"" + O.DropDir + "\""); }
  public void CancelFetch() { Files.Cancel(); }
  internal const string Home = "https://github.com/prasanthzodiac/Desk-Glide";
  public void OpenPrivacy() { Open(Home + "/blob/main/PRIVACY.md"); }
  public void OpenLicense() { Open(Home + "/blob/main/LICENSE"); }
  public void OpenAuthor() { Open("https://github.com/prasanthzodiac"); }
  public void OpenHelp() {
    string md = Path.Combine(Install.ExeDir, "README.md");
    if (!File.Exists(md)) { Open("https://github.com/" + UpdateRepo + "#readme"); return; }   // ponytail: README.md ships next to the exe; the web page otherwise
    using (var k = Registry.ClassesRoot.OpenSubKey(".md")) if (k != null) Open(md); else Open("notepad.exe", "\"" + md + "\"");
  }
}

// Command line options (DeskGlide.ps1's parameters). Any of -Name, --name or --na-me works: dashes and case are ignored.
public class AppOptions {
  public bool Panel;                                                // open the control center at the start
  public bool Console, ShowWindow, Tray, DryRun, NoInject, NoBroadcast;   // DryRun: never send a DDC command; NoInject: Link logs instead of injecting
  public bool Silent;                                               // --install / --uninstall without messages (the Microsoft Store runs it so)
  public bool NoDesktop, RemoveSettings;                            // --install without the Desktop shortcut; --uninstall with the settings
  public bool Install, Uninstall, ServiceSetup, ServiceRemove, ServiceRepair;   // modes; the Service ones run elevated, started by the app
  public string SetupKey, SetupPeer, SetupPeerName;                 // --service-setup: the pairing key, the other PC's address and name
  public string PairCode;                                           // pair at startup without the window
  public int Port = 6991, PeerPort, AudioPort = 6990;               // control/discovery UDP port to listen on / to send to
  public string ConfigDir = DeskGlide.Install.DataFolder(Environment.SpecialFolder.ApplicationData);
  public string DataDir = DeskGlide.Install.DataFolder(Environment.SpecialFolder.LocalApplicationData);   // the installed app
  public string Name = Environment.MachineName;
  public string DropDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"Downloads\DeskGlide");   // where files from the other PC are saved
  public string Theme, Shot, Page, Demo;                            // for the window: 'light' or 'dark'; a screenshot to this .png, then quit; of which page; as if connected, the mouse on 'me' or 'peer'
  public int Scale = 1;                                             // --shot: 2 = twice the pixels, for the Store's pictures
  public int Wait;                                                  // a process to wait for first (the copy that just installed an update)

  public static AppOptions Parse(string[] args) {
    var o = new AppOptions();
    var fields = typeof(AppOptions).GetFields(BindingFlags.Public | BindingFlags.Instance);
    for (int i = 0; i < args.Length; i++) {
      string a = args[i].TrimStart('-', '/').Replace("-", "");
      var f = Array.Find(fields, x => x.Name.Equals(a, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("unknown option " + args[i]);
      if (f.FieldType == typeof(bool)) { f.SetValue(o, true); continue; }
      if (++i >= args.Length) throw new ArgumentException(args[i - 1] + " needs a value");
      f.SetValue(o, f.FieldType == typeof(int) ? int.Parse(args[i], CultureInfo.InvariantCulture) : args[i]);
    }
    if (o.PeerPort == 0) o.PeerPort = o.Port;
    return o;
  }
}
