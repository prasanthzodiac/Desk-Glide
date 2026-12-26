using System.Linq;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace DeskGlide;

// Drag files across the edge (DeskGlide 6, 'drag' in cx on both PCs). A drag can't leave Windows, so it is handed over:
// - The PC with the pointer: while the left button is down near its edge toward the other PC, an invisible topmost strip (the
//   catcher) lies along that edge as an OLE drop target. A file drag that reaches it becomes a normal file offer (the copy
//   path: size limit, encryption, fetch once, resume) with 'dr' = its id. The catcher never takes the drop, so when the button
//   is let go here after the crossing (Link.DragOut on the keyboard PC; 'L' releasing the held button on the other), this PC's
//   drag ends with nothing dropped.
// - The PC the pointer goes to: control arrives with 'dr' set and the button still held, so it fetches the files at once, puts
//   an invisible window under the pointer, presses the left button on it (Link.Press) and starts its own drag of those files.
//   The real release drops them: at once if they're here, after a short wait with progress if they nearly are, else no drop
//   and "paste with Ctrl+V when it's done". The drag offers copying only, so what is in the drop folder stays.
// With admin control on the PC that is controlled, its service has the Link, so the app there can't see the pointer come, nor
// press the button. The state messages do it: the keyboard PC says 'dh' (the drag came over, button held), the other app puts its
// window under the pointer and answers 'dw' (the drag it is ready for), and the keyboard PC presses the button there
// (Link.PressThere, like any click). Needs 'adrag' in cx.
// With a 5.x PC (no 'drag' in its cx) none of this runs: dragging to the edge behaves as before.
// ponytail: buttons swapped for the left hand aren't handled (Link carries the physical left button)
public partial class AppCore {
  const int CatchNear = 24, CatchWidth = 3;   // px: the catcher shows this close to the edge, and is this deep
  const double DragCap = 10;                  // s: the longest a drop waits for files still coming
  EdgeWin catcher, dragWin; bool caught, armed, dragging; DateTime leftAt, armedAt, dragAt; string dragDone = "", dragId = "", savedFor = "";

  string pressedFor = "";                     // keyboard PC: the drag its button was pressed for on the other PC
  bool ByService { get { return S.Link == null && Rules.SvcOn(S.Svc) && !Ps.Eq(C.KmHost, Name); } }   // controlled through the admin service
  char DirToPeer { get { var s = CurrentLayout().Show; return s != null ? s.Dir[0] : 'r'; } }

