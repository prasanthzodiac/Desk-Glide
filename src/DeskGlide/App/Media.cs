using System.Linq;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace DeskGlide;

// What plays on a PC, for the control center: from Windows' own media controls, so it works with any player or browser that
// shows up there. In the state message ('np') only while the other PC has its control center open ('wp').
public class NowPlaying {
  public string Title = "", Artist = "", Art = ""; public bool Playing;   // Title "" = nothing; Art: the cover's id, "" = none
  public bool Any { get { return Title != ""; } }
  public JsonObject Json() { return new JsonObject { ["t"] = Title, ["a"] = Artist, ["p"] = Playing, ["i"] = Art }; }
  public static NowPlaying From(JsonNode n) {
    if (n is not JsonObject o) return null;
    string art = Ps.Str(o["i"]);
    return new NowPlaying { Title = Rules.Line(Ps.Str(o["t"]), 100), Artist = Rules.Line(Ps.Str(o["a"]), 60), Playing = Ps.Bool(o["p"]), Art = art.Length == 16 && art.All(Uri.IsHexDigit) ? art : "" };
  }
  public bool Same(NowPlaying x) { return x != null && x.Title == Title && x.Artist == Artist && x.Art == Art && x.Playing == Playing; }
}

public static partial class Rules {
  // One short clean line of a text that comes from another program or the other PC
  public static string Line(string s, int max) {
    s = new string((s ?? "").Select(c => c is '\r' or '\n' or '\t' ? ' ' : c).Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
    if (s.Length <= max) return s;
    int cut = char.IsHighSurrogate(s[max - 1]) ? max - 1 : max; return s.Substring(0, cut).TrimEnd() + "...";
  }
}

// Windows' media sessions on this PC. Every call can take a moment: never on the window's thread.
static class Player {
  public sealed class Cover { public string Id; public byte[] Jpeg; }
  public static volatile Cover Art;   // of what plays here
  static GlobalSystemMediaTransportControlsSessionManager all; static string last; static DateTime changed;

  static async Task<GlobalSystemMediaTransportControlsSession> Session() {   // the one that plays, else the one the media keys reach
    all ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
    return all.GetSessions().FirstOrDefault(s => IsPlaying(s)) ?? all.GetCurrentSession();
  }
  static bool IsPlaying(GlobalSystemMediaTransportControlsSession s) { return s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }

  public static async Task<NowPlaying> Read() {
    var s = await Session(); var o = new NowPlaying(); if (s == null) { Art = null; last = null; return o; }
    var p = await s.TryGetMediaPropertiesAsync();
    o.Title = Rules.Line(p?.Title, 100); o.Artist = Rules.Line(p?.Artist, 60); o.Playing = IsPlaying(s);
    if (o.Title == "") { Art = null; last = null; return o; }
    string key = o.Title + "\n" + o.Artist;
    if (key != last) { last = key; changed = DateTime.UtcNow; Art = null; }
    // a browser sets the cover a moment after the title: look again for a few seconds, then leave it
    if ((DateTime.UtcNow - changed).TotalSeconds < 6 && p.Thumbnail != null) try {
      using var r = await p.Thumbnail.OpenReadAsync();
      if (r.Size is > 0 and < 8 << 20) {
        using var ms = new MemoryStream(); using (var i = r.AsStreamForRead()) await i.CopyToAsync(ms);
        byte[] j = Small(ms.ToArray()); string id = Dg.Hex(SHA256.HashData(j)).Substring(0, 16); if (Art?.Id != id) Art = new Cover { Id = id, Jpeg = j };
      }
    } catch { }   // no cover: the title is enough
    o.Art = Art?.Id ?? ""; return o;
  }
  internal static byte[] Small(byte[] pic) {   // 200 pixels high, as a JPEG of a few KB
    var b = new BitmapImage(); b.BeginInit(); b.StreamSource = new MemoryStream(pic); b.DecodePixelHeight = 200; b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit(); b.Freeze();
    var e = new JpegBitmapEncoder { QualityLevel = 85 }; e.Frames.Add(BitmapFrame.Create(b)); using var o = new MemoryStream(); e.Save(o); return o.ToArray();
  }
  public static async Task<bool> Do(string cmd) {   // false: nothing here takes it
    var s = await Session(); if (s == null) return false;
    return cmd == "play" ? await s.TryTogglePlayPauseAsync() : cmd == "next" ? await s.TrySkipNextAsync() : await s.TrySkipPreviousAsync();
  }
}

public partial class AppCore {
  public event Action PanelRequested;   // the hotkey, or the Sound page: open or close the control center
  public void TogglePanel() { PanelRequested?.Invoke(); }
  public bool CanNow { get { return PeerOnline && S.PeerCx.Contains("now"); } }
  int reading; DateTime readAt = DateTime.MinValue; volatile NowPlaying read; Task<byte[]> artTask; string artWant = "";

  public void SetPanel(bool open) {   // from the control center: while it is open, both PCs look at what plays
    if (S.Panel == open) return;
    S.Panel = open; readAt = DateTime.MinValue; if (!open) S.PeerNow = null; else artWant = S.PeerArt?.Id ?? "";   // a cover that didn't come is asked for again
    SendState();
  }
  void TickMedia(DateTime now) {   // twice a second
    bool asked = now < S.PeerWants;
    if (!S.Panel && !asked) { S.MyNow = null; read = null; return; }
    if (now >= readAt && Interlocked.CompareExchange(ref reading, 1, 0) == 0) {
      readAt = now.AddSeconds(1);
      Task.Run(async () => { try { read = await Player.Read(); } catch { read = new NowPlaying(); } finally { Volatile.Write(ref reading, 0); } });
    }
    var r = read; read = null;
    if (r != null && !r.Same(S.MyNow)) { S.MyNow = r; if (asked) SendState(); }
    // the other PC's cover: asked for once, over the encrypted file port
    if (artTask != null && artTask.IsCompleted) { var t = artTask; artTask = null; if (t.IsCompletedSuccessfully && t.Result != null) S.PeerArt = new Player.Cover { Id = artWant, Jpeg = t.Result }; }
    string id = S.PeerNow?.Art ?? "";
    if (S.Panel && id != "" && id != artWant && artTask == null && CanNow) {
      artWant = id; string host = S.PeerAddr.ToString(), tk = AskReverse(); int port = O.PeerPort + 1; byte[] key = S.Key;
      artTask = Task.Run(() => { byte[] b = Clip.Get(host, port, key, "art:" + id, tk, out string kind); return kind == "art" && b.Length < 1 << 20 ? b : null; });
    }
  }
  // Previous, play or pause, next: on this PC. The media key if no player answers: that starts some of them
  public void MediaHere(string cmd) {
    int vk = Rules.MediaVk(cmd); if (vk == 0) return;
    if (Link.NoInject) { Say("Would press media key " + vk.ToString("X2") + "."); return; }
    readAt = DateTime.UtcNow.AddMilliseconds(300);
    Task.Run(async () => { bool ok = false; try { ok = await Player.Do(cmd); } catch { } if (!ok) PressMedia(vk); });
  }
}
