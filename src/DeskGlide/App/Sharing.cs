using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using WinClip = System.Windows.Forms.Clipboard;

namespace DeskGlide;

// Files, text and pictures: copy on one PC, paste on the other. The PC where they were copied offers them in its state
// message; the other PC pulls them (Files, Clip) when the mouse arrives there.
public static partial class Rules {
  // Copied text with its formatting, for a PC that takes it ('rich'): { t; h = Windows' HTML clipboard format; r = rich text }.
  // null = it has none. Formatting over 4 MB (pictures inside a document) is left out, the bigger kind first
  public static byte[] RichClip(string text, string html, string rtf) {
    if (string.IsNullOrEmpty(html)) html = null; if (string.IsNullOrEmpty(rtf)) rtf = null;
    const int max = 4 << 20;
    if ((html?.Length ?? 0) + (rtf?.Length ?? 0) > max) { if ((html?.Length ?? 0) > (rtf?.Length ?? 0)) html = null; else rtf = null; if ((html ?? rtf)?.Length > max) html = rtf = null; }
    if (html == null && rtf == null) return null;
    return Encoding.UTF8.GetBytes(new JsonObject { ["t"] = text, ["h"] = html, ["r"] = rtf }.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
  }
  public static System.Windows.Forms.DataObject RichData(byte[] b) {
    var o = JsonNode.Parse(b).AsObject(); var d = new System.Windows.Forms.DataObject();
    string t = Ps.Str(o["t"]), h = Ps.Str(o["h"]), r = Ps.Str(o["r"]);
    if (t != "") d.SetText(t, System.Windows.Forms.TextDataFormat.UnicodeText);
    if (h != "") d.SetText(h, System.Windows.Forms.TextDataFormat.Html);
    if (r != "") d.SetText(r, System.Windows.Forms.TextDataFormat.Rtf);
    return d;
  }
}
public partial class AppCore {
  public bool LinkUsed { get { return S.Link != null || Rules.SvcOn(S.Svc); } }   // keyboard and mouse sharing: this app's Link, or (admin control) the service's

  void CheckClipboard() {   // the clipboard changed: offer copied files (and with Link, text and pictures) to the other PC
    MsgWin.ClipChanged = false;
    string[] list = new string[0]; string text = null, html = null, rtf = null; Image img = null;
    try {
      if (WinClip.ContainsFileDropList()) list = WinClip.GetFileDropList().Cast<string>().ToArray();
      else if (LinkUsed && (DateTime.UtcNow - S.ClipSetAt).TotalSeconds > 1) {   // not the change DeskGlide just made
        if (WinClip.ContainsText()) { text = WinClip.GetText(); if (S.PeerCx.Contains("rich")) { html = Format(System.Windows.Forms.TextDataFormat.Html); rtf = Format(System.Windows.Forms.TextDataFormat.Rtf); } } else if (WinClip.ContainsImage()) img = WinClip.GetImage();
      } else if (LinkUsed) return;
    } catch {   // another app is holding the clipboard: look again on the next ticks, for up to 3 s
      S.ClipBusyAt ??= DateTime.UtcNow;
      if ((DateTime.UtcNow - S.ClipBusyAt.Value).TotalSeconds < 3) MsgWin.ClipChanged = true; else S.ClipBusyAt = null;
      return;
    }
    S.ClipBusyAt = null;
    if (!C.Files) { text = html = rtf = null; img?.Dispose(); img = null; }   // the switch covers text and pictures too
    OfferClip(text, img, html, rtf);
    if (!C.Files) return;
    if (list.Length > 0 && Ps.Eq(string.Join("|", list), S.Pasted)) return;   // the files DeskGlide just put there
    copied = null;
    if (list.Length == 0) { if (S.Offer != null) { S.Offer = null; Files.Offer(null); SendState(); } return; }
    if (S.Key == null) return;   // nobody to offer them to
    long limit = (long)C.FileLimitMB << 20;
    if (S.Offer != null) { S.Offer = null; Files.Offer(null); SendState(); }   // the earlier copy is no longer on the clipboard
    copied = System.Threading.Tasks.Task.Run(() => {
      long newest = 0, bytes; try { bytes = Files.Measure(list, limit, out newest); } catch { bytes = -2; }
      return (list, bytes, newest);
    });
    copied.Wait(50); OfferCopied();   // nearly always done by now; a big folder or a slow network drive must not stall the mouse
  }
  System.Threading.Tasks.Task<(string[] List, long Bytes, long Newest)> copied;   // the newest copy only: an earlier one still being measured is dropped
  void OfferCopied() {
    if (copied == null || !copied.IsCompleted) return;
    var (list, bytes, newest) = copied.Result; copied = null; long limit = (long)C.FileLimitMB << 20;
    if (!C.Files) return;
    if (bytes < 0) {
      S.Offer = null; Files.Offer(null); SendState();
      S.FileErr = true; S.FileMsg = bytes == -1 ? "The files you copied are over the " + Rules.SizeText(limit) + " limit (Settings), so they stay here." : "DeskGlide can't read the files you copied.";
      Say(S.FileMsg); return;
    }
    Files.Offer(list); S.Offer = Rules.FileOffer(Files.OfferId, list, bytes, newest);
    S.FileErr = false; S.FileMsg = "Copied here: " + Rules.OfferText(S.Offer) + ". Move the mouse to " + PeerLabel + " and paste.";
    Say("Offering " + Rules.OfferText(S.Offer)); SendState();
  }