  void PollDrag() {   // every tick
    var l = S.Link; bool svc = ByService;
    if ((l == null && !svc) || O.Shot != null) return;
    if (S.PeerDrag == "") dragDone = "";   // that drag is over: the same files can be dragged again
    // ---- out: the catcher, while the button is down near the edge (on the keyboard PC also after crossing: its pointer
    // stays at the edge with the button down until Link lets go of it) ----
    bool here = svc ? S.Active == "me" : l.Sender || l.Controlled, up1 = svc ? S.Svc["up"] == "1" && !S.PeerStay : l.Up && !l.Stay, down = (GetAsyncKeyState(1) & 0x8000) != 0; PT p = default;
    if (caught && !down) Left();   // its DragLeave hasn't come (yet): never leave the strip up over the edge
    // (not while a drag comes in from the other PC: that starts at this edge too, and the press must land on dragWin)
    Mon zone = default; bool near = here && down && !armed && !dragging && up1 && Rules.DragOut(C, S) && AtEdge(out zone);
    if (near && !caught) ShowCatcher(zone); else if (!caught) catcher?.Hide();
    // the drag went over: done once the button is let go there (keyboard PC), or a moment after (it can't tell, and 'dr' only
    // needs to get there while the button is still held)
    bool held = l != null && l.Sender ? l.Active && l.LeftHeld : (DateTime.UtcNow - leftAt).TotalSeconds < (svc ? 3 : 2);
    if (S.DragOut != "" && !caught && !held) EndDragOut(svc && S.Svc["controlled"] == "1");   // the service's word is up to 2 s old: by now it knows. Still here: it was let go at the edge
    if (S.DragOut != "" && l != null && l.Sender && l.Active && l.LeftHeld) {   // it is over there, held
      if (!S.DragHanded && S.PeerCx.Contains("adrag")) { S.DragHanded = true; SendState(); }
      if (S.PeerReady == S.DragOut && pressedFor != S.DragOut) { pressedFor = S.DragOut; l.PressThere(); }
    }
    // ---- in ----
    if (dragging) return;
    if (armed) { if ((DateTime.UtcNow - armedAt).TotalSeconds > (svc ? 3 : 1) || (svc && S.PeerDrag == "")) { armed = false; dragWin.Hide(); S.DragReady = ""; } return; }   // the press never came, or it was let go already
    bool mine = svc ? S.PeerHanded : l.Sender ? !l.Active : l.Controlled, up = !svc && (l.Sender ? !l.LeftHeld : l.LeftUp);
    if (!Rules.DragIn(C, S) || !Rules.StartDrag(S.PeerDrag, S.PeerOffer, dragDone, mine, up, (long)C.FileLimitMB << 20)) return;
    dragDone = S.PeerDrag;
    FetchFiles();   // as when the mouse arrives; nothing new if it's already coming or here
    if (S.FetchedId != dragDone) return;   // another transfer is still running: these come as a copy, pasted with Ctrl+V
    dragId = dragDone; dragAt = DateTime.UtcNow;
    if (dragWin == null) dragWin = new EdgeWin { Down = DragDown };
    if (!Phys(() => GetCursorPos(out p))) return;
    dragWin.Show(new Mon(p.x - 32, p.y - 32, p.x + 32, p.y + 32, 96));   // big enough that the pointer, still moving, is on it when the press lands
    armed = true; armedAt = DateTime.UtcNow;
    if (!svc) l.Press(true);
    else {   // the press takes a round trip and the pointer goes on moving: the whole desktop is the window until then
      Phys(() => { Geo.Bounds(Link.ReadMons(), out int bx, out int by, out int bw, out int bh); dragWin.Show(new Mon(bx, by, bx + bw, by + bh, 96)); return true; });
      S.DragReady = dragDone; SendState();
    }
    Say("Dragging " + Rules.OfferText(S.PeerOffer) + " from " + PeerLabel);
  }

  // The pointer is close to the edge toward the other PC, where it crosses; zone: the strip along it
  bool AtEdge(out Mon zone) {
    var l = S.Link; PT p = default; Mon z = default;
    bool ok = Phys(() => GetCursorPos(out p) && (l != null ? Geo.Catch(l.Local, p.x, p.y, l.Dir, CatchNear, CatchWidth, l.Dead, out z) : Geo.Catch(Link.ReadMons(), p.x, p.y, DirToPeer, CatchNear, CatchWidth, 8, out z)));
    zone = z; return ok;
  }

