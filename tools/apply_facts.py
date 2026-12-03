"""apply_facts.py - launcher 1.5.0: read realm hosts/ports/realmlist lines from the server's /wow/facts.json (Chris: "make the
launcher read facts.json"; OKPC's single source for both websites). Order: built-in defaults -> last good copy cached in
%APPDATA%\\KriisLauncher\\facts.json -> fresh copy from the server once found. Every value is validated before use."""
core = r"Y:\Dev\KriisLauncher\Core.cs"
form = r"Y:\Dev\KriisLauncher\MainForm.cs"


def edit(path, pairs):
    s = open(path, encoding="utf-8").read()
    for a, b in pairs:
        assert s.count(a) == 1, (path, a[:80])
        s = s.replace(a, b)
    open(path, "w", encoding="utf-8", newline="\n").write(s)


edit(core, [
    ('        public const string LanServer = "http://192.168.8.109:7393", PublicServer = "https://wow.wernercd.com";\n',
     '        // v1.5: hosts/ports/realmlist come from Facts (server /wow/facts.json), these are only the built-in fallbacks\n'
     '        public static string LanServer => "http://" + Facts.LanHost + ":7393";\n'
     '        public static string PublicServer => "https://" + Facts.PublicHost;\n'),
    ('        public const string LanRealm = "192.168.8.109", PublicRealm = "wow.wernercd.com:43724";\n'
     '        public const string LanHost = "192.168.8.109", PublicHost = "wow.wernercd.com";\n'
     '        public static string RealmHost => IsLan ? LanHost : PublicHost;\n'
     '        public static int LoginPort => IsLan ? 3724 : 43724;\n'
     '        public static int WorldPort => IsLan ? 8085 : 48085;\n',
     '        public static string RealmHost => IsLan ? Facts.LanHost : Facts.PublicHost;\n'
     '        public static int LoginPort => IsLan ? Facts.LanLogin : Facts.PublicLogin;\n'
     '        public static int WorldPort => IsLan ? Facts.LanWorld : Facts.PublicWorld;\n'),
    ('        public static string Realm => IsLan ? LanRealm : PublicRealm;\n',
     '        public static string RealmLine => IsLan ? Facts.LanRealmlist : Facts.PublicRealmlist;\n'
     '        public static string Realm => RealmLine.Substring("set realmlist ".Length).Trim();\n'),
    ('        public static string RealmLine => "set realmlist " + App.Realm;\n',
     '        public static string RealmLine => App.RealmLine;\n'),
    # DXVK: also accept the checksum published in facts.json
    ('                    var want = w.DownloadString(App.Server + "/wow/extras/dxvk-x32-d3d9.dll.sha256").Trim().Split(\' \', \'\\t\')[0].ToLowerInvariant();',
     '                    var want = Facts.DxvkSha.Length == 64 ? Facts.DxvkSha\n'
     '                             : w.DownloadString(App.Server + "/wow/extras/dxvk-x32-d3d9.dll.sha256").Trim().Split(\' \', \'\\t\')[0].ToLowerInvariant();'),
    ('    class SyncResult {',
     '    // v1.5: realm facts from the server\'s /wow/facts.json (OKPC keeps both websites on the same file).\n'
     '    static class Facts\n'
     '    {\n'
     '        public static string LanHost = "192.168.8.109", PublicHost = "wow.wernercd.com";\n'
     '        public static int LanLogin = 3724, PublicLogin = 43724, LanWorld = 8085, PublicWorld = 48085;\n'
     '        public static string LanRealmlist = "set realmlist 192.168.8.109", PublicRealmlist = "set realmlist wow.wernercd.com:43724";\n'
     '        public static string DxvkSha = "", Source = "built-in";\n'
     '        static string CacheFile => Path.Combine(App.Dir, "facts.json");\n'
     '        static readonly System.Text.RegularExpressions.Regex HostRx = new System.Text.RegularExpressions.Regex("^[A-Za-z0-9.-]{3,253}$");\n'
     '        static readonly System.Text.RegularExpressions.Regex RealmRx = new System.Text.RegularExpressions.Regex("^set realmlist [A-Za-z0-9.-]{3,253}(:[0-9]{2,5})?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);\n'
     '\n'
     '        // all-or-nothing: a file with any bad value changes nothing\n'
     '        public static string Apply(Dictionary<string, object> d, string source)\n'
     '        {\n'
     '            string lh = App.Str(d, "lan_host"), ph = App.Str(d, "public_host"), lr = App.Str(d, "lan_realmlist"), pr = App.Str(d, "public_realmlist");\n'
     '            long ll = App.Num(d, "lan_login_port"), pl = App.Num(d, "public_login_port"), lw = App.Num(d, "lan_world_port"), pw = App.Num(d, "world_port");\n'
     '            string ds = App.Str(d, "dxvk_sha256").ToLowerInvariant();\n'
     '            if (!HostRx.IsMatch(lh) || !HostRx.IsMatch(ph)) return "bad host";\n'
     '            if (!RealmRx.IsMatch(lr) || !RealmRx.IsMatch(pr)) return "bad realmlist line";\n'
     '            foreach (var port in new[] { ll, pl, lw, pw }) if (port < 1 || port > 65535) return "bad port";\n'
     '            if (ds != "" && !System.Text.RegularExpressions.Regex.IsMatch(ds, "^[0-9a-f]{64}$")) return "bad dxvk sha256";\n'
     '            LanHost = lh; PublicHost = ph; LanRealmlist = lr; PublicRealmlist = pr;\n'
     '            LanLogin = (int)ll; PublicLogin = (int)pl; LanWorld = (int)lw; PublicWorld = (int)pw; DxvkSha = ds; Source = source;\n'
     '            return null;\n'
     '        }\n'
     '\n'
     '        public static void LoadCache()\n'
     '        {\n'
     '            try { if (File.Exists(CacheFile)) { var e = Apply(App.ParseObj(File.ReadAllText(CacheFile)), "saved copy"); if (e != null) App.Log("facts cache ignored: " + e); } }\n'
     '            catch (Exception ex) { App.Log("facts cache: " + ex.Message); }\n'
     '        }\n'
     '\n'
     '        // fetch from the server that answered; keep it if valid\n'
     '        public static bool Refresh()\n'
     '        {\n'
     '            try\n'
     '            {\n'
     '                string text; using (var w = App.Web()) text = w.DownloadString(App.Server + "/wow/facts.json");\n'
     '                var err = Apply(App.ParseObj(text), "server");\n'
     '                if (err != null) { App.Log("facts.json rejected: " + err); return false; }\n'
     '                Directory.CreateDirectory(App.Dir);\n'
     '                File.WriteAllText(CacheFile + ".tmp", text, Encoding.UTF8);\n'
     '                if (File.Exists(CacheFile)) File.Delete(CacheFile);\n'
     '                File.Move(CacheFile + ".tmp", CacheFile);\n'
     '                return true;\n'
     '            }\n'
     '            catch (Exception ex) { App.Log("facts.json: " + ex.Message); return false; }\n'
     '        }\n'
     '    }\n\n'
     '    class SyncResult {'),
])

