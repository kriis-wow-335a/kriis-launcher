"""apply_webport.py - launcher 1.5.1: the home web port comes from facts.json lan_web_port (OKPC added it 2026-12-02);
optional (older files without it keep 7393), validated 1-65535 like the other ports."""
core = r"Y:\Dev\KriisLauncher\Core.cs"
tests = r"Y:\Dev\KriisLauncher\Tests.cs"


def edit(path, pairs):
    s = open(path, encoding="utf-8").read()
    for a, b in pairs:
        assert s.count(a) == 1, (path, a[:80])
        s = s.replace(a, b)
    open(path, "w", encoding="utf-8", newline="\n").write(s)


edit(core, [
    ('        public static string LanServer => "http://" + Facts.LanHost + ":7393";',
     '        public static string LanServer => "http://" + Facts.LanHost + ":" + Facts.LanWeb;'),
    ('        public static int WebPort => IsLan ? 7393 : 443;', '        public static int WebPort => IsLan ? Facts.LanWeb : 443;'),
    ('        public static int LanLogin = 3724, PublicLogin = 43724, LanWorld = 8085, PublicWorld = 48085;',
     '        public static int LanLogin = 3724, PublicLogin = 43724, LanWorld = 8085, PublicWorld = 48085, LanWeb = 7393;'),
    ('            string ds = App.Str(d, "dxvk_sha256").ToLowerInvariant();',
     '            string ds = App.Str(d, "dxvk_sha256").ToLowerInvariant();\n'
     '            long lweb = d.ContainsKey("lan_web_port") ? App.Num(d, "lan_web_port") : LanWeb;   // optional field (v1.5.1)\n'
     '            if (lweb < 1 || lweb > 65535) return "bad web port";'),
    ('LanWorld = (int)lw; PublicWorld = (int)pw; DxvkSha = ds; Source = source;',
     'LanWorld = (int)lw; PublicWorld = (int)pw; LanWeb = (int)lweb; DxvkSha = ds; Source = source;'),
])
edit(tests, [
    ('            Check("facts: missing fields rejected", Facts.Apply(new Dictionary<string, object>(), "test") != null);',
     '            Check("facts: missing fields rejected", Facts.Apply(new Dictionary<string, object>(), "test") != null);\n'
     '            var withWeb = F(); withWeb["lan_web_port"] = 8080L;\n'
     '            Check("facts: lan_web_port read", Facts.Apply(withWeb, "test") == null && Facts.LanWeb == 8080 && App.LanServer.EndsWith(":8080"));\n'
     '            var badWeb = F(); badWeb["lan_web_port"] = 0L;\n'
     '            Check("facts: bad lan_web_port rejected", Facts.Apply(badWeb, "test") != null && Facts.LanWeb == 8080);\n'
     '            Check("facts: file without lan_web_port keeps the last value", Facts.Apply(F(), "test") == null && Facts.LanWeb == 8080);'),
    ('            (Facts.LanHost, Facts.PublicHost, Facts.LanRealmlist, Facts.PublicRealmlist, Facts.LanLogin, Facts.PublicLogin, Facts.LanWorld, Facts.PublicWorld, Facts.DxvkSha, Facts.Source) = keep;',
     '            (Facts.LanHost, Facts.PublicHost, Facts.LanRealmlist, Facts.PublicRealmlist, Facts.LanLogin, Facts.PublicLogin, Facts.LanWorld, Facts.PublicWorld, Facts.DxvkSha, Facts.Source) = keep;\n'
     '            Facts.LanWeb = 7393;'),
])
print("ok")