  // ---------- out ----------
  void ShowCatcher(Mon zone) {
    if (catcher == null) {
      System.Windows.Forms.Application.OleRequired(); catcher = new EdgeWin();
      int hr = RegisterDragDrop(catcher.Handle, new EdgeTarget { Core = this });
      if (hr != 0) Say("Dragging files to " + PeerLabel + " is off: no drop target (error 0x" + hr.ToString("X8") + ").");
    }
    catcher.Show(zone);
  }
  void Caught(string[] list) {   // a drag reached the catcher
    var l = S.Link;
    if (list.Length == 0 || (l == null && !ByService) || dragging || !Rules.DragOut(C, S)) return;   // not files, or this PC's own drag from the other PC
    if (S.Offer == null || Files.OfferPaths == null || string.Join("|", Files.OfferPaths) != string.Join("|", list)) {   // the same files again: the same offer
      long limit = (long)C.FileLimitMB << 20, bytes, newest = 0;
      try { bytes = Files.Measure(list, limit, out newest); } catch { bytes = -2; }   // ponytail: walked here, as a copy is in CheckClipboard
      if (bytes < 0) {
        S.FileErr = true; S.FileMsg = bytes == -1 ? "The files you dragged are over the " + Rules.SizeText(limit) + " limit (Settings), so they stay here." : "DeskGlide can't read the files you dragged.";
        Say(S.FileMsg); return;
      }
      Files.Offer(list); S.Offer = Rules.FileOffer(Files.OfferId, list, bytes, newest);
    }
    caught = true; S.DragOut = Files.OfferId; S.DragHanded = false; pressedFor = ""; if (l != null) l.DragOut = l.Sender;
    S.FileErr = false; S.FileMsg = "Dragging " + Rules.OfferText(S.Offer) + " to " + PeerLabel + "...";
    Say("Dragging " + Rules.OfferText(S.Offer) + " to " + PeerLabel); SendState();
  }
  void Left() {   // the drag left the catcher: dropped on it or moved away (the offer goes), or let go after crossing (it stays)
    if (!caught) return;
    caught = false; leftAt = DateTime.UtcNow;
    var l = S.Link;
    if (l == null || (l.Sender ? l.Active : !l.Controlled)) return;   // l null: the service has it, PollDrag settles it in a moment
    EndDragOut(true);
  }
  void EndDragOut(bool withdraw) {
    if (S.Link != null) S.Link.DragOut = false;
    S.DragOut = ""; S.DragHanded = false;
    if (withdraw) { S.Offer = null; Files.Offer(null); S.FileMsg = ""; MsgWin.ClipChanged = true; }   // what is on the clipboard is offered again
    else S.FileMsg = "Dragged " + Rules.OfferText(S.Offer) + " to " + PeerLabel + ".";
    SendState();
  }

  // ---------- in ----------
  void DragDown() {   // the press landed on the invisible window: the drag starts here
    if (!armed) return;
    armed = false; var l = S.Link; bool svc = ByService; S.DragReady = "";
    try {
      if (!svc && (l == null || !(l.Sender ? !l.Active && l.LeftHeld : l.Controlled && !l.LeftUp))) { l?.Press(false); return; }   // let go already
      dragging = true;
      var dob = new System.Windows.Forms.DataObject();
      SetPaths(dob, DragGot() ?? (S.PeerOffer?.Names ?? new string[0]).Select(n => Path.Combine(O.DropDir, Path.GetFileName(n))).ToArray());   // a guess until they're here
      int hr = DoDragDrop(dob, new DragFrom { Core = this, Data = dob }, 1, out int eff);   // DROPEFFECT_COPY only
      if (hr == 0x40100 && eff != 0) Say("Dropped " + Rules.OfferText(S.PeerOffer) + " from " + PeerLabel + ".");
    } catch (Exception e) { Say("Dragging from " + PeerLabel + " failed: " + e.Message); }
    finally { dragging = false; dragWin.Hide(); }
  }
  static void SetPaths(System.Windows.Forms.DataObject d, string[] paths) { var sc = new System.Collections.Specialized.StringCollection(); sc.AddRange(paths); d.SetFileDropList(sc); }
  // The dragged files once they're all here, else null; failed: they won't come (resuming after a cut isn't failing)
  string[] DragGot() { return Files.Status == "ok" && S.FetchedId == dragId ? Files.Result : savedFor == dragId ? S.FileSaved : null; }
  bool DragFailed() { string st = Files.Status; return DragGot() == null && st != "busy" && S.RetryUntil == null && !(st.StartsWith("error") && Files.Cut && S.PeerCx.Contains("resume")); }
  // The button was let go here during the drag: true = drop now. This thread waits for files nearly here (the UI with it,
  // briefly; a small window on its own thread shows the progress); for longer, no drop and the Copy files page says so.
  bool DragRelease(System.Windows.Forms.DataObject dob) {
    // through the service, the pointer going back shows only as the button let go: at that edge, nothing is dropped
    if (ByService && AtEdge(out _)) return false;
    string[] got = DragGot();
    string d = Rules.DragWait(got != null, DragFailed(), Files.Done - Files.From, Files.Total - Files.Done, (DateTime.UtcNow - dragAt).TotalSeconds, DragCap);
    if (d == "wait") {
      var t = Stopwatch.StartNew();
      using (new Progress(() => "Copying " + Rules.OfferText(S.PeerOffer) + " from " + PeerLabel + "... " + (Files.Total > 0 ? Files.Done * 100 / Files.Total : 0) + "%"))
        while ((got = DragGot()) == null && !DragFailed() && t.Elapsed.TotalSeconds < DragCap) Thread.Sleep(50);
      d = got != null ? "drop" : DragFailed() ? "none" : "later";
    }
    if (d == "drop") { SetPaths(dob, got); return true; }
    if (d == "later") { S.FileErr = false; S.FileMsg = "Still copying " + Rules.OfferText(S.PeerOffer) + " from " + PeerLabel + ": paste with Ctrl+V when it's done."; Say(S.FileMsg, "info"); }
    return false;   // "none": PollFetch says what went wrong
  }
  bool DragGone() { var l = S.Link; return l == null ? !ByService : (l.Sender ? l.Active : !l.Controlled); }   // the pointer went back to the other PC

