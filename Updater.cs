// Checks this project's GitHub releases for a newer version and, only when the person clicks Update, swaps the program file.
// It never reads, moves or changes saved customers and invoices, and it sends nothing about them anywhere.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class UpdateInfo { public Version Ver; public string Notes, Url, Sha; public long Size; }

static class Updater {
#if UPDATETEST
    // practice builds only: a stand-in for GitHub on this computer
    static readonly string Feed = Environment.GetEnvironmentVariable("MECHSHOP_FEED") + "latest.json";
    static readonly string DownloadPrefix = Environment.GetEnvironmentVariable("MECHSHOP_FEED");
#else
    const string Feed = "https://api.github.com/repos/cameron1793/mechanic-shop/releases/latest";
    const string DownloadPrefix = "https://github.com/cameron1793/mechanic-shop/releases/download/";
#endif
    public const string ReleasesPage = "https://github.com/cameron1793/mechanic-shop/releases/latest";

    public static Version Current { get { Version v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); } }
    public static string Show(Version v) { return v.Build > 0 ? v.ToString(3) : v.ToString(2); }
    static string Exe { get { return Application.ExecutablePath; } }

    static HttpWebRequest Request(string url) {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(url);
        r.UserAgent = "MechanicShop-Updater"; r.Timeout = 10000; r.ReadWriteTimeout = 30000; return r;
    }

    // null when this is already the newest version. Throws when GitHub can't be reached or the release looks wrong.
    public static UpdateInfo Check(string asset) {
        string json;
        using (HttpWebResponse r = (HttpWebResponse)Request(Feed).GetResponse())
        using (StreamReader sr = new StreamReader(r.GetResponseStream())) json = sr.ReadToEnd();
        var d = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.Deserialize<Dictionary<string, object>>(json);
        Match m = Regex.Match(Convert.ToString(d["tag_name"]), @"^v?(\d+)\.(\d+)(?:\.(\d+))?$");
        if (!m.Success) return null;
        Version v = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
        if (v <= Current) return null;
        foreach (object o in (IEnumerable)d["assets"]) {
            var a = (Dictionary<string, object>)o;
            if (Convert.ToString(a["name"]) != asset) continue;
            string url = Convert.ToString(a["browser_download_url"]), dig = a.ContainsKey("digest") ? Convert.ToString(a["digest"]) : "";
            if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal) || !Regex.IsMatch(dig, "^sha256:[0-9a-f]{64}$")) return null;
            return new UpdateInfo { Ver = v, Url = url, Sha = dig.Substring(7), Size = Convert.ToInt64(a["size"]), Notes = Plain(d.ContainsKey("body") ? Convert.ToString(d["body"]) : "") };
        }
        return null;
    }
    static string Plain(string md) {
        string t = md.Replace("\r", ""); int i = t.IndexOf("## Downloads"); if (i > 0) t = t.Substring(0, i);
        t = Regex.Replace(t, @"^#+\s*", "", RegexOptions.Multiline).Replace("**", "").Replace("`", "");
        t = Regex.Replace(t, @"^- ", "\u2022 ", RegexOptions.Multiline).Trim();
        return t.Replace("\n", "\r\n");
    }
    static string Hash(string file) {
        using (SHA256 s = SHA256.Create()) using (FileStream f = File.OpenRead(file)) return BitConverter.ToString(s.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
    }

    // Downloads to the app's own folder and checks it. Nothing that fails a check is ever run or kept.
    public static string Download(UpdateInfo u, string root, Action<int> progress) {
        string dir = Path.Combine(root, "update"); Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "new.exe");
        try {
            using (HttpWebResponse r = (HttpWebResponse)Request(u.Url).GetResponse())
            using (Stream s = r.GetResponseStream())
            using (FileStream f = File.Create(file)) {
                byte[] b = new byte[65536]; long got = 0; int n;
                while ((n = s.Read(b, 0, b.Length)) > 0) {
                    got += n; if (got > u.Size) throw new Exception("the download is bigger than it should be.");
                    f.Write(b, 0, n); if (progress != null) progress((int)(got * 100 / Math.Max(1, u.Size)));
                }
                if (got != u.Size) throw new Exception("the download stopped early.");
            }
            if (Hash(file) != u.Sha) throw new Exception("the download doesn't match the one on GitHub.");
            FileVersionInfo a = FileVersionInfo.GetVersionInfo(file), me = FileVersionInfo.GetVersionInfo(Exe);
            if (a.ProductName != me.ProductName) throw new Exception("the download is a different program.");
            if (new Version(a.FileMajorPart, a.FileMinorPart, a.FileBuildPart) != u.Ver) throw new Exception("the download is a different version than expected.");
            return file;
        } catch { try { File.Delete(file); } catch { } throw; }
    }

    public static string PreviousFile(string root) { return Path.Combine(root, "previous", "program.exe"); }

    // Puts newFile in place of the running program. A running program can be renamed but not overwritten, so it is
    // renamed first and put straight back if anything goes wrong. The old version is kept in the "previous" folder.
    public static void Swap(string newFile, string root) {
        string old = Exe + ".old", want = Hash(newFile), prev = PreviousFile(root);
        Directory.CreateDirectory(Path.GetDirectoryName(prev));
        if (File.Exists(old)) { File.SetAttributes(old, FileAttributes.Normal); File.Delete(old); }
        string stage = Exe + ".new"; File.Copy(newFile, stage, true); // proves the folder can be written before anything moves
        try {
            if (Hash(stage) != want) throw new Exception("the new file didn't copy correctly.");
            File.Copy(Exe, prev, true);
            string exe = Exe;
            File.Move(exe, old);
            try { File.Move(stage, exe); } catch { File.Move(old, exe); throw; }
            try { File.SetAttributes(old, FileAttributes.Hidden); } catch { }
        } finally { try { if (File.Exists(stage)) File.Delete(stage); } catch { } }
        try { File.Delete(Path.Combine(root, "update", "new.exe")); } catch { }
    }
    // removes the renamed old program once it is no longer running
    public static void CleanUp() {
        string old = Exe + ".old";
        for (int i = 0; i < 10 && File.Exists(old); i++) {
            try { File.SetAttributes(old, FileAttributes.Normal); File.Delete(old); } catch { System.Threading.Thread.Sleep(500); }
        }
    }
}
