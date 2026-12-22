using System.Linq;
using System.Text.Json.Nodes;

namespace DeskGlide;

// Auto-update: once a day ask GitHub for the latest release; the user clicks to install it. The release's zip holds
// DeskGlide.exe; it is downloaded, checked against the SHA256 digest GitHub keeps for the asset, extracted, then swapped in
// for the running exe (Windows lets a running exe be renamed, not overwritten) and started; it waits for this copy to quit.
public partial class AppCore {
  static readonly string[] UpdateFiles = { "DeskGlide.exe", "README.md", "LICENSE" };   // what an update replaces in the app folder

  void PollUpdate() {
    if (UpdateRepo == "" || Install.Packaged || (!Agreed && !Paired)) return;   // from the Store: the Store updates it. A new user agrees first
    var u = S.Upd;
    if (u == null) {   // a minute after start, then daily
      if ((DateTime.UtcNow - S.StartedAt).TotalSeconds < 60 || Ps.NowMs - C.UpdateAt < 86400000) return;
      C.UpdateAt = Ps.NowMs; SaveConfig();
      S.Upd = new UpdateJob { Stage = "check", Job = Job.Start("https://api.github.com/repos/" + UpdateRepo + "/releases/latest", null, null, null) }; return;
    }
    var j = u.Job; if (j == null || j.Status == "") return;
    if (u.Stage == "check") {
      S.Upd = null;
      if (j.Status != "ok") { Say("Update check failed: " + Unerror(j.Status)); return; }
      var rel = JsonNode.Parse(j.Text); string ver = Rules.NewerVersion(Ps.Str(rel?["tag_name"]), Version); var a = Rules.PickAsset(rel, "DeskGlide-*.zip");
      string sha = a != null ? Rules.ParseDigest(Ps.Str(a["digest"])) : null;
      if (ver != null && sha != null) { S.Newer = new NewerRelease { Ver = ver, Url = Ps.Str(a["browser_download_url"]), Sha = sha, Page = Ps.Str(rel["html_url"]) }; Say("DeskGlide " + ver + " is available."); }
      return;
    }
    if (j.Status != "ok") { S.Upd = null; S.UpdMsg = "The update didn't download: " + Unerror(j.Status); Say(S.UpdMsg, "error"); return; }
    // downloaded, SHA256 checked and extracted: swap it in, start it and quit
    string err = Swap(u.Dir, Install.ExeDir);
    if (err != null) { S.Upd = null; S.UpdMsg = "The update didn't install: " + err; Say(S.UpdMsg, "error"); return; }
    Process.Start(new ProcessStartInfo(Environment.ProcessPath, "--wait " + Environment.ProcessId + " --show-window") { UseShellExecute = false })?.Dispose();
    Say("Installing DeskGlide " + S.Newer.Ver + "; it restarts in a moment.");
    ExitRequested?.Invoke();
  }

  public void StartUpdate() {   // the link under the list of pages
    var n = S.Newer; if (n == null || S.Upd != null) return;
    if (!Install.SamePath(Install.ExeDir, Install.AppDir(O.DataDir))) { Open(n.Page); return; }   // not the installed copy: show the release page, --install does the rest
    string dir = Path.Combine(O.DataDir, "update", System.Text.RegularExpressions.Regex.Replace(n.Ver, @"[^\w.-]", ""));
    Directory.CreateDirectory(Path.GetDirectoryName(dir));
    S.UpdMsg = ""; S.Upd = new UpdateJob { Stage = "get", Dir = dir, Job = Job.Start(n.Url, dir + ".zip", n.Sha, dir) };
  }
  public string UpdateText() {   // the link under the list of pages
    if (S.UpdMsg != "") return S.UpdMsg;
    if (S.Upd != null && S.Upd.Stage == "get") return "Downloading DeskGlide " + S.Newer.Ver + "... " + (S.Upd.Job.Total > 0 ? ((int)Math.Round(100.0 * S.Upd.Job.Done / S.Upd.Job.Total)).ToString() : "") + "%";
    return S.Newer != null ? "Update available: DeskGlide " + S.Newer.Ver : "";
  }

  // The files of the extracted release (found anywhere in `from`) into `to`; the old ones go to to\.previous. Rolls back if
  // a copy fails. null when done, else why not.
  public static string Swap(string from, string to) {
    string bak = Path.Combine(to, ".previous"); Directory.CreateDirectory(bak);
    var src = UpdateFiles.ToDictionary(f => f, f => Directory.EnumerateFiles(from, f, SearchOption.AllDirectories).FirstOrDefault());
    if (src["DeskGlide.exe"] == null) return "there is no DeskGlide.exe in it";
    var moved = new List<string>();
    try {
      foreach (var (f, s) in src) {
        if (s == null) continue;
        string dst = Path.Combine(to, f), old = Path.Combine(bak, f);
        if (File.Exists(dst)) { File.Delete(old); File.Move(dst, old); moved.Add(f); }   // a move, so the running exe can be replaced
        File.Copy(s, dst, true); Install.Unblock(dst);
      }
      return null;
    } catch (Exception e) {
      foreach (string f in moved) try { File.Move(Path.Combine(bak, f), Path.Combine(to, f), true); } catch { }   // a move: works on a full disk too
      return e.Message;
    }
  }
}