  static string Format(System.Windows.Forms.TextDataFormat f) { try { return WinClip.ContainsText(f) ? WinClip.GetText(f) : null; } catch { return null; } }   // the plain text goes on without it
  void OfferClip(string text, Image img, string html, string rtf) {   // text or a picture for the other PC, pulled when the mouse gets there
    string kind = ""; byte[] bytes = null;
    if (!string.IsNullOrEmpty(text)) { bytes = Rules.RichClip(text, html, rtf); kind = bytes != null ? "rich" : "text"; bytes ??= Encoding.UTF8.GetBytes(text); }
    else if (img != null) { using (img) using (var ms = new MemoryStream()) { img.Save(ms, ImageFormat.Png); kind = "png"; bytes = ms.ToArray(); } }
    string sig = bytes != null ? Dg.Hex(SHA256.HashData(bytes)) : "";
    if (sig == S.ClipSig) return;
    S.ClipSig = sig;
    if (bytes != null && Clip.Offer(kind, bytes)) S.ClipOffer = new ClipOffer { Id = Clip.OfferId, K = kind, B = bytes.Length };
    else if (S.ClipOffer == null) return;
    else { Clip.Offer("", null); S.ClipOffer = null; }   // nothing, or over 32 MB: stays here
    SendState();
  }

  void FetchClip() {   // the mouse arrived here (Link): pull the text or picture copied on the other PC
    var o = S.PeerClip;
    if (!LinkUsed || !C.Files || o == null || o.Id == "" || o.Id == S.ClipGot || Clip.Status == "busy" || S.PeerAddr == null) return;
    S.ClipGot = o.Id; Clip.Fetch(S.PeerAddr.ToString(), O.PeerPort + 1, S.Key, o.Id, AskReverse());
  }

  void PollClip() {
    string st = Clip.Status;
    if (st == "" || st == "busy") return;
    Clip.Status = "";
    if (st != "ok") { if (st != "error: gone") Say("Couldn't get the clipboard from " + PeerLabel + ": " + Unerror(st)); return; }
    byte[] b = Clip.Result; S.ClipSetAt = DateTime.UtcNow;
    bool png = Clip.ResultKind == "png", rich = Clip.ResultKind == "rich";
    try {
      object d = png ? Image.FromStream(new MemoryStream(b)) : rich ? Rules.RichData(b) : Encoding.UTF8.GetString(b);
      WinClip.SetDataObject(d, true, 30, 100);   // another app may be holding the clipboard: keep trying for 3 s
      Say("Clipboard from " + PeerLabel + ": " + (png ? "a picture" : rich ? "text with its formatting" : "text") + ", " + Rules.SizeText(b.Length) + ".");
    } catch {   // forget it was fetched, so the next time the mouse comes here gets it again (copying the same thing again there sends nothing new)
      S.ClipGot = ""; Say("The clipboard here was busy. Move the mouse to " + PeerLabel + " and back to get it again.", "error");
    }
  }
  static string Unerror(string st) { return st.StartsWith("error: ") ? st.Substring(7) : st; }

  void FetchFiles() {   // the mouse arrived here: pull the other PC's copied files
    var o = S.PeerOffer;
    if (!C.Files || o == null || o.Id == "" || o.Id == S.FetchedId || Files.Status == "busy" || S.PeerAddr == null) return;
    S.FetchedId = o.Id; S.FileErr = false; S.RetryUntil = null;
    // fetched before (DeskGlide restarted, or the other PC offered the same files again) and still here unchanged: paste
    // those instead of fetching gigabytes again. ponytail: measured on the UI thread, as the sender does when they're copied
    if (Rules.AlreadyFetched(C, o)) {
      PasteFiles(C.FetchedPaths.ToArray());
      S.FileMsg = "Already received: " + string.Join(", ", S.FileSaved.Select(Path.GetFileName)) + " (copy them again on " + PeerLabel + " after changing them to get a fresh copy).";
      Say(S.FileMsg); return;
    }
    S.FetchSig = Rules.OfferSig(o); StartFetch(o);
  }

