// Core.cs - Kriis Launcher engine: settings, log, JSON, file sync, game-folder helpers, server API.
// Sync rules match OKPC's Kriis-WoW-Sync.ps1 v1.2: manifest of path/size/sha256, cache file .kriis-sync-cache.json (same
// format), norm_sha256 for a 4GB-patched Wow.exe, replaced files go to an archive\ folder beside them, nothing is deleted.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace KriisLauncher
{
    static class App
    {
        // v1.1: two ways in. At home / on Tailscale: the LAN server (all features). Outside: the public site (game files with an
        // invite code, register, realm status; no sign-in - /api/wow/me is LAN-only by Chris's rule "no logins on the public site").
        // v1.5: hosts/ports/realmlist come from Facts (server /wow/facts.json), these are only the built-in fallbacks
        public static string LanServer => "http://" + Facts.LanHost + ":" + Facts.LanWeb;
        public static string PublicServer => "https://" + Facts.PublicHost;
        // v1.2.1 (OKPC 2026-12-02, Chris: "move the ports to non-standard ports"): outside players log in on 43724 and the realm
        // sends them to world port 48085; at home the standard 3724 (login) / 8085 (world) stay.
        public static string RealmHost => IsLan ? Facts.LanHost : Facts.PublicHost;
        public static int LoginPort => IsLan ? Facts.LanLogin : Facts.PublicLogin;
        public static int WorldPort => IsLan ? Facts.LanWorld : Facts.PublicWorld;
        public static int WebPort => IsLan ? Facts.LanWeb : 443;
        public static string Server = LanServer;
        public static bool IsLan => Server == LanServer;
        public static string RealmLine => IsLan ? Facts.LanRealmlist : Facts.PublicRealmlist;
        public static string Realm => RealmLine.Substring("set realmlist ".Length).Trim();
        public static string Invite = "";          // X-Kriis-Invite for game files from outside (settings.invite)
        // v1.3: the version comes from the exe's own version stamp (csproj <Version>), so the updater compares like with like
        public static readonly string Version = ReadVersion();
        static string ReadVersion()
        {
            try
            {
                var v = FileVersionInfo.GetVersionInfo(System.Reflection.Assembly.GetExecutingAssembly().Location);
                return $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}";
            }
            catch { return "0.0.0"; }
        }

        // pick the LAN server if it answers within 3 s, else the public one (also if that fails - errors then say so)
        public static string ResolveServer()
        {
            foreach (var s in new[] { LanServer, PublicServer })
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(s + "/api/wow/public");
                    req.Timeout = 3000; req.UserAgent = "KriisLauncher/" + Version;
                    using var r = (HttpWebResponse)req.GetResponse();
                    if ((int)r.StatusCode < 400) { Server = s; Log("server: " + s); return s; }
                }
                catch (Exception e) { Log("server " + s + " not reachable: " + e.Message); }
            }
            Server = LanServer;
            return null;
        }
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KriisLauncher");
        public static readonly string LogDir = Path.Combine(Dir, "logs");
        static readonly object logLock = new object();

        public static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(LogDir);
                lock (logLock)
                    File.AppendAllText(Path.Combine(LogDir, "launcher-" + DateTime.Now.ToString("yyyyMMdd") + ".log"),
                        DateTime.Now.ToString("HH:mm:ss ") + msg + Environment.NewLine);
            }
            catch { }
        }

        public static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
        public static Dictionary<string, object> ParseObj(string s) => (Dictionary<string, object>)Json().DeserializeObject(s);
        public static string Str(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : "";
        public static long Num(Dictionary<string, object> d, string k) => d != null && d.TryGetValue(k, out var v) && v != null ? Convert.ToInt64(v) : 0;
        public static IEnumerable<Dictionary<string, object>> Arr(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.TryGetValue(k, out var v) || v == null) yield break;
            foreach (var o in (IEnumerable)v) if (o is Dictionary<string, object> x) yield return x;
        }

        public static WebClient Web() => new KWeb { Encoding = Encoding.UTF8 };

        // every request carries the user agent and, when set, the invite code (needed for game files from outside)
        class KWeb : WebClient
        {
            protected override WebRequest GetWebRequest(Uri address)
            {
                var r = base.GetWebRequest(address);
                if (r is HttpWebRequest h)
                {
                    h.UserAgent = "KriisLauncher/" + Version;
                    if (Invite != "" && address.Host.EndsWith("wernercd.com", StringComparison.OrdinalIgnoreCase)) h.Headers["X-Kriis-Invite"] = Invite;
                }
                return r;
            }
        }

        public static void Archive(string file, string why)
        {
            // move a file into archive\ beside it (never delete)
            var dir = Path.GetDirectoryName(file);
            var arch = Path.Combine(dir, "archive");
            Directory.CreateDirectory(arch);
            var dst = Path.Combine(arch, Path.GetFileName(file) + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + why);
            File.Move(file, dst);
        }

        public static void BackupCopy(string file, string why)
        {
            if (!File.Exists(file)) return;
            var arch = Path.Combine(Path.GetDirectoryName(file), "archive");
            Directory.CreateDirectory(arch);
            File.Copy(file, Path.Combine(arch, Path.GetFileName(file) + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + why));
        }
    }

    class Settings
    {
        public string path = @"C:\Games\WoW-3.3.5a";
        public bool hd = true;
        public string invite = "";   // v1.1: invite code for players outside the home network
        public bool auto = true;     // v1.3: keep the launcher and game up to date automatically
        public bool saveLogin;       // v1.4: "Save my sign-in" ticked
        public bool autoLogin = true;   // v1.7: PLAY logs in with the saved sign-in
        public string savedUser = "", savedPass = "";   // savedPass = DPAPI (CurrentUser) blob, base64 - never plain text
        static string File_ => Path.Combine(App.Dir, "settings.json");

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(File_))
                {
                    var d = App.ParseObj(File.ReadAllText(File_));
                    if (App.Str(d, "path") != "") s.path = App.Str(d, "path");
                    if (d.ContainsKey("hd") && d["hd"] is bool b) s.hd = b;
                    s.invite = App.Str(d, "invite");
                    if (d.ContainsKey("saveLogin") && d["saveLogin"] is bool sl) s.saveLogin = sl;
                    s.savedUser = App.Str(d, "savedUser"); s.savedPass = App.Str(d, "savedPass");
                    if (d.ContainsKey("auto") && d["auto"] is bool au) s.auto = au;
                    if (d.ContainsKey("autoLogin") && d["autoLogin"] is bool al) s.autoLogin = al;
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(App.Dir);
                File.WriteAllText(File_, App.Json().Serialize(new Dictionary<string, object> { ["path"] = path, ["hd"] = hd, ["invite"] = invite, ["auto"] = auto, ["autoLogin"] = autoLogin, ["saveLogin"] = saveLogin, ["savedUser"] = savedUser, ["savedPass"] = savedPass }), Encoding.ASCII);
            }
            catch (Exception e) { App.Log("settings save failed: " + e.Message); }
        }
    }

    // v1.4: saved sign-in. Windows DPAPI, CurrentUser scope: only this Windows account on this PC can decrypt it.
    static class Secret
    {
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("KriisLauncher/login/v1");
        public static string Protect(string plain) =>
            string.IsNullOrEmpty(plain) ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));
        public static string Unprotect(string blob)
        {
            try { return string.IsNullOrEmpty(blob) ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(blob), Entropy, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }
    }

    // v1.5: realm facts from the server's /wow/facts.json (OKPC keeps both websites on the same file).
    static class Facts
    {
        public static string LanHost = "192.168.8.109", PublicHost = "wow.wernercd.com";
        public static int LanLogin = 3724, PublicLogin = 43724, LanWorld = 8085, PublicWorld = 48085, LanWeb = 7393;
        public static string LanRealmlist = "set realmlist 192.168.8.109", PublicRealmlist = "set realmlist wow.wernercd.com:43724";
        public static string DxvkSha = "", Source = "built-in";
        static string CacheFile => Path.Combine(App.Dir, "facts.json");
        static readonly System.Text.RegularExpressions.Regex HostRx = new System.Text.RegularExpressions.Regex("^[A-Za-z0-9.-]{3,253}$");
        static readonly System.Text.RegularExpressions.Regex RealmRx = new System.Text.RegularExpressions.Regex("^set realmlist [A-Za-z0-9.-]{3,253}(:[0-9]{2,5})?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // all-or-nothing: a file with any bad value changes nothing
        public static string Apply(Dictionary<string, object> d, string source)
        {
            string lh = App.Str(d, "lan_host"), ph = App.Str(d, "public_host"), lr = App.Str(d, "lan_realmlist"), pr = App.Str(d, "public_realmlist");
            long ll = App.Num(d, "lan_login_port"), pl = App.Num(d, "public_login_port"), lw = App.Num(d, "lan_world_port"), pw = App.Num(d, "world_port");
            string ds = App.Str(d, "dxvk_sha256").ToLowerInvariant();
            long lweb = d.ContainsKey("lan_web_port") ? App.Num(d, "lan_web_port") : LanWeb;   // optional field (v1.5.1)
            if (lweb < 1 || lweb > 65535) return "bad web port";
            if (!HostRx.IsMatch(lh) || !HostRx.IsMatch(ph)) return "bad host";
            if (!RealmRx.IsMatch(lr) || !RealmRx.IsMatch(pr)) return "bad realmlist line";
            foreach (var port in new[] { ll, pl, lw, pw }) if (port < 1 || port > 65535) return "bad port";
            if (ds != "" && !System.Text.RegularExpressions.Regex.IsMatch(ds, "^[0-9a-f]{64}$")) return "bad dxvk sha256";
            LanHost = lh; PublicHost = ph; LanRealmlist = lr; PublicRealmlist = pr;
            LanLogin = (int)ll; PublicLogin = (int)pl; LanWorld = (int)lw; PublicWorld = (int)pw; LanWeb = (int)lweb; DxvkSha = ds; Source = source;
            // v1.6: account rules travel in the same file (optional block, validated on its own; a bad block keeps the old rules)
            if (d.TryGetValue("account_rules", out var ar) && ar is Dictionary<string, object> rd) { var re = Rules.Apply(rd, source); if (re != null) App.Log("facts.json " + re); }
            return null;
        }

        public static void LoadCache()
        {
            try { if (File.Exists(CacheFile)) { var e = Apply(App.ParseObj(File.ReadAllText(CacheFile)), "saved copy"); if (e != null) App.Log("facts cache ignored: " + e); } }
            catch (Exception ex) { App.Log("facts cache: " + ex.Message); }
        }

        // fetch from the server that answered; keep it if valid
        public static bool Refresh()
        {
            try
            {
                string text; using (var w = App.Web()) text = w.DownloadString(App.Server + "/wow/facts.json");
                var err = Apply(App.ParseObj(text), "server");
                if (err != null) { App.Log("facts.json rejected: " + err); return false; }
                Directory.CreateDirectory(App.Dir);
                File.WriteAllText(CacheFile + ".tmp", text, Encoding.UTF8);
                if (File.Exists(CacheFile)) File.Delete(CacheFile);
                File.Move(CacheFile + ".tmp", CacheFile);
                return true;
            }
            catch (Exception ex) { App.Log("facts.json: " + ex.Message); return false; }
        }
    }

    class SyncResult { public int Ok, Need; public long NeedBytes; public string Error; public bool Cancelled; }

    static class Sync
    {
        static string Sha(string file)
        {
            using var s = File.OpenRead(file);
            using var h = SHA256.Create();
            return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        // sha256 with the two PE header fields the "4GB patch" changes zeroed (LARGE_ADDRESS_AWARE bit, header CheckSum)
        public static string NormSha(string file)
        {
            var b = File.ReadAllBytes(file);
            if (b.Length < 0x40) return null;
            int pe = BitConverter.ToInt32(b, 0x3C);
            if (pe < 0 || pe + 92 > b.Length || b[pe] != 0x50 || b[pe + 1] != 0x45) return null;
            b[pe + 22] = (byte)(b[pe + 22] & 0xDF);
            for (int k = 0; k < 4; k++) b[pe + 88 + k] = 0;
            using var h = SHA256.Create();
            return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
        }

        public static SyncResult Run(string root, bool noHD, bool checkOnly, Action<int, string> report, CancellationToken ct)
        {
            var r = new SyncResult();
            try
            {
                Directory.CreateDirectory(root);
                report(0, "Reading the server's file list...");
                Dictionary<string, object> man;
                using (var w = App.Web()) man = App.ParseObj(w.DownloadString(App.Server + "/wow/manifest.json"));
                var files = App.Arr(man, "files").Where(f => !(noHD && App.Str(f, "group") == "hd")).ToList();

                var cacheFile = Path.Combine(root, ".kriis-sync-cache.json");
                var cache = new Dictionary<string, Dictionary<string, object>>();
                if (File.Exists(cacheFile))
                {
                    try
                    {
                        foreach (var kv in App.ParseObj(File.ReadAllText(cacheFile)))
                            if (kv.Value is Dictionary<string, object> c) cache[kv.Key] = c;
                    }
                    catch { }
                }

                var need = new List<Dictionary<string, object>>();
                int i = 0;
                foreach (var f in files)
                {
                    i++;
                    if (ct.IsCancellationRequested) { r.Cancelled = true; report(0, "Stopped."); return r; }
                    report((int)(30L * i / Math.Max(1, files.Count)), null);
                    string rel = App.Str(f, "path"), sha = App.Str(f, "sha256");
                    long size = App.Num(f, "size");
                    var local = Path.Combine(root, rel.Replace('/', '\\'));
                    var fi = new FileInfo(local);
                    if (fi.Exists && fi.Length == size)
                    {
                        long ticks = fi.LastWriteTimeUtc.Ticks;
                        if (cache.TryGetValue(rel, out var c) && App.Num(c, "ticks") == ticks && App.Str(c, "sha256") == sha) { r.Ok++; continue; }
                        report(-1, "Checking " + rel + "...");
                        if (Sha(local) == sha) { cache[rel] = new Dictionary<string, object> { ["ticks"] = ticks, ["sha256"] = sha }; r.Ok++; continue; }
                        var norm = App.Str(f, "norm_sha256");
                        if (norm != "" && NormSha(local) == norm) { cache[rel] = new Dictionary<string, object> { ["ticks"] = ticks, ["sha256"] = sha }; r.Ok++; continue; }
                    }
                    need.Add(f);
                }
                SaveCache(cacheFile, cache);
                r.Need = need.Count;
                r.NeedBytes = need.Sum(f => App.Num(f, "size"));
                double gb = Math.Round(r.NeedBytes / 1073741824.0, 2);
                if (checkOnly || need.Count == 0)
                {
                    report(100, need.Count == 0 ? $"Up to date ({r.Ok} files)." : $"{need.Count} files to download ({gb} GB). Press Install / Update.");
                    App.Log($"check {root}: ok {r.Ok}, need {need.Count} ({gb} GB)");
                    return r;
                }

                long done = 0; int n = 0;
                using (var w = App.Web())
                {
                    foreach (var f in need)
                    {
                        n++;
                        if (ct.IsCancellationRequested) { r.Cancelled = true; report(-1, "Stopped. Press Install / Update to continue."); break; }
                        string rel = App.Str(f, "path"), sha = App.Str(f, "sha256");
                        long size = App.Num(f, "size");
                        var local = Path.Combine(root, rel.Replace('/', '\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(local));
                        report(-1, $"Downloading {n}/{need.Count}: {rel} ({Math.Round(size / 1048576.0, 1)} MB)");
                        var url = App.Server + "/wow/file?g=" + Uri.EscapeDataString(App.Str(f, "group")) + "&p=" + Uri.EscapeDataString(rel);
                        var part = local + ".part";
                        w.DownloadFile(url, part);
                        if (Sha(part) != sha) { File.Delete(part); throw new Exception("checksum mismatch on " + rel + " - press Install / Update again"); }
                        if (File.Exists(local)) App.Archive(local, "replaced");
                        File.Move(part, local);
                        cache[rel] = new Dictionary<string, object> { ["ticks"] = new FileInfo(local).LastWriteTimeUtc.Ticks, ["sha256"] = sha };
                        done += size;
                        report(30 + (int)(70L * done / Math.Max(1L, r.NeedBytes)), null);
                        if (n % 20 == 0) SaveCache(cacheFile, cache);
                    }
                }
                SaveCache(cacheFile, cache);
                if (!r.Cancelled)
                {
                    r.Need = 0;
                    Game.SetRealm(root);
                    report(100, $"Done - {need.Count} files installed. Press PLAY.");
                }
                App.Log($"install {root}: {n} files downloaded{(r.Cancelled ? " (stopped)" : "")}");
            }
            catch (Exception e)
            {
                r.Error = e.Message;
                // v1.1: from outside, game files need an invite (403) - say so plainly
                if (e is WebException we && we.Response is HttpWebResponse hr && (int)hr.StatusCode == 403)
                    r.Error = App.Invite == "" ? "you're outside the home network - type your invite code (from Chris) and try again"
                                               : "the invite code was not accepted (used up, expired or mistyped) - ask Chris for a new one";
                report(-1, "Problem: " + r.Error);
                App.Log("sync error: " + e);
            }
            return r;
        }

        static void SaveCache(string file, Dictionary<string, Dictionary<string, object>> cache)
        {
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, App.Json().Serialize(cache), Encoding.ASCII);
            if (File.Exists(file)) File.Delete(file);   // the cache is ours and is rebuilt any time; replaced atomically
            File.Move(tmp, file);
        }
    }

    static class Game
    {
        public static readonly string[] Locales = { "enUS", "enGB", "deDE", "frFR", "esES", "esMX", "ruRU", "koKR", "zhCN", "zhTW" };

        public static IEnumerable<string> LocaleDirs(string root)
        {
            var data = Path.Combine(root, "Data");
            if (!Directory.Exists(data)) yield break;
            foreach (var d in Directory.GetDirectories(data))
                if (Locales.Contains(Path.GetFileName(d))) yield return d;
        }

        public static string RealmLine => App.RealmLine;

        public static void SetRealm(string root)
        {
            foreach (var d in LocaleDirs(root))
            {
                var rl = Path.Combine(d, "realmlist.wtf");
                if (File.Exists(rl) && File.ReadAllText(rl).Trim().Equals(RealmLine, StringComparison.OrdinalIgnoreCase)) continue;
                App.BackupCopy(rl, "launcher");
                File.WriteAllText(rl, RealmLine + "\r\n", Encoding.ASCII);
            }
        }

        public static string ExeVersion(string root)
        {
            var exe = Path.Combine(root, "Wow.exe");
            if (!File.Exists(exe)) return null;
            var v = FileVersionInfo.GetVersionInfo(exe);
            return $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}.{v.FilePrivatePart}";
        }

        // ---- 4 GB (LARGE_ADDRESS_AWARE) flag ----
        public static bool? IsLaa(string root)
        {
            var exe = Path.Combine(root, "Wow.exe");
            if (!File.Exists(exe)) return null;
            using var f = File.OpenRead(exe);
            var b = new byte[4096];
            f.Read(b, 0, b.Length);
            int pe = BitConverter.ToInt32(b, 0x3C);
            if (pe + 24 > b.Length) return null;
            return (b[pe + 22] & 0x20) != 0;
        }

        public static void SetLaa(string root, bool on)
        {
            var exe = Path.Combine(root, "Wow.exe");
            var b = File.ReadAllBytes(exe);
            int pe = BitConverter.ToInt32(b, 0x3C);
            if (b[pe] != 0x50 || b[pe + 1] != 0x45) throw new Exception("Wow.exe is not a Windows program file");
            bool cur = (b[pe + 22] & 0x20) != 0;
            if (cur == on) return;
            App.BackupCopy(exe, on ? "before-4GB" : "before-un4GB");
            b[pe + 22] = (byte)(on ? b[pe + 22] | 0x20 : b[pe + 22] & 0xDF);
            File.WriteAllBytes(exe, b);
            App.Log($"4GB flag {(on ? "set" : "cleared")} on {exe}");
        }

        // ---- Config.wtf ----
        public static string ConfigPath(string root) => Path.Combine(root, "WTF", "Config.wtf");

        public static Dictionary<string, string> ReadConfig(string root)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var p = ConfigPath(root);
            if (!File.Exists(p)) return d;
            foreach (var line in File.ReadAllLines(p))
            {
                var m = System.Text.RegularExpressions.Regex.Match(line, "^\\s*SET\\s+(\\S+)\\s+\"(.*)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success) d[m.Groups[1].Value] = m.Groups[2].Value;
            }
            return d;
        }

        public static void WriteConfig(string root, Dictionary<string, string> set)
        {
            var p = ConfigPath(root);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            var lines = File.Exists(p) ? File.ReadAllLines(p).ToList() : new List<string>();
            App.BackupCopy(p, "launcher");
            foreach (var kv in set)
            {
                var line = $"SET {kv.Key} \"{kv.Value}\"";
                int idx = lines.FindIndex(l => System.Text.RegularExpressions.Regex.IsMatch(l, "^\\s*SET\\s+" + System.Text.RegularExpressions.Regex.Escape(kv.Key) + "\\s", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                if (idx >= 0) lines[idx] = line; else lines.Add(line);
            }
            File.WriteAllLines(p, lines, Encoding.ASCII);
        }

        // ---- Vulkan (DXVK) ----
        public static bool HasDxvk(string root) => File.Exists(Path.Combine(root, "d3d9.dll"));

        public static string EnableDxvk(string root, Action<string> say)
        {
            var dst = Path.Combine(root, "d3d9.dll");
            byte[] dll = null; string from;
            using (var w = App.Web())
            {
                try
                {
                    // v1.1: the pinned, vetted copy OKPC hosts (dxvk 3.2 x32), checked against its published sha256
                    dll = w.DownloadData(App.Server + "/wow/extras/dxvk-x32-d3d9.dll");
                    var want = Facts.DxvkSha.Length == 64 ? Facts.DxvkSha
                             : w.DownloadString(App.Server + "/wow/extras/dxvk-x32-d3d9.dll.sha256").Trim().Split(' ', '\t')[0].ToLowerInvariant();
                    var got = BitConverter.ToString(SHA256.Create().ComputeHash(dll)).Replace("-", "").ToLowerInvariant();
                    if (want.Length == 64 && got != want) throw new Exception("the DXVK download from the Kriis server failed its checksum - try again");
                    from = "the Kriis server (dxvk 3.2, checksum ok)";
                }
                catch (WebException)
                {
                    say("Getting DXVK from GitHub (doitsujin/dxvk, latest release)...");
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    var rel = App.ParseObj(w.DownloadString("https://api.github.com/repos/doitsujin/dxvk/releases/latest"));
                    var asset = App.Arr(rel, "assets").FirstOrDefault(a => App.Str(a, "name").EndsWith(".tar.gz") && !App.Str(a, "name").Contains("native"));
                    if (asset == null) throw new Exception("no DXVK download found on GitHub");
                    var tgz = w.DownloadData(App.Str(asset, "browser_download_url"));
                    dll = TarGzFile(tgz, "/x32/d3d9.dll");
                    from = "GitHub " + App.Str(rel, "tag_name");
                }
            }
            if (dll == null || dll.Length < 100000 || dll[0] != (byte)'M' || dll[1] != (byte)'Z') throw new Exception("the DXVK download does not look like a DLL");
            if (File.Exists(dst)) App.Archive(dst, "replaced");
            File.WriteAllBytes(dst, dll);
            var conf = Path.Combine(root, "dxvk.conf");
            if (!File.Exists(conf))
                File.WriteAllText(conf, "# dxvk.conf - written by Kriis Launcher. DXVK runs the game's Direct3D 9 on Vulkan.\r\n# Remove d3d9.dll (Configure tab: Vulkan off) to go back to plain Direct3D.\r\nd3d9.samplerAnisotropy = 16\r\n", Encoding.ASCII);
            App.Log("DXVK enabled from " + from + ", sha256 " + BitConverter.ToString(SHA256.Create().ComputeHash(dll)).Replace("-", "").ToLowerInvariant());
            return from;
        }

        public static void DisableDxvk(string root)
        {
            foreach (var n in new[] { "d3d9.dll", "dxvk.conf" })
            {
                var p = Path.Combine(root, n);
                if (File.Exists(p)) App.Archive(p, "vulkan-off");
            }
            App.Log("DXVK disabled in " + root);
        }

        static byte[] TarGzFile(byte[] tgz, string endsWith)
        {
            using var gz = new GZipStream(new MemoryStream(tgz), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            gz.CopyTo(ms);
            var t = ms.ToArray();
            int pos = 0;
            while (pos + 512 <= t.Length)
            {
                var name = Encoding.ASCII.GetString(t, pos, 100).TrimEnd('\0');
                if (name == "") break;
                var prefix = Encoding.ASCII.GetString(t, pos + 345, 155).TrimEnd('\0');
                if (prefix != "") name = prefix + "/" + name;
                var sizeStr = Encoding.ASCII.GetString(t, pos + 124, 12).Trim('\0', ' ');
                long size = sizeStr == "" ? 0 : Convert.ToInt64(sizeStr, 8);
                char type = (char)t[pos + 156];
                pos += 512;
                if ((type == '0' || type == '\0') && name.EndsWith(endsWith))
                {
                    var o = new byte[size];
                    Array.Copy(t, pos, o, 0, size);
                    return o;
                }
                pos += (int)((size + 511) / 512 * 512);
            }
            return null;
        }

        // ---- add-ons (3.3.5a keeps AddOns.txt per character: WTF\Account\<ACCT>\<Realm>\<Char>\AddOns.txt) ----
        public static List<string> Accounts(string root)
        {
            var a = Path.Combine(root, "WTF", "Account");
            return Directory.Exists(a) ? Directory.GetDirectories(a).Select(Path.GetFileName).OrderBy(x => x).ToList() : new List<string>();
        }

        public static List<string> Characters(string root, string acct)
        {
            var list = new List<string>();
            var a = Path.Combine(root, "WTF", "Account", acct);
            if (!Directory.Exists(a)) return list;
            foreach (var realm in Directory.GetDirectories(a))
            {
                if (Path.GetFileName(realm).Equals("SavedVariables", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var ch in Directory.GetDirectories(realm))
                    if (!Path.GetFileName(ch).Equals("archive", StringComparison.OrdinalIgnoreCase))
                        list.Add(Path.GetFileName(realm) + "\\" + Path.GetFileName(ch));
            }
            return list;
        }

        public static List<string> AddonFolders(string root)
        {
            var d = Path.Combine(root, "Interface", "AddOns");
            if (!Directory.Exists(d)) return new List<string>();
            return Directory.GetDirectories(d).Select(Path.GetFileName)
                .Where(n => !n.StartsWith("Blizzard_", StringComparison.OrdinalIgnoreCase) && !n.Equals("archive", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // v1.5.2: add-ons that ship switched off (opt-in per character). ElvUI replaces the whole UI and overlaps Bagnon.
        public static bool IsDefaultOff(string name) =>
            name.Equals("ElvUI", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ElvUI_", StringComparison.OrdinalIgnoreCase);

        // names listed in AddOns.txt -> true = enabled
        public static Dictionary<string, bool> AddonLines(string file)
        {
            var d = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(file)) return d;
            foreach (var l in File.ReadAllLines(file))
            {
                var i = l.LastIndexOf(':');
                if (i > 0) d[l.Substring(0, i).Trim()] = !l.Substring(i + 1).Trim().Equals("disabled", StringComparison.OrdinalIgnoreCase);
            }
            return d;
        }

        // folders given: a default-off add-on the file does not mention counts as off (that is what the launcher will write)
        public static HashSet<string> DisabledAddons(string file, IEnumerable<string> folders = null)
        {
            var lines = AddonLines(file);
            var off = new HashSet<string>(lines.Where(kv => !kv.Value).Select(kv => kv.Key), StringComparer.OrdinalIgnoreCase);
            if (folders != null) foreach (var f in folders) if (IsDefaultOff(f) && !lines.ContainsKey(f)) off.Add(f);
            return off;
        }

        // write "<name>: disabled" for every installed default-off add-on a character's AddOns.txt does not mention yet.
        // Never changes a line the player set. Returns the number of files changed.
        public static int ApplyDefaultOff(string root)
        {
            var want = AddonFolders(root).Where(IsDefaultOff).ToList();
            if (want.Count == 0) return 0;
            int changed = 0;
            foreach (var acct in Accounts(root))
                foreach (var ch in Characters(root, acct))
                {
                    var f = Path.Combine(root, "WTF", "Account", acct, ch, "AddOns.txt");
                    var lines = AddonLines(f);
                    var add = want.Where(n => !lines.ContainsKey(n)).Select(n => n + ": disabled").ToList();
                    if (add.Count == 0) continue;
                    var text = File.Exists(f) ? File.ReadAllText(f) : "";
                    if (text.Length > 0 && !text.EndsWith("\n")) text += "\r\n";
                    File.WriteAllText(f, text + string.Join("\r\n", add) + "\r\n", Encoding.ASCII);
                    App.Log($"{acct}\\{ch}: {string.Join(", ", add)} (ships switched off)");
                    changed++;
                }
            return changed;
        }

        // ---- desktop shortcut ----
        public static string MakeShortcut(string name, string target, string workDir, string args, string desc)
        {
            var desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var lnk = Path.Combine(desk, name + ".lnk");
            var t = Type.GetTypeFromProgID("WScript.Shell");
            object sh = Activator.CreateInstance(t);
            object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
            var st = sc.GetType();
            st.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { target });
            st.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { workDir });
            st.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { args ?? "" });
            st.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { desc });
            st.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
            st.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
            return lnk;
        }

        public static bool TcpOpen(string host, int port, int ms = 3000)
        {
            try
            {
                using var c = new TcpClient();
                var ar = c.BeginConnect(host, port, null, null);
                return ar.AsyncWaitHandle.WaitOne(ms) && c.Connected;
            }
            catch { return false; }
        }
    }

    // ---- the realm's account API (same calls as the web dashboard) ----
    class Api
    {
        public string Session = "";
        public string User = "";
        public int Gm = -1;

        public Dictionary<string, object> Call(string path, Dictionary<string, object> body = null)
        {
            using var w = App.Web();
            w.Headers[HttpRequestHeader.ContentType] = "application/json";
            w.Headers["X-Game-Servers"] = "1";
            w.Headers["X-Account-Session"] = Session;
            try
            {
                return App.ParseObj(w.UploadString(App.Server + path, "POST", App.Json().Serialize(body ?? new Dictionary<string, object>())));
            }
            catch (WebException e) when (e.Response is HttpWebResponse r)
            {
                string msg = "HTTP " + (int)r.StatusCode; bool verify = false;
                try
                {
                    using var sr = new StreamReader(r.GetResponseStream());
                    var d = App.ParseObj(sr.ReadToEnd());
                    msg = App.Str(d, "error") != "" ? App.Str(d, "error") : App.Str(d, "msg") != "" ? App.Str(d, "msg") : msg;
                    verify = d != null && d.TryGetValue("verify", out var vf) && vf is bool vb && vb;
                }
                catch { }
                if (r.StatusCode == HttpStatusCode.Unauthorized && !path.EndsWith("/login")) { Session = ""; User = ""; Gm = -1; }
                throw new ApiError(msg, (int)r.StatusCode, verify);
            }
        }

        public Dictionary<string, object> Public()
        {
            using var w = App.Web();
            return App.ParseObj(w.DownloadString(App.Server + "/api/wow/public"));
        }
    }

    // v1.3 self-update (Chris: "make sure the launcher auto-updates and then auto-updates the game files as needed - within
    // similar rules to normal launchers"). Source order: the Kriis server's /wow/launcher.json {version, url, sha256}, then
    // GitHub kriis-wow-335a/kriis-launcher latest release (asset digest). Never runs a file whose SHA-256 or version stamp
    // doesn't match. The old exe is kept in archive\ beside it.
    class UpdateInfo { public Version Ver; public string Url, Sha, From; }

    static class Updater
    {
        public static UpdateInfo Latest()
        {
            // v1.4.1: ask both sources, keep the newest one that carries a checksum (ties prefer the Kriis server)
            var a = FromServer(); var b = FromGitHub();
            if (a == null) return b;
            if (b == null) return a;
            return b.Ver > a.Ver ? b : a;
        }

        static UpdateInfo FromServer()
        {
            try
            {
                using var w = App.Web();
                var j = App.ParseObj(w.DownloadString(App.Server + "/wow/launcher.json"));
                var url = App.Str(j, "url");
                if (url.StartsWith("/")) url = App.Server + url;
                var info = new UpdateInfo { Ver = new Version(App.Str(j, "version")), Url = url, Sha = App.Str(j, "sha256").ToLowerInvariant(), From = "the Kriis server" };
                if (info.Sha.Length == 64 && url != "") return info;
            }
            catch (Exception e) { App.Log("update check (server): " + e.Message); }
            return null;
        }

        static UpdateInfo FromGitHub()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using var w = App.Web();
                var rel = App.ParseObj(w.DownloadString("https://api.github.com/repos/kriis-wow-335a/kriis-launcher/releases/latest"));
                var asset = App.Arr(rel, "assets").FirstOrDefault(a => App.Str(a, "name").Equals("KriisLauncher.exe", StringComparison.OrdinalIgnoreCase));
                var digest = asset == null ? "" : App.Str(asset, "digest");
                if (asset != null && digest.StartsWith("sha256:"))
                    return new UpdateInfo { Ver = new Version(App.Str(rel, "tag_name").TrimStart('v', 'V')), Url = App.Str(asset, "browser_download_url"),
                                            Sha = digest.Substring(7).ToLowerInvariant(), From = "GitHub" };
            }
            catch (Exception e) { App.Log("update check (GitHub): " + e.Message); }
            return null;
        }

        public static bool IsNewer(UpdateInfo u) => u != null && u.Ver > new Version(App.Version);

        // returns null on success (the new launcher has been started; the caller must exit), else a reason
        public static string Apply(UpdateInfo u)
        {
            var exe = System.Windows.Forms.Application.ExecutablePath;
            var dir = Path.GetDirectoryName(exe);
            var neu = Path.Combine(dir, "KriisLauncher.exe.new");
            try
            {
                using (var w = App.Web()) w.DownloadFile(u.Url, neu);
                var got = BitConverter.ToString(SHA256.Create().ComputeHash(File.ReadAllBytes(neu))).Replace("-", "").ToLowerInvariant();
                if (got != u.Sha) { File.Delete(neu); return "the download failed its checksum (left the current launcher alone)"; }
                var fv = FileVersionInfo.GetVersionInfo(neu);
                var nv = new Version(fv.FileMajorPart, fv.FileMinorPart, fv.FileBuildPart);
                if (nv < u.Ver || fv.ProductName != "Kriis Launcher") { File.Delete(neu); return "the download is not the expected Kriis Launcher version"; }
                var arch = Path.Combine(dir, "archive");
                Directory.CreateDirectory(arch);
                var old = Path.Combine(arch, "KriisLauncher.exe.bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-v" + App.Version);
                File.Move(exe, old);                    // a running exe can be renamed on Windows
                File.Move(neu, exe);
                App.Log($"launcher updated {App.Version} -> {u.Ver} from {u.From}; old copy {old}");
                Process.Start(new ProcessStartInfo(exe, "--updated " + App.Version) { WorkingDirectory = dir, UseShellExecute = false });
                return null;
            }
            catch (UnauthorizedAccessException) { TryDelete(neu); return "no permission to replace the launcher in " + dir + " (move it to a folder you own)"; }
            catch (Exception e) { TryDelete(neu); App.Log("update failed: " + e); return e.Message; }
        }

        static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
    }

    class ApiError : Exception
    {
        public int Code; public bool Verify; public ApiError(string m, int c, bool verify = false) : base(m) { Code = c; Verify = verify; }
        // 404, or 401 from the server's GM-only catch-all = that endpoint doesn't exist yet
        public bool NotLive => Code == 404 || (Code == 401 && Message.Contains("GM"));
    }

    // v1.6 account rules (Chris 2026-12-03 in OKPC's /innovate: "make the account creation process consistent. account name, email,
    // password (with complexity), verify email, etc. Make all the spots consistent including the launcher."). The numbers come from
    // facts.json "account_rules" - the same file the server (wowctl.py) and the site read - so the three never disagree. The checks
    // mirror wowctl.py password_problems()/check_name()/check_email(): letter = [A-Za-z], digit-or-symbol = anything else,
    // printable ASCII only (the 3.3.5a client can't type more), case ignored (the client upper-cases before hashing). The defaults
    // below only cover a first run before facts.json has been fetched.
    static class Rules
    {
        public static int NameMin = 3, NameMax = 16, PwMin = 8, PwMax = 16, EmailMax = 254, VerifyHours = 24;
        public static string NamePattern = "^[A-Za-z0-9]+$";
        public static bool NeedLetter = true, NeedDigitOrSymbol = true, NoSpaces = true, NotName = true, EmailRequired = true;
        public static string NameHint = "3-16 letters or digits";
        public static string PasswordHint = "8-16 characters with a letter and a digit or symbol; no spaces; not your account name (capitals don't count - the game ignores case)";
        public static string VerifyHint = "We email a link to confirm your address. Your account can log in once you click it (valid 24 hours).";
        public static string Source = "built-in";

        static bool B(Dictionary<string, object> d, string k, bool def) => !d.TryGetValue(k, out var v) ? def : v is bool b ? b : throw new Exception(k + " is not true/false");
        static int N(Dictionary<string, object> d, string k, int def, int lo, int hi)
        {
            if (!d.TryGetValue(k, out var v)) return def;
            var n = Convert.ToInt64(v); if (n < lo || n > hi) throw new Exception(k + " out of range"); return (int)n;
        }
        static string S(Dictionary<string, object> d, string k, string def, int max)
        {
            if (!d.TryGetValue(k, out var v)) return def;
            var t = Convert.ToString(v) ?? ""; if (t.Length == 0 || t.Length > max) throw new Exception(k + " empty or too long"); return t;
        }

        // all-or-nothing, like Facts.Apply; a missing key keeps its default (the server does the same with _RULE_DEFAULTS)
        public static string Apply(Dictionary<string, object> d, string source)
        {
            if (d == null) return "no account_rules";
            try
            {
                int nmin = N(d, "name_min", 3, 1, 32), nmax = N(d, "name_max", 16, 1, 32), pmin = N(d, "password_min", 8, 1, 16), pmax = N(d, "password_max", 16, 1, 16);
                int emax = N(d, "email_max", 254, 6, 320), vh = N(d, "verify_hours", 24, 1, 720);
                if (nmin > nmax || pmin > pmax) return "account_rules: min above max";
                string pat = S(d, "name_pattern", "^[A-Za-z0-9]+$", 100);
                System.Text.RegularExpressions.Regex.IsMatch("x", pat);   // throws on a bad pattern
                bool l = B(d, "password_needs_letter", true), ds = B(d, "password_needs_digit_or_symbol", true), sp = B(d, "password_no_spaces", true),
                     nn = B(d, "password_not_name", true), er = B(d, "email_required_signup", true);
                string nh = S(d, "name_hint", NameHint, 300), ph = S(d, "password_hint", PasswordHint, 400), vhint = S(d, "verify_hint", VerifyHint, 400);
                NameMin = nmin; NameMax = nmax; PwMin = pmin; PwMax = pmax; EmailMax = emax; VerifyHours = vh; NamePattern = pat;
                NeedLetter = l; NeedDigitOrSymbol = ds; NoSpaces = sp; NotName = nn; EmailRequired = er;
                NameHint = nh; PasswordHint = ph; VerifyHint = vhint; Source = source;
                return null;
            }
            catch (Exception e) { return "account_rules: " + e.Message; }
        }
    }

    static class Policy
    {
        static readonly System.Text.RegularExpressions.Regex EmailOk = new System.Text.RegularExpressions.Regex(
            @"^[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9-]{1,63}(\.[A-Za-z0-9-]{1,63})*\.[A-Za-z]{2,24}$");   // = wowctl.py EMAIL_OK

        static bool IsLetter(char ch) => (ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z');

        public static string Summary => "Account name: " + Rules.NameHint + ".\nPassword: " + Rules.PasswordHint + ".";

        public static string Name(string u)
        {
            u ??= "";
            bool ok = u.Length >= Rules.NameMin && u.Length <= Rules.NameMax && System.Text.RegularExpressions.Regex.IsMatch(u, Rules.NamePattern);
            return ok ? null : "Account name: " + Rules.NameHint + ".";
        }

        // one row per rule, in the order the checklist shows them
        public static List<(string label, bool ok)> Checks(string user, string pw)
        {
            pw ??= ""; user ??= "";
            var c = new List<(string label, bool ok)>();
            if (Rules.NeedLetter) c.Add(("a letter", pw.Any(IsLetter)));
            if (Rules.NeedDigitOrSymbol) c.Add(("a digit or symbol", pw.Any(ch => !IsLetter(ch))));
            c.Add(($"{Rules.PwMin}-{Rules.PwMax} characters", pw.Length >= Rules.PwMin && pw.Length <= Rules.PwMax));
            // the server also refuses anything outside printable ASCII, so that is part of the same line
            c.Add((Rules.NoSpaces ? "no spaces" : "keyboard characters only", pw.Length > 0 && pw.All(ch => (ch > ' ' && ch <= '~') || (!Rules.NoSpaces && ch == ' '))));
            if (Rules.NotName) c.Add(("not your account name", pw.Length > 0 && (user.Length < 3 || pw.IndexOf(user, StringComparison.OrdinalIgnoreCase) < 0)));
            return c;
        }

        public static string Password(string user, string pw)
        {
            var bad = Checks(user, pw).Where(c => !c.ok).Select(c => c.label).ToList();
            return bad.Count == 0 ? null : "Password needs: " + string.Join(", ", bad) + ".";
        }

        public static string Email(string email)
        {
            email = (email ?? "").Trim();
            if (email == "") return Rules.EmailRequired ? "An email address is needed - we send a link to confirm it." : null;
            if (email.Length > Rules.EmailMax || !EmailOk.IsMatch(email)) return "That doesn't look like an email address.";
            return null;
        }

        // the live checklist under Password: one line per rule, the case note, then the match line
        public static string Live(string user, string pw, string pw2)
        {
            string M(bool ok) => ok ? "✔  " : "✘  ";
            var sb = new StringBuilder();
            foreach (var (label, ok) in Checks(user, pw)) sb.Append(M(ok)).Append(label).Append('\n');
            sb.Append("      capitals don't count\n");
            sb.Append(M(!string.IsNullOrEmpty(pw) && pw == pw2)).Append("both passwords match");
            return sb.ToString();
        }

        public static bool AllOk(string user, string email, string pw, string pw2) =>
            Name(user) == null && Email(email) == null && Password(user, pw) == null && !string.IsNullOrEmpty(pw) && pw == pw2;
    }

    // v1.7: log in for the player after PLAY (Chris 2026-12-05: "make the wow launcher play automatically login").
    // Uses the saved sign-in (DPAPI) only. How: wait for the game window, read which glue screen the 3.3.5a client shows
    // (a text field inside Wow.exe - read only, never written), and once it says "login" post the password characters and
    // Enter to that window (PostMessage - no global keystrokes, so typing elsewhere is never hit). The account name is
    // already in the box (Config.wtf accountName). Nothing is sent if the login screen does not show within the time limit.
    static class AutoLogin
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, int size, out IntPtr read);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        const uint WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_CHAR = 0x102, VM_READ = 0x10, QUERY_LIMITED = 0x1000;
        const int GlueScreen = 0x00B6A9E0;   // 3.3.5a 12340: name of the current glue screen ("login", "charselect", ...)

        // the glue screen name, or null when it can't be read (process gone, other build)
        public static string Screen(Process p)
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                if (p.HasExited) return null;
                h = OpenProcess(VM_READ | QUERY_LIMITED, false, p.Id);
                if (h == IntPtr.Zero) return null;
                var b = new byte[24];
                if (!ReadProcessMemory(h, new IntPtr(GlueScreen), b, b.Length, out var n) || n.ToInt64() == 0) return null;
                int len = Array.IndexOf(b, (byte)0); if (len < 0) len = b.Length;
                var s = Encoding.ASCII.GetString(b, 0, len);
                return s.All(c => c >= 'a' && c <= 'z') ? s : null;   // only plain lower-case screen names count
            }
            catch { return null; }
            finally { if (h != IntPtr.Zero) CloseHandle(h); }
        }

        public static IntPtr Window(Process p, int ms)
        {
            var end = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < end)
            {
                try { if (p.HasExited) return IntPtr.Zero; p.Refresh(); if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle; } catch { }
                Thread.Sleep(250);
            }
            return IntPtr.Zero;
        }

        // waits until the screen is (or, with not=true, stops being) `want`; returns the last screen seen
        public static string WaitScreen(Process p, string want, bool not, int ms, Action<string> seen = null)
        {
            var end = DateTime.Now.AddMilliseconds(ms); string last = null;
            while (DateTime.Now < end)
            {
                var s = Screen(p);
                if (s != last) { last = s; seen?.Invoke(s ?? "(unreadable)"); }
                if (s != null && (s == want) != not) return s;
                try { if (p.HasExited) return null; } catch { return null; }
                Thread.Sleep(250);
            }
            return last;
        }

        public static void Type(IntPtr w, string text)
        {
            foreach (var c in text) { PostMessage(w, WM_CHAR, new IntPtr(c), new IntPtr(1)); Thread.Sleep(20); }
        }

        public static void Enter(IntPtr w)
        {
            PostMessage(w, WM_KEYDOWN, new IntPtr(0x0D), new IntPtr(0x001C0001));
            Thread.Sleep(30);
            PostMessage(w, WM_KEYUP, new IntPtr(0x0D), unchecked(new IntPtr((int)0xC01C0001)));
        }

        // full run for PLAY: returns a line for the status bar
        public static string Run(Process p, string password, Action<string> status)
        {
            var w = Window(p, 90000);
            if (w == IntPtr.Zero) return "The game window did not appear - log in yourself.";
            status("Waiting for the login screen...");
            var s = WaitScreen(p, "login", false, 90000);
            if (s != "login") return s == null ? "Could not see the game's login screen - log in yourself." : "The game is showing '" + s + "', not the login screen - log in yourself.";
            Thread.Sleep(1200);   // let the screen finish opening (it focuses the password box last)
            if (Screen(p) != "login") return "The login screen closed - log in yourself.";
            w = p.MainWindowHandle != IntPtr.Zero ? p.MainWindowHandle : w;
            status("Logging you in...");
            Type(w, password); Enter(w);
            var after = WaitScreen(p, "login", true, 30000);
            if (after != null && after != "login") return "Logged in - pick your character.";
            return "The game is still on the login screen - check the message there (wrong password? confirm your email?).";
        }
    }
}