  // ---------- Win32 and OLE ----------
  // An invisible (alpha 1 of 255: 0 may not be hit), topmost, never activated popup, in physical pixels like Link's monitors
  sealed class EdgeWin : System.Windows.Forms.NativeWindow {
    public Action Down; bool shown;
    public EdgeWin() {
      var cp = new System.Windows.Forms.CreateParams { Style = unchecked((int)0x80000000), ExStyle = 0x08080088 };   // WS_POPUP; NOACTIVATE | LAYERED | TOOLWINDOW | TOPMOST
      Phys(() => { CreateHandle(cp); return true; });
      SetLayeredWindowAttributes(Handle, 0, 1, 2);   // LWA_ALPHA
    }
    public void Show(Mon r) { Phys(() => SetWindowPos(Handle, new IntPtr(-1), r.L, r.T, r.R - r.L, r.B - r.T, 0x50)); shown = true; }   // HWND_TOPMOST; NOACTIVATE | SHOWWINDOW
    public void Hide() { if (shown) ShowWindow(Handle, 0); shown = false; }
    protected override void WndProc(ref System.Windows.Forms.Message m) {
      if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; }   // WM_MOUSEACTIVATE: MA_NOACTIVATE
      if (m.Msg == 0x201 && Down != null) { Down(); return; }   // WM_LBUTTONDOWN
      base.WndProc(ref m);
    }
  }
  static bool Phys(Func<bool> f) {   // on this thread, per-monitor DPI (physical pixels) for the call; the app's windows keep theirs
    IntPtr old = SetThreadDpiAwarenessContext(new IntPtr(-4));
    try { return f(); } finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
  }
  // The catcher's drop target: it reads the files and always answers "no drop"
  [ComVisible(true)] public sealed class EdgeTarget : IOleDropTarget {
    internal AppCore Core;
    public int DragEnter(ComTypes.IDataObject d, int keys, long pt, ref int effect) { effect = 0; try { Core.Caught(DropFiles(d)); } catch { } return 0; }
    public int DragOver(int keys, long pt, ref int effect) { effect = 0; return 0; }
    public int DragLeave() { try { Core.Left(); } catch { } return 0; }
    public int Drop(ComTypes.IDataObject d, int keys, long pt, ref int effect) { effect = 0; try { Core.Left(); } catch { } return 0; }
  }
  static string[] DropFiles(ComTypes.IDataObject d) {   // CF_HDROP's paths, or none
    var fe = new ComTypes.FORMATETC { cfFormat = 15, dwAspect = ComTypes.DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = ComTypes.TYMED.TYMED_HGLOBAL };
    if (d.QueryGetData(ref fe) != 0) return new string[0];
    d.GetData(ref fe, out ComTypes.STGMEDIUM m);
    try {
      var o = new List<string>(); uint n = DragQueryFile(m.unionmember, uint.MaxValue, null, 0);
      for (uint i = 0; i < n; i++) { var sb = new StringBuilder((int)DragQueryFile(m.unionmember, i, null, 0) + 1); DragQueryFile(m.unionmember, i, sb, (uint)sb.Capacity); o.Add(sb.ToString()); }
      return o.ToArray();
    } finally { ReleaseStgMedium(ref m); }
  }
  // The drag from the other PC: on until the button is let go (drop, or wait, or not), Esc, or the pointer going back
  [ComVisible(true)] public sealed class DragFrom : IOleDropSource {
    internal AppCore Core; internal System.Windows.Forms.DataObject Data;
    public int QueryContinueDrag(int esc, int keys) {
      if (esc != 0 || Core.DragGone()) return 0x40101;   // DRAGDROP_S_CANCEL
      if ((keys & 1) != 0) return 0;                      // MK_LBUTTON: still dragging
      return Core.DragRelease(Data) ? 0x40100 : 0x40101;  // DRAGDROP_S_DROP
    }
    public int GiveFeedback(int effect) { Core.dragWin?.Hide(); return 0x40102; }   // the invisible window out of the way; default cursors
  }
  // A small note by the pointer while the UI thread waits for a drop's files (its own thread: the UI's is busy)
  sealed class Progress : IDisposable {
    volatile bool done; readonly Thread t;
    public Progress(Func<string> text) {
      t = new Thread(() => {
        using var f = new Note { FormBorderStyle = System.Windows.Forms.FormBorderStyle.None, ShowInTaskbar = false, StartPosition = System.Windows.Forms.FormStartPosition.Manual, AutoSize = true, AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink };
        var lb = new System.Windows.Forms.Label { AutoSize = true, Padding = new System.Windows.Forms.Padding(8), Text = text() };
        f.Controls.Add(lb); var c = System.Windows.Forms.Cursor.Position; f.Location = new Point(c.X + 16, c.Y + 16);
        var tm = new System.Windows.Forms.Timer { Interval = 100 }; tm.Tick += (s, e) => { if (done) f.Close(); else lb.Text = text(); }; tm.Start();
        System.Windows.Forms.Application.Run(f);
      });
      t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start();
    }
    public void Dispose() { done = true; t.Join(1000); }
  }
  sealed class Note : System.Windows.Forms.Form {   // shown without taking the focus from the drop target
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override System.Windows.Forms.CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000088; return p; } }   // NOACTIVATE | TOOLWINDOW | TOPMOST
  }

  [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
  [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
  [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
  [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
  [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFile(IntPtr h, uint i, StringBuilder f, uint n);
  [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref ComTypes.STGMEDIUM m);
  [DllImport("ole32.dll")] static extern int RegisterDragDrop(IntPtr h, IOleDropTarget t);
  [DllImport("ole32.dll")] static extern int DoDragDrop(ComTypes.IDataObject d, IOleDropSource s, int ok, out int effect);
}

// OLE's IDropTarget and IDropSource. pt is a POINTL passed by value (8 bytes: the same as a long on x64).
[ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IOleDropTarget {
  [PreserveSig] int DragEnter(ComTypes.IDataObject d, int keys, long pt, ref int effect);
  [PreserveSig] int DragOver(int keys, long pt, ref int effect);
  [PreserveSig] int DragLeave();
  [PreserveSig] int Drop(ComTypes.IDataObject d, int keys, long pt, ref int effect);
}
[ComImport, Guid("00000121-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IOleDropSource {
  [PreserveSig] int QueryContinueDrag(int esc, int keys);
  [PreserveSig] int GiveFeedback(int effect);
}
