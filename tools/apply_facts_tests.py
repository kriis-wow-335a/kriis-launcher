"""apply_facts_tests.py - launcher 1.5.0: tidy the post-refresh re-resolve, add facts.json tests (unit + live server)."""
form = r"Y:\Dev\KriisLauncher\MainForm.cs"
tests = r"Y:\Dev\KriisLauncher\Tests.cs"


def edit(path, pairs):
    s = open(path, encoding="utf-8").read()
    for a, b in pairs:
        assert s.count(a) == 1, (path, a[:80])
        s = s.replace(a, b)
    open(path, "w", encoding="utf-8", newline="\n").write(s)


edit(form, [("                if (await Task.Run(() => Facts.Refresh()) && !App.IsLan && App.ResolveServer() == App.LanServer) { }   // hosts may have changed\n",
             "                var freshFacts = await Task.Run(() => Facts.Refresh());\n"
             "                if (freshFacts && !App.IsLan) await Task.Run(() => App.ResolveServer());   // the home host may have changed\n")])

edit(tests, [
    ("            Check(\"empty stays empty\", Secret.Protect(\"\") == \"\" && Secret.Unprotect(\"\") == \"\");",
     "            Check(\"empty stays empty\", Secret.Protect(\"\") == \"\" && Secret.Unprotect(\"\") == \"\");\n"
     "            // v1.5 facts.json: valid file applies, any bad value changes nothing\n"
     "            Dictionary<string, object> F(string lh = \"10.0.0.5\", string pr = \"set realmlist play.example.org:43724\", long pl = 43724) => new Dictionary<string, object>\n"
     "            { [\"lan_host\"] = lh, [\"public_host\"] = \"play.example.org\", [\"lan_realmlist\"] = \"set realmlist \" + lh, [\"public_realmlist\"] = pr,\n"
     "              [\"lan_login_port\"] = 3724L, [\"public_login_port\"] = pl, [\"lan_world_port\"] = 8085L, [\"world_port\"] = 48085L };\n"
     "            var keep = (Facts.LanHost, Facts.PublicHost, Facts.LanRealmlist, Facts.PublicRealmlist, Facts.LanLogin, Facts.PublicLogin, Facts.LanWorld, Facts.PublicWorld, Facts.DxvkSha, Facts.Source);\n"
     "            Check(\"facts: valid file applies\", Facts.Apply(F(), \"test\") == null && Facts.LanHost == \"10.0.0.5\" && Facts.PublicLogin == 43724);\n"
     "            Check(\"facts: bad host rejected, nothing changed\", Facts.Apply(F(lh: \"evil host;rm\"), \"test\") != null && Facts.LanHost == \"10.0.0.5\");\n"
     "            Check(\"facts: bad realmlist rejected\", Facts.Apply(F(pr: \"set realmlist x\\r\\nset patchlist evil\"), \"test\") != null && Facts.PublicRealmlist == \"set realmlist play.example.org:43724\");\n"
     "            Check(\"facts: bad port rejected\", Facts.Apply(F(pl: 70000), \"test\") != null && Facts.PublicLogin == 43724);\n"
     "            Check(\"facts: missing fields rejected\", Facts.Apply(new Dictionary<string, object>(), \"test\") != null);\n"
     "            (Facts.LanHost, Facts.PublicHost, Facts.LanRealmlist, Facts.PublicRealmlist, Facts.LanLogin, Facts.PublicLogin, Facts.LanWorld, Facts.PublicWorld, Facts.DxvkSha, Facts.Source) = keep;"),
    ("            var (c, b) = Get(\"/api/wow/public\");\n            Check(\"public status answers\", c == 200, \"HTTP \" + c);",
     "            var (c, b) = Get(\"/api/wow/public\");\n            Check(\"public status answers\", c == 200, \"HTTP \" + c);\n"
     "            Check(\"facts.json loads and validates\", Facts.Refresh() && Facts.Source == \"server\", $\"realm {App.Realm} login {App.LoginPort} world {App.WorldPort}\");"),
])
print("ok")
