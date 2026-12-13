// DeskGlide native helpers. DeskGlide.ps1 compiles this with Add-Type (C# 5, nothing to install).

namespace DeskGlide;

// One background download (or GET when path is null) with progress. DeskGlide.ps1 polls it from its timer.
public class Job {
  public volatile string Status = "";   // "" while running, then "ok" or "error: ..."
  public long Done, Total;
  public string Text;                    // the body, for a GET
  public static Job Start(string url, string path, string sha256, string extractTo) {
    var j = new Job();   // PowerShell passes $null as "": treat both as "not given"
    var t = new Thread(() => j.Run(url, N(path), N(sha256), N(extractTo))); t.IsBackground = true; t.Start(); return j;
  }
  static string N(string s) { return string.IsNullOrEmpty(s) ? null : s;
  }
  void Run(string url, string path, string sha256, string extractTo) {
    try {
      ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
      var rq = WebRequest.Create(url); var http = rq as HttpWebRequest; if (http != null) http.UserAgent = "DeskGlide"; rq.Timeout = 30000;   // GitHub wants a User-Agent
      using (var rs = rq.GetResponse()) using (var s = rs.GetResponseStream()) {
        Total = rs.ContentLength;
        Stream o = path == null ? (Stream)new MemoryStream() : File.Create(path);
        using (var h = SHA256.Create()) {
          try {
            var b = new byte[65536]; int n;
            while ((n = s.Read(b, 0, b.Length)) > 0) { o.Write(b, 0, n); h.TransformBlock(b, 0, n, null, 0); Done += n; }
            h.TransformFinalBlock(b, 0, 0);
            if (path == null) Text = Encoding.UTF8.GetString(((MemoryStream)o).ToArray());
          } finally { o.Close(); }
          if (sha256 != null && Dg.Hex(h.Hash) != sha256.ToLowerInvariant()) {
            File.Delete(path); Status = "error: the download's SHA256 doesn't match the release, so it was deleted"; return;
          }
        }
      }
      if (extractTo != null) {   // into a temp folder first, so a half-extracted copy is never used
        string tmp = extractTo + ".part";
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        ZipFile.ExtractToDirectory(path, tmp);   // refuses entries that point outside tmp
        if (Directory.Exists(extractTo)) Directory.Delete(extractTo, true);
        Directory.Move(tmp, extractTo);
      }
      Status = "ok";
    } catch (Exception e) { Status = "error: " + e.Message; }
  }
}
