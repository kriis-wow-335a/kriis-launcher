"""apply_defaultoff.py - launcher 1.5.2: ElvUI (and any ElvUI_* folder) is written DISABLED in each character's AddOns.txt
unless the player already chose (OKPC 2026-12-03, for Chris's "add ... weakauras and elvui": ElvUI replaces the whole UI and
overlaps Bagnon, so it ships "installed switched off", opt-in per character). 3.3.5a enables any add-on NOT listed in
AddOns.txt, so the launcher must write the line; a line the player set (enabled or disabled) is never changed."""
core = r"Y:\Dev\KriisLauncher\Core.cs"
form = r"Y:\Dev\KriisLauncher\MainForm.cs"
tests = r"Y:\Dev\KriisLauncher\Tests.cs"
proj = r"Y:\Dev\KriisLauncher\KriisLauncher.csproj"


def edit(path, pairs):
    s = open(path, encoding="utf-8").read()
    for a, b in pairs:
        assert s.count(a) == 1, (path, a[:80])
        s = s.replace(a, b)
    open(path, "w", encoding="utf-8", newline="\n").write(s)


edit(core, [
    ('        public static HashSet<string> DisabledAddons(string file)\n'
     '        {\n'
     '            var off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);\n'
     '            if (!File.Exists(file)) return off;\n'
     '            foreach (var l in File.ReadAllLines(file))\n'
     '            {\n'
     '                var i = l.LastIndexOf(\':\');\n'
     '                if (i > 0 && l.Substring(i + 1).Trim().Equals("disabled", StringComparison.OrdinalIgnoreCase)) off.Add(l.Substring(0, i).Trim());\n'
     '            }\n'
     '            return off;\n'
     '        }\n',
     '        // v1.5.2: add-ons that ship switched off (opt-in per character). ElvUI replaces the whole UI and overlaps Bagnon.\n'
     '        public static bool IsDefaultOff(string name) =>\n'
     '            name.Equals("ElvUI", StringComparison.OrdinalIgnoreCase) || name.StartsWith("ElvUI_", StringComparison.OrdinalIgnoreCase);\n'
     '\n'
     '        // names listed in AddOns.txt -> true = enabled\n'
     '        public static Dictionary<string, bool> AddonLines(string file)\n'
     '        {\n'
     '            var d = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);\n'
     '            if (!File.Exists(file)) return d;\n'
     '            foreach (var l in File.ReadAllLines(file))\n'
     '            {\n'
     '                var i = l.LastIndexOf(\':\');\n'
     '                if (i > 0) d[l.Substring(0, i).Trim()] = !l.Substring(i + 1).Trim().Equals("disabled", StringComparison.OrdinalIgnoreCase);\n'
     '            }\n'
     '            return d;\n'
     '        }\n'
     '\n'
     '        // folders given: a default-off add-on the file does not mention counts as off (that is what the launcher will write)\n'
     '        public static HashSet<string> DisabledAddons(string file, IEnumerable<string> folders = null)\n'
     '        {\n'
     '            var lines = AddonLines(file);\n'
     '            var off = new HashSet<string>(lines.Where(kv => !kv.Value).Select(kv => kv.Key), StringComparer.OrdinalIgnoreCase);\n'
     '            if (folders != null) foreach (var f in folders) if (IsDefaultOff(f) && !lines.ContainsKey(f)) off.Add(f);\n'
     '            return off;\n'
     '        }\n'
     '\n'
     '        // write "<name>: disabled" for every installed default-off add-on a character\'s AddOns.txt does not mention yet.\n'
     '        // Never changes a line the player set. Returns the number of files changed.\n'
     '        public static int ApplyDefaultOff(string root)\n'
     '        {\n'
     '            var want = AddonFolders(root).Where(IsDefaultOff).ToList();\n'
     '            if (want.Count == 0) return 0;\n'
     '            int changed = 0;\n'
     '            foreach (var acct in Accounts(root))\n'
     '                foreach (var ch in Characters(root, acct))\n'
     '                {\n'
     '                    var f = Path.Combine(root, "WTF", "Account", acct, ch, "AddOns.txt");\n'
     '                    var lines = AddonLines(f);\n'
     '                    var add = want.Where(n => !lines.ContainsKey(n)).Select(n => n + ": disabled").ToList();\n'
     '                    if (add.Count == 0) continue;\n'
     '                    var text = File.Exists(f) ? File.ReadAllText(f) : "";\n'
     '                    if (text.Length > 0 && !text.EndsWith("\\n")) text += "\\r\\n";\n'
     '                    File.WriteAllText(f, text + string.Join("\\r\\n", add) + "\\r\\n", Encoding.ASCII);\n'
     '                    App.Log($"{acct}\\\\{ch}: {string.Join(", ", add)} (ships switched off)");\n'
     '                    changed++;\n'
     '                }\n'
     '            return changed;\n'
     '        }\n'),
])

