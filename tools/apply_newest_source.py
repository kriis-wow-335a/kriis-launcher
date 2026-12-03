"""apply_newest_source.py - launcher 1.4.1: check BOTH update sources and take the newest verified version (1.3.0-1.4.0
returned the server's answer first, so a server that lagged GitHub held every launcher back - seen 2026-12-02 23:44)."""
p = r"Y:\Dev\KriisLauncher\Core.cs"
s = open(p, encoding="utf-8").read()
old_head = "        public static UpdateInfo Latest()\n        {\n            try\n            {\n                using var w = App.Web();\n                var j = App.ParseObj(w.DownloadString(App.Server + \"/wow/launcher.json\"));"
new_head = ("        public static UpdateInfo Latest()\n        {\n"
            "            // v1.4.1: ask both sources, keep the newest one that carries a checksum (ties prefer the Kriis server)\n"
            "            var a = FromServer(); var b = FromGitHub();\n"
            "            if (a == null) return b;\n"
            "            if (b == null) return a;\n"
            "            return b.Ver > a.Ver ? b : a;\n"
            "        }\n\n"
            "        static UpdateInfo FromServer()\n        {\n            try\n            {\n                using var w = App.Web();\n                var j = App.ParseObj(w.DownloadString(App.Server + \"/wow/launcher.json\"));")
assert s.count(old_head) == 1
s = s.replace(old_head, new_head)
old_mid = ("            catch (Exception e) { App.Log(\"update check (server): \" + e.Message); }\n"
           "            try\n            {\n                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;")
new_mid = ("            catch (Exception e) { App.Log(\"update check (server): \" + e.Message); }\n"
           "            return null;\n        }\n\n"
           "        static UpdateInfo FromGitHub()\n        {\n"
           "            try\n            {\n                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;")
assert s.count(old_mid) == 1
s = s.replace(old_mid, new_mid)
open(p, "w", encoding="utf-8", newline="\n").write(s)
print("ok")
