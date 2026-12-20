using System.Globalization;
using System.Linq;

namespace DeskGlide;

// Finding out what went wrong: the previous start's log kept, Copy diagnostics, and the other PC's log fetched over the
// encrypted file port (DeskGlide 6 on both PCs). Nothing here ever contains the pairing keys.
public partial class AppCore {
  // One generation: what led up to a restart or a crash stays readable after DeskGlide starts again
  public static void RotateLog(string log, string old) { try { if (File.Exists(log)) File.Move(log, old, true); } catch { } }

  static string WinVer() {
    string dv = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion", "") as string;
    return "Windows " + Environment.OSVersion.Version + (string.IsNullOrEmpty(dv) ? "" : " (" + dv + ")");
  }
  // The keys never show up in the log, but in case one ever did: blanked out
  string Scrub(string s) { foreach (var k in new[] { C.Key, C.AdminKey }) if (!string.IsNullOrEmpty(k)) s = s.Replace(k, "[key]"); return s; }

  // Copy diagnostics: a short text for a bug report or a chat, on the clipboard
  public string Diagnostics() {
    var l = S.Link; var sb = new StringBuilder();
    sb.Append("DeskGlide " + Version + " on " + Name + ", " + WinVer() + "\r\n");
    sb.Append("Other PC: " + (S.Key == null ? "not paired" : Pairing ? "pairing" : C.Peer + (PeerOnline ? ", online at " + S.PeerAddr : ", not found"))
      + (S.PeerVer > 0 ? ", protocol " + S.PeerVer + (S.PeerCx.Count > 0 ? " (" + string.Join(" ", S.PeerCx) + ")" : "") : "") + "\r\n");
    sb.Append("Keyboard and mouse: " + Rules.LinkStatus(Name, C, Paired, PeerOnline, S.PeerVer, l, S.Synergy, S.Svc) + "\r\n");
    if (l != null && l.Up && l.Rtt >= 0)
      sb.Append(string.Format(CultureInfo.InvariantCulture, "Connection: {0}, round trip {1:0.0} ms, jitter {2:0.0} ms, packet loss {3:0.#}%\r\n", Rules.LinkQuality(l.Rtt, l.Jitter, l.Loss), l.Rtt, l.Jitter, l.Loss));
    sb.Append("Admin control: " + Rules.AdminStatus(Name, C, S.Svc, AdminInstalled, AdminBusy, S.AdminWant, S.AdminKey != null) + (AdminRepair != null ? " Needs repair: " + AdminRepair + "." : "") + "\r\n");
    sb.Append("Settings: " + Rules.SafeSettings(C) + "\r\n\r\nLast log lines:\r\n");
    var r = RecentLines; foreach (var x in r.Skip(Math.Max(0, r.Length - 100))) sb.Append(x).Append("\r\n");
    return Scrub(sb.ToString());
  }
  public void CopyDiagnostics() { System.Windows.Forms.Clipboard.SetDataObject(Diagnostics(), true, 30, 100); Say("Diagnostics copied to the clipboard."); }

  // What this PC sends when the other PC asks for its log: the last 512 KB of this log, the previous one and (if this user
  // may read it) the admin control service's, with the settings minus the keys. On the file server's thread.
  // ponytail: reads C unlocked; a setting saved at that instant can fail the request, which then answers "gone"
  public byte[] LogForPeer() {
    var sb = new StringBuilder("DeskGlide " + Version + " on " + Name + ", " + WinVer() + ", sent " + DateTime.Now.ToString(CultureInfo.InvariantCulture) + "\r\n");
    sb.Append("Settings: " + Rules.SafeSettings(C) + "\r\n");
    foreach (var (title, path) in new[] { ("deskglide.log", LogPath), ("deskglide.old.log (the previous start)", OldLogPath), ("admin control service.log", Path.Combine(SvcStore.Dir, "service.log")) }) {
      string t = Rules.Tail(path, 512 << 10);
      if (t != null) sb.Append("\r\n===== " + title + " =====\r\n").Append(t);   // missing or not readable (the service's, usually): left out
    }
    return Encoding.UTF8.GetBytes(Scrub(sb.ToString()));
  }

  // "Get <peer>'s log": fetched in the background, saved in peer-logs, opened in Notepad
  Task<string> peerLog;
  public bool PeerLogBusy { get { return peerLog != null; } }
  public string GetPeerLog() {   // a message to show instead, or null
    if (S.Key == null || !Paired || !PeerOnline) return "Pair with " + PeerLabel + " and keep DeskGlide running on both PCs first.";
    if (!S.PeerCx.Contains("log")) return PeerLabel + " needs DeskGlide 6 to send its log. Update DeskGlide there, or open its log there with Open log.";
    if (peerLog != null) return null;
    string host = S.PeerAddr.ToString(), tk = AskReverse(), peer = C.Peer, dir = Path.Combine(O.ConfigDir, "peer-logs");
    int port = O.PeerPort + 1; byte[] key = S.Key;
    Say("Getting " + peer + "'s log...");
    peerLog = Task.Run(() => {
      byte[] b = Clip.Get(host, port, key, "log:", tk, out string kind);
      if (kind != "log") throw new IOException("gone");
      Directory.CreateDirectory(dir);
      string f = Path.Combine(dir, string.Concat(peer.Split(Path.GetInvalidFileNameChars())) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt");
      File.WriteAllBytes(f, b); return f;
    });
    return null;
  }
  void PollPeerLog() {
    var t = peerLog; if (t == null || !t.IsCompleted) return;
    peerLog = null;
    if (t.IsFaulted) {
      string m = t.Exception.InnerException?.Message ?? "";
      Say("Couldn't get " + PeerLabel + "'s log: " + (m == "gone" ? "DeskGlide there doesn't send it." : m), "error"); return;
    }
    Say("Saved " + PeerLabel + "'s log in " + t.Result + ".");
    Open("notepad.exe", "\"" + t.Result + "\"");
  }
}
