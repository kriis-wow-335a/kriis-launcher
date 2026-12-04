"""apply_shot.py - launcher 1.6.0: --shot <folder> = non-interactive screen test (Chris 2026-12-03: "possible to test -
noninteractive?"). Opens the window off-screen with no server start-up (no sign-in, no self-update, no game sync), walks
every tab and account screen with test values typed by code (nothing is submitted), saves one PNG per screen at the real
display scaling, and checks every visible text for clipping (past its parent's right edge, or wrapped text taller than its
box). Writes report.txt; exit 0 = no clipping, 1 = clipping found."""
form = r"Y:\Dev\KriisLauncher\MainForm.cs"


def edit(path, pairs):
    s = open(path, encoding="utf-8").read()
    for a, b in pairs:
        assert s.count(a) == 1, (path, a[:80])
        s = s.replace(a, b)
    open(path, "w", encoding="utf-8", newline="\n").write(s)


edit(form, [
    # Main: the switch
    ('            Application.EnableVisualStyles();\n            Application.SetCompatibleTextRenderingDefault(false);\n',
     '            Application.EnableVisualStyles();\n            Application.SetCompatibleTextRenderingDefault(false);\n'
     '            // --shot <folder>: non-interactive screen test - PNG per screen + clipping check (no server start-up, nothing submitted)\n'
     '            if (args.Length >= 2 && args[0] == "--shot") return MainForm.Shots(args[1]);\n'),
    # constructor: no network start-up and no settings save in shot mode
    ('            Shown += async (s, e) =>\n            {\n                lblRealm.Text = "Finding the Kriis server...";',
     '            if (shotMode) return;\n'
     '            Shown += async (s, e) =>\n            {\n                lblRealm.Text = "Finding the Kriis server...";'),
    ('        string GamePath => txtPath.Text.Trim();\n',
     '        string GamePath => txtPath.Text.Trim();\n'
     '        bool shotMode;\n'
     '\n'
     '        // ---- --shot: non-interactive screen test ----\n'
     '        public static int Shots(string dir)\n'
     '        {\n'
     '            Directory.CreateDirectory(dir);\n'
     '            var o = new List<string> { "Kriis Launcher " + App.Version + " --shot " + DateTime.Now.ToString("s") };\n'
     '            int clipped = 0;\n'
     '            using (var f = new MainForm(new[] { "--shot" }))\n'
     '            {\n'
     '                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-30000, -30000); f.ShowInTaskbar = false;\n'
     '                f.Show(); Application.DoEvents();\n'
     '                o.Add($"window {f.Width}x{f.Height}, DPI scale {f.DeviceDpi / 96f:0.00}");\n'
     '                void Scene(string name, Action setup)\n'
     '                {\n'
     '                    setup(); Application.DoEvents(); System.Threading.Thread.Sleep(150); Application.DoEvents();\n'
     '                    using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(Path.Combine(dir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png); }\n'
     '                    var bad = new List<string>(); ClipCheck(f, bad);\n'
     '                    clipped += bad.Count;\n'
     '                    o.Add((bad.Count == 0 ? "OK   " : "CLIP ") + name + (bad.Count == 0 ? "" : ": " + string.Join(" | ", bad)));\n'
     '                }\n'
     '                Scene("1-install", () => f.Pick("Install game"));\n'
     '                Scene("2-configure", () => f.Pick("Configure"));\n'
     '                Scene("3-signin", () => { f.Pick("Account"); f.pnlIn.Visible = false; f.pnlOut.Visible = true; f.Pick("Sign in"); });\n'
     '                Scene("4-register-empty", () => { f.Pick("Register"); f.rUser.Text = f.rEmail.Text = f.rPass.Text = f.rPass2.Text = ""; });\n'
     '                Scene("5-register-typing", () => { f.rUser.Text = "testname"; f.rPass.Text = "frost9wyrm"; f.rPass2.Text = "frost9wyr"; });\n'
     '                Scene("6-register-ready", () => { f.rEmail.Text = "test@example.com"; f.rPass2.Text = "frost9wyrm"; });\n'
     '                o.Add("     Create account enabled when every rule passes: " + f.btnReg.Enabled);\n'
     '                if (!f.btnReg.Enabled) clipped++;\n'
     '                Scene("7-check-email", () => { f.lblCheckMsg.Text = "Account testname created - check your email to confirm it."; f.lblCheckHint.Text = Rules.VerifyHint; f.pnlCheck.Visible = true; f.pnlCheck.BringToFront(); });\n'
     '                Scene("8-reset", () => { f.pnlCheck.Visible = false; f.Pick("Reset password"); });\n'
     '                Scene("9-signed-in", () => { f.pnlOut.Visible = false; f.pnlIn.Visible = true; f.Pick("Characters"); });\n'
     '                Scene("10-change-password", () => f.Pick("Change password"));\n'
     '                Scene("11-addons", () => f.Pick("Add-ons"));\n'
     '                Scene("12-links", () => f.Pick("Links"));\n'
     '                foreach (var t in new[] { f.rPass, f.rPass2 }) t.Clear();\n'
     '                f.Hide();\n'
     '            }\n'
     '            o.Add(clipped == 0 ? "result: all screens fit" : "result: " + clipped + " problem(s)");\n'
     '            File.WriteAllLines(Path.Combine(dir, "report.txt"), o);\n'
     '            return clipped == 0 ? 0 : 1;\n'
     '        }\n'
     '\n'
     '        void Pick(string tabText)\n'
     '        {\n'
     '            TabPage Find(Control c) { foreach (Control k in c.Controls) { if (k is TabPage tp && tp.Text == tabText) return tp; var r = Find(k); if (r != null) return r; } return null; }\n'
     '            var page = Find(this) ?? throw new Exception("no tab " + tabText);\n'
     '            ((TabControl)page.Parent).SelectedTab = page;\n'
     '        }\n'
     '\n'
     '        // visible text past its parent\'s right edge, or wrapped text taller than its box\n'
     '        static void ClipCheck(Control root, List<string> bad)\n'
     '        {\n'
     '            foreach (Control c in root.Controls)\n'
     '            {\n'
     '                if (!c.Visible) continue;\n'
     '                if ((c is Label || c is CheckBox) && !string.IsNullOrEmpty(c.Text) && c.Parent != null)\n'
     '                {\n'
     '                    string id = "\\"" + (c.Text.Length > 40 ? c.Text.Substring(0, 40) + "..." : c.Text).Replace("\\n", " ") + "\\"";\n'
     '                    if (c.Right > c.Parent.ClientSize.Width + 1) bad.Add($"{id} ends at {c.Right}, parent is {c.Parent.ClientSize.Width} wide");\n'
     '                    else if (c is Label l && !l.AutoSize)\n'
     '                    {\n'
     '                        var need = TextRenderer.MeasureText(l.Text, l.Font, new Size(l.Width, int.MaxValue), TextFormatFlags.WordBreak);\n'
     '                        if (need.Height > l.Height + 2) bad.Add($"{id} needs {need.Height}px, box is {l.Height}");\n'
     '                    }\n'
     '                }\n'
     '                ClipCheck(c, bad);\n'
     '            }\n'
     '        }\n'),
    ('            FormClosing += (s, e) => { cts?.Cancel(); SaveSettings(); };\n',
     '            FormClosing += (s, e) => { cts?.Cancel(); if (!shotMode) SaveSettings(); };\n'),
])

# shotMode must be set before the early return; set it at the start of the constructor body
s = open(form, encoding="utf-8").read()
i = s.index("        public MainForm(string[] args)")
j = s.index("{", i) + 1
s = s[:j] + "\n            shotMode = args != null && args.Contains(\"--shot\");" + s[j:]
open(form, "w", encoding="utf-8", newline="\n").write(s)
print("ok")