edit(form, [
    # after a real sync, next to SetRealm
    ('            if (r.Error == null && !checkOnly && !r.Cancelled) { try { Game.SetRealm(root); } catch { } }\n',
     '            if (r.Error == null && !checkOnly && !r.Cancelled) { try { Game.SetRealm(root); } catch { } }\n'
     '            if (r.Error == null && !checkOnly) { try { Game.ApplyDefaultOff(root); } catch (Exception ex) { App.Log("default-off: " + ex.Message); } }\n'),
    # before starting the game (covers characters made since the last sync)
    ('            try { Game.SetRealm(GamePath); } catch (Exception ex) { App.Log("realm set failed: " + ex.Message); }\n            SaveSettings();\n',
     '            try { Game.SetRealm(GamePath); } catch (Exception ex) { App.Log("realm set failed: " + ex.Message); }\n'
     '            try { Game.ApplyDefaultOff(GamePath); } catch (Exception ex) { App.Log("default-off: " + ex.Message); }\n'
     '            SaveSettings();\n'),
    # the Add-ons tab shows them unticked until the player turns them on
    ('            var off = t.Count > 0 ? Game.DisabledAddons(AddonsTxt(t[0])) : new HashSet<string>();\n'
     '            foreach (var a in Game.AddonFolders(GamePath)) lstAdd.Items.Add(a, !off.Contains(a));\n',
     '            var folders = Game.AddonFolders(GamePath);\n'
     '            var off = t.Count > 0 ? Game.DisabledAddons(AddonsTxt(t[0]), folders) : new HashSet<string>(folders.Where(Game.IsDefaultOff), StringComparer.OrdinalIgnoreCase);\n'
     '            foreach (var a in folders) lstAdd.Items.Add(a, !off.Contains(a));\n'),
    # trysync applies it too, so the CLI test covers the real path
    ('            o.Add($"result: ok={r.Ok} need={r.Need} bytes={r.NeedBytes} cancelled={r.Cancelled} error={r.Error ?? "-"}");\n'
     '            File.WriteAllLines(report, o);\n'
     '            return r.Error == null ? 0 : 1;\n',
     '            o.Add($"result: ok={r.Ok} need={r.Need} bytes={r.NeedBytes} cancelled={r.Cancelled} error={r.Error ?? "-"}");\n'
     '            if (r.Error == null) o.Add("default-off: " + Game.ApplyDefaultOff(root) + " AddOns.txt file(s) changed");\n'
     '            File.WriteAllLines(report, o);\n'
     '            return r.Error == null ? 0 : 1;\n'),
])

edit(tests, [
    ('            Check("facts: file without lan_web_port keeps the last value", Facts.Apply(F(), "test") == null && Facts.LanWeb == 8080);',
     '            Check("facts: file without lan_web_port keeps the last value", Facts.Apply(F(), "test") == null && Facts.LanWeb == 8080);\n'
     '            // v1.5.2 ElvUI ships switched off, never overriding the player\'s choice\n'
     '            var gr = Path.Combine(Path.GetTempPath(), "kl-defoff-" + Guid.NewGuid().ToString("N").Substring(0, 8));\n'
     '            try\n'
     '            {\n'
     '                foreach (var a in new[] { "ElvUI", "ElvUI_OptionsUI", "Bagnon", "WeakAuras" }) Directory.CreateDirectory(Path.Combine(gr, "Interface", "AddOns", a));\n'
     '                string c1 = Path.Combine(gr, "WTF", "Account", "ACC", "Kriis", "One"), c2 = Path.Combine(gr, "WTF", "Account", "ACC", "Kriis", "Two");\n'
     '                Directory.CreateDirectory(c1); Directory.CreateDirectory(c2);\n'
     '                File.WriteAllText(Path.Combine(c1, "AddOns.txt"), "Bagnon: enabled\\r\\nElvUI: enabled\\r\\n");   // player opted in to ElvUI\n'
     '                Check("default-off: changes the files that need it", Game.ApplyDefaultOff(gr) == 2);\n'
     '                var l1 = Game.AddonLines(Path.Combine(c1, "AddOns.txt")); var l2 = Game.AddonLines(Path.Combine(c2, "AddOns.txt"));\n'
     '                Check("default-off: player\'s ElvUI opt-in kept", l1["ElvUI"] && !l1["ElvUI_OptionsUI"] && l1["Bagnon"]);\n'
     '                Check("default-off: new character gets ElvUI off, others untouched", !l2["ElvUI"] && !l2["ElvUI_OptionsUI"] && !l2.ContainsKey("Bagnon") && !l2.ContainsKey("WeakAuras"));\n'
     '                Check("default-off: second run changes nothing", Game.ApplyDefaultOff(gr) == 0);\n'
     '                var c3 = Path.Combine(gr, "WTF", "Account", "ACC", "Kriis", "Three"); Directory.CreateDirectory(c3);\n'
     '                var off3 = Game.DisabledAddons(Path.Combine(c3, "AddOns.txt"), Game.AddonFolders(gr));\n'
     '                Check("default-off: Add-ons tab shows ElvUI unticked before the file exists", off3.Contains("ElvUI") && off3.Contains("ElvUI_OptionsUI") && !off3.Contains("Bagnon"));\n'
     '            }\n'
     '            finally { try { Directory.Delete(gr, true); } catch { } }'),
])

edit(proj, [('<Version>1.5.1</Version>', '<Version>1.5.2</Version>'), ('<FileVersion>1.5.1.0</FileVersion>', '<FileVersion>1.5.2.0</FileVersion>')])
print("ok")