edit(form, [
    # cached facts before the first server lookup, fresh facts right after it
    ('                lblRealm.Text = "Finding the Kriis server...";\n                await Task.Run(() => App.ResolveServer());\n',
     '                lblRealm.Text = "Finding the Kriis server...";\n'
     '                Facts.LoadCache();                                   // v1.5: last good facts.json first\n'
     '                await Task.Run(() => App.ResolveServer());\n'
     '                if (await Task.Run(() => Facts.Refresh()) && !App.IsLan && App.ResolveServer() == App.LanServer) { }   // hosts may have changed\n'),
    ('                AddCheck("Realm list " + Path.GetFileName(d), txt.Equals(Game.RealmLine, StringComparison.OrdinalIgnoreCase), txt);',
     '                AddCheck("Realm list " + Path.GetFileName(d), txt.Equals(Game.RealmLine, StringComparison.OrdinalIgnoreCase), txt + (txt.Equals(Game.RealmLine, StringComparison.OrdinalIgnoreCase) ? "" : "  (should be: " + Game.RealmLine + ")"));'),
])

# show where the facts came from at the top of the checks list
s = open(form, encoding="utf-8").read()
a = '            AddCheck("Game", ver == "3.3.5.12340",'
assert s.count(a) == 1
s = s.replace(a, '            AddCheck("Server facts", Facts.Source == "server" ? true : (bool?)null, "from " + Facts.Source + " - realm " + App.Realm + ", login " + App.LoginPort + ", world " + App.WorldPort);\n' + a)
open(form, "w", encoding="utf-8", newline="\n").write(s)
print("ok")