  // With a sender that can resume (DeskGlide 6, 'resume' in cx), a cut transfer keeps what arrived (Files.Partial) and
  // this one continues from there; with 5.x, everything again, as before
  void StartFetch(FileOffer o) {
    string sig = S.PeerCx.Contains("resume") ? S.FetchSig : null;
    long have = sig != null ? Files.Partial(O.DropDir, sig) : 0;
    S.FileMsg = have > 0 ? "Resuming " + Rules.OfferText(o) + " from " + Rules.SizeText(have) + "..." : "Getting " + Rules.OfferText(o) + " from " + PeerLabel + "...";
    Say(have > 0 ? "Resuming " + Rules.OfferText(o) + " from " + Rules.SizeText(have) : "Fetching " + Rules.OfferText(o));
    Files.Fetch(S.PeerAddr.ToString(), O.PeerPort + 1, S.Key, o.Id, O.DropDir, (long)C.FileLimitMB << 20, AskReverse(), sig);
  }

  void PollFetch() {
    string st = Files.Status;
    if (st == "") RetryFetch();
    if (st == "" || st == "busy") return;
    Files.Status = "";
    if (st == "cancelled") { S.RetryUntil = null; S.FileErr = false; S.FileMsg = "Cancelled. Copy the files again on " + PeerLabel + " to get them."; Say("File transfer cancelled."); return; }
    if (st != "ok" && Files.Cut && S.PeerCx.Contains("resume")) {
      // cut off (network, sleep, DeskGlide restarted there): resume once the other PC is back, for 2 minutes after the
      // cut, a new 2 minutes after each try that got further. Moving the mouse away doesn't stop a transfer at all.
      if (S.RetryUntil == null || Files.Done > Files.From) S.RetryUntil = DateTime.UtcNow.AddMinutes(2);
      S.RetryAt = DateTime.UtcNow.AddSeconds(3);
      S.FileErr = false; S.FileMsg = "The transfer was cut off at " + Rules.SizeText(Files.Done) + " of " + Rules.SizeText(Files.Total) + ". It resumes when " + PeerLabel + " is back...";
      Say("File transfer cut off (" + Unerror(st) + "), " + Rules.SizeText(Files.Done) + " kept"); return;
    }
    S.RetryUntil = null;
    if (st != "ok") { S.FileErr = true; S.FileMsg = "Couldn't get the files: " + Unerror(st); Say(S.FileMsg, "error"); return; }
    PasteFiles(Files.Result ?? new string[0]);
    C.FetchedSig = S.FetchSig; C.FetchedPaths = S.FileSaved.ToList(); SaveConfig();   // fetched once: not again after a restart
    string names = string.Join(", ", S.FileSaved.Select(Path.GetFileName));
    S.FileErr = false; S.FileMsg = "Ready to paste: " + names + ". Saved in " + O.DropDir + ".";
    Say("Files ready to paste (Ctrl+V): " + names, "info");
  }

  void RetryFetch() {   // after a cut: the same files (by signature: the other PC's offer id is new after a restart there)
    if (S.RetryUntil == null) return;
    var o = S.PeerOffer; var now = DateTime.UtcNow;
    if (now > S.RetryUntil) {
      S.RetryUntil = null; S.FileErr = true;
      S.FileMsg = "Couldn't get the files: " + PeerLabel + " didn't come back. What arrived is kept: copy the files again on " + PeerLabel + " to continue.";
      Say(S.FileMsg, "error"); return;
    }
    if (now < S.RetryAt || !C.Files || S.Key == null || !PeerOnline || o == null || o.Id == "" || Rules.OfferSig(o) != S.FetchSig) return;
    S.RetryAt = now.AddSeconds(3); S.FetchedId = o.Id; StartFetch(o);
  }

  void PasteFiles(string[] paths) {   // on the clipboard for Ctrl+V; S.Pasted: not offered back to the other PC
    S.FileSaved = paths; S.Pasted = string.Join("|", paths); savedFor = S.FetchedId;   // a drag from the other PC waits for these
    var sc = new System.Collections.Specialized.StringCollection(); sc.AddRange(paths);
    try { var dob = new System.Windows.Forms.DataObject(); dob.SetFileDropList(sc); WinClip.SetDataObject(dob, true, 30, 100); }
    catch { Say("The files are in " + O.DropDir + ", but the clipboard was busy."); }
  }

  // The Copy files page's text
  public string FilesText() {
    if (!C.Files) return "Off.";
    if (S.FileMsg != "") return S.FileMsg;
    if (S.PeerOffer != null && S.PeerOffer.Id != S.FetchedId) return "Copied on " + PeerLabel + ": " + Rules.OfferText(S.PeerOffer) + ". They come over when the mouse moves here.";
    return "Nothing copied yet.";
  }
}
