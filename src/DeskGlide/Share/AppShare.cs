using System.Text.Json.Nodes;

namespace DeskGlide;

// Share a window, the app's part (see Share.cs for the protocol): starting and stopping on the sharing PC, what the state
// message carries ('sh' the share, 'shx' the share whose viewer was closed here), and the connection for the viewer here.
public partial class AppCore {
  public event Action SharePickRequested;   // the tray's "Share a window": the window opens its list of windows
  public bool Sharing { get { return S.MyShare != null; } }
  public string ShareMenuText(out bool enabled) { return Share.MenuText(Paired, PeerOnline, S.PeerCx, PeerLabel, S.MyShare?.T, out enabled); }
  public void AskSharePick() { ShowRequested?.Invoke(); SharePickRequested?.Invoke(); }

  // A message to show instead, or null
  public string StartShare(IntPtr h) {
    Share.MenuText(Paired, PeerOnline, S.PeerCx, PeerLabel, null, out bool ok);
    if (!ok) return Share.MenuText(Paired, PeerOnline, S.PeerCx, PeerLabel, null, out _) + ".";
    if (!Capture.Supported) return "Windows on this PC can't capture windows (it needs Windows 10 version 2004 or later).";
    if (Sharing) StopShare(null);
    string t = Share.Title(h);
    if (t == "") return "That window is gone.";
    Share.Start(h, C.ShareControl); Share.Size(h, out int w, out int ht);
    S.MyShare = new ShareOffer { Id = Share.Id, T = t, W = w, H = ht, C = C.ShareControl };
    Say("Sharing \"" + Share.Short(t, 60) + "\" with " + PeerLabel + ".");
    SendState(); return null;
  }
  public void StopShare(string why = "Stopped sharing the window.") {
    if (!Sharing) return;
    Share.Stop(); S.MyShare = null;
    if (why != null) Say(why);
    SendState();
  }
  public void SetShareControl(bool on) {
    if (C.ShareControl == on) return;
    C.ShareControl = on; SaveConfig(); Share.Control = on;
    if (S.MyShare != null) { S.MyShare.C = on; SendState(); }
  }
  public string ShareStatus {   // under the button while sharing
    get {
      if (!Sharing) return "";
      return Share.Watching ? "Showing on " + PeerLabel + (Share.Stats != "" ? ": " + Share.Stats : "") + "." : "Waiting for " + PeerLabel + " to show it...";
    }
  }

  // ---- the viewing PC ----
  public void ViewerClosed(string id) { if (S.ShareClosed != id) { S.ShareClosed = id; SendState(); } }
  // A connection to the sharing PC's file port, from the viewer's thread: direct, or the other PC connecting out to here
  // (AskReverse only sends a UDP message and files a ticket, both safe off the UI thread)
  public TcpClient OpenShare() {
    var a = S.PeerAddr ?? throw new IOException(PeerLabel + " isn't connected");
    return Files.Open(a.ToString(), O.PeerPort + 1, AskReverse(), 10000);
  }

  internal void ReceiveShare(JsonObject m) {   // every state message of the other PC
    S.PeerShare = ShareOffer.From(m["sh"]);
    if (S.MyShare != null && Ps.Str(m["shx"]) == S.MyShare.Id) StopShare(PeerLabel + " closed the shared window.");
  }
  void PollShare() {   // twice a second
    var m = S.MyShare; if (m == null) return;
    if (!Share.Alive || Share.Id != m.Id) { StopShare("The shared window was closed."); return; }
    string t = Share.Title(Share.Hwnd);
    if (t != "" && t != m.T) { m.T = t; SendState(); }   // the viewer's title follows (a browser's tab, a document's name)
  }
}
