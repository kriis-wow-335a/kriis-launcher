// MainForm.cs - Kriis Launcher window. Tabs: Install game | Configure | Add-ons | Account | Links.
// Chris 2026-12-02: "add a tab after install game to configure with spots to check configuration in files, check connection and
// add link on the desktop. Add a tab after Addons for Account with stuff like register and login and information for the account(s)"
// and "add options in the installer to add the vulkan changes and other tweaks".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KriisLauncher
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            // --selftest <game folder> <report file>: check-only sync + config checks, no window, writes nothing in the game folder
            // except the hash cache (same as Check files). For testing and support.
            if (args.Length >= 3 && args[0] == "--selftest") return SelfTest(args[1], args[2]);
            // --trysync <folder> <report> <n>: real Install/Update into <folder>, stopped after n downloads (tests the download path)
            if (args.Length >= 4 && args[0] == "--trysync") return TrySync(args[1], args[2], int.Parse(args[3]));
            // --testopts <scratch folder> <report>: toggles the 4GB flag, DXVK on/off and writes Config.wtf - SCRATCH COPIES ONLY
            if (args.Length >= 3 && args[0] == "--testopts") return TestOpts(args[1], args[2]);
            // --test <report> [server]: account-rule unit tests + server security checks (sends only INVALID requests - never
            // creates an account). server = lan | public (default: whichever answers, LAN first)
            if (args.Length >= 2 && args[0] == "--test") { Tests.WithSignup = args.Contains("--with-signup"); return Tests.Run(args[1], args.Length >= 3 && !args[2].StartsWith("--") ? args[2] : null); }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            // --shot <folder>: non-interactive screen test - PNG per screen + clipping check (no server start-up, nothing submitted)
            if (args.Length >= 2 && args[0] == "--shot") return MainForm.Shots(args[1]);
            // --autologin-probe <game folder> <out folder>: starts the game, logs the glue screens, types a DUMMY password for the
            // non-existent account "kriisprobe" + Enter (expects a refusal), PNG of each step, closes the game, restores accountName
            if (args.Length >= 3 && args[0] == "--autologin-probe") return AutoLoginProbe(args[1], args[2]);
            Application.ThreadException += (s, e) => { App.Log("UI error: " + e.Exception); MessageBox.Show(e.Exception.Message, "Kriis Launcher"); };
            App.Log("=== Kriis Launcher " + App.Version + " started ===");
            Application.Run(new MainForm(args));
            return 0;
        }

        static int AutoLoginProbe(string root, string outDir)
        {
            Directory.CreateDirectory(outDir);
            var o = new List<string> { "autologin-probe " + App.Version + " " + DateTime.Now.ToString("s") + " " + root };
            var t0 = DateTime.Now; string T() => ((DateTime.Now - t0).TotalSeconds).ToString("0.0").PadLeft(5) + "s ";
            if (Process.GetProcessesByName("Wow").Length > 0) { o.Add("Wow.exe is already running - not touching it"); File.WriteAllLines(Path.Combine(outDir, "probe.txt"), o); return 3; }
            var cfg = Game.ReadConfig(root);
            string had = cfg.TryGetValue("accountName", out var a) ? a : "";
            Process p = null; int rc = 1;
            void Shot(string name, IntPtr w)
            {
                try
                {
                    var r = System.Windows.Forms.Screen.FromHandle(w).Bounds;
                    using var bmp = new Bitmap(r.Width, r.Height);
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(r.Location, Point.Empty, r.Size);
                    bmp.Save(Path.Combine(outDir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                    o.Add(T() + "shot " + name + ".png");
                }
                catch (Exception e) { o.Add(T() + "shot failed: " + e.Message); }
            }
            try
            {
                Game.WriteConfig(root, new Dictionary<string, string> { ["accountName"] = "kriisprobe" });
                p = Process.Start(new ProcessStartInfo(Path.Combine(root, "Wow.exe")) { WorkingDirectory = root, UseShellExecute = true });
                var w = AutoLogin.Window(p, 90000);
                o.Add(T() + "window " + (w == IntPtr.Zero ? "NONE" : "0x" + w.ToString("X")));
                if (w == IntPtr.Zero) return rc = 1;
                var s = AutoLogin.WaitScreen(p, "login", false, 90000, x => o.Add(T() + "screen: " + x));
                if (s != "login") { o.Add(T() + "login screen never seen"); Shot("1-no-login", w); return rc = 1; }
                Thread.Sleep(1200);
                Shot("1-login", w);
                AutoLogin.Type(w, "probe-not-a-password1");
                Thread.Sleep(500); Shot("2-typed", w);
                AutoLogin.Enter(w); o.Add(T() + "enter sent");
                var after = AutoLogin.WaitScreen(p, "login", true, 10000, x => o.Add(T() + "screen: " + x));
                Shot("3-after-enter", w);
                o.Add(T() + "after Enter: " + (after ?? "(unreadable)") + " (expected: still login, with a refusal message)");
                rc = after == "login" ? 0 : 2;
            }
            catch (Exception e) { o.Add("EXCEPTION " + e); rc = 2; }
            finally
            {
                try { if (p != null && !p.HasExited) { p.Kill(); p.WaitForExit(10000); o.Add(T() + "game closed"); } } catch (Exception e) { o.Add("kill: " + e.Message); }
                try { Game.WriteConfig(root, new Dictionary<string, string> { ["accountName"] = had }); o.Add("accountName restored to '" + had + "'"); } catch (Exception e) { o.Add("restore: " + e.Message); }
                File.WriteAllLines(Path.Combine(outDir, "probe.txt"), o);
            }
            return rc;
        }

        static int TrySync(string root, string report, int n)
        {
            var o = new List<string> { "trysync " + root + " n=" + n };
            var cts = new CancellationTokenSource(); int got = 0;
            var r = Sync.Run(root, true, false, (p, m) =>
            {
                if (m == null) return;
                if (m.StartsWith("Downloading") && ++got > n) cts.Cancel();
                if (!m.StartsWith("Checking")) o.Add($"{p,4}% {m}");
            }, cts.Token);
            o.Add($"result: ok={r.Ok} need={r.Need} bytes={r.NeedBytes} cancelled={r.Cancelled} error={r.Error ?? "-"}");
            if (r.Error == null) o.Add("default-off: " + Game.ApplyDefaultOff(root) + " AddOns.txt file(s) changed");
            File.WriteAllLines(report, o);
            return r.Error == null ? 0 : 1;
        }

        static int TestOpts(string root, string report)
        {
            var o = new List<string> { "testopts " + root };
            try
            {
                var exe = Path.Combine(root, "Wow.exe");
                o.Add("sha before " + Sync.NormSha(exe) + " laa=" + Game.IsLaa(root));
                Game.SetLaa(root, true); o.Add("after on: laa=" + Game.IsLaa(root) + " norm=" + Sync.NormSha(exe));
                Game.SetLaa(root, false); o.Add("after off: laa=" + Game.IsLaa(root));
                o.Add("dxvk from: " + Game.EnableDxvk(root, s => o.Add("  " + s)) + " present=" + Game.HasDxvk(root) + " size=" + new FileInfo(Path.Combine(root, "d3d9.dll")).Length);
                Game.DisableDxvk(root); o.Add("dxvk off: present=" + Game.HasDxvk(root));
                Game.WriteConfig(root, new Dictionary<string, string> { ["gxWindow"] = "1", ["maxFPS"] = "144" });
                Game.WriteConfig(root, new Dictionary<string, string> { ["maxFPS"] = "120" });
                o.Add("config: " + string.Join(" | ", File.ReadAllLines(Game.ConfigPath(root))));
                Directory.CreateDirectory(Path.Combine(root, "Data", "enUS")); Game.SetRealm(root);
                o.Add("realmlist: " + File.ReadAllText(Path.Combine(root, "Data", "enUS", "realmlist.wtf")).Trim());
                foreach (var a in Directory.GetDirectories(root, "archive", SearchOption.AllDirectories)) o.Add("archive " + a.Substring(root.Length) + ": " + string.Join(", ", Directory.GetFiles(a).Select(Path.GetFileName)));
                File.WriteAllLines(report, o); return 0;
            }
            catch (Exception e) { o.Add("EXCEPTION " + e); File.WriteAllLines(report, o); return 2; }
        }

        static int SelfTest(string root, string report)
        {
            var o = new List<string> { "Kriis Launcher " + App.Version + " selftest " + DateTime.Now.ToString("s"), "folder: " + root };
            o.Add("server: " + (App.ResolveServer() ?? "none reachable") + " (lan=" + App.IsLan + ", realm " + App.Realm + ")");
            try
            {
                o.Add("Wow.exe: " + (Game.ExeVersion(root) ?? "missing"));
                o.Add("4GB flag: " + Game.IsLaa(root));
                o.Add("DXVK: " + Game.HasDxvk(root));
                foreach (var d in Game.LocaleDirs(root)) o.Add("realmlist " + Path.GetFileName(d) + ": " + File.ReadAllText(Path.Combine(d, "realmlist.wtf")).Trim());
                var cfg = Game.ReadConfig(root);
                o.Add("Config.wtf: " + cfg.Count + " settings; realmList=" + (cfg.TryGetValue("realmList", out var rl) ? rl : "-"));
                o.Add("add-on folders: " + Game.AddonFolders(root).Count + "; accounts: " + string.Join(",", Game.Accounts(root)));
                o.Add($"tcp {App.RealmHost} login {App.LoginPort}/world {App.WorldPort}/web {App.WebPort}: " + Game.TcpOpen(App.RealmHost, App.LoginPort) + "/" + Game.TcpOpen(App.RealmHost, App.WorldPort) + "/" + Game.TcpOpen(App.RealmHost, App.WebPort));
                o.Add("realm: " + App.Json().Serialize(new Api().Public()));
                var r = Sync.Run(root, false, true, (p, m) => { if (m != null && !m.StartsWith("Checking")) o.Add("sync: " + m); }, CancellationToken.None);
                o.Add($"result: ok={r.Ok} need={r.Need} bytes={r.NeedBytes} error={r.Error ?? "-"}");
                File.WriteAllLines(report, o);
                return r.Error == null ? 0 : 1;
            }
            catch (Exception e) { o.Add("EXCEPTION: " + e); File.WriteAllLines(report, o); return 2; }
        }
    }

    class MainForm : Form
    {
        static readonly Color Ice = Color.FromArgb(45, 106, 147);
        static readonly Color Paper = Color.FromArgb(246, 243, 236);
        readonly Settings settings = Settings.Load();
        readonly Api api = new Api();
        CancellationTokenSource cts;

        // install tab
        Label lblRealm, lblStatus; TextBox txtPath, txtInvite; CheckBox chkHD, chkAuto, chkLogin; Label lblPlay; bool busy; Button btnSync, btnCheck, btnStop, btnPlay; ProgressBar bar;
        // configure tab
        ListView lvChecks; CheckBox chkLaa, chkVulkan; CheckedListBox tweaks; Label lblCfg;
        // add-ons tab
        ComboBox cbAcct, cbChar; CheckedListBox lstAdd; Label lblAdd;
        // account tab
        Label lblAcct; TextBox tUser, tPass, tOld, tNew, tNew2, rUser, rPass, rPass2; ListView lvChars; Button btnLogin, btnLogout;

        static readonly (string label, string[] kv)[] TweakList =
        {
            ("Windowed fullscreen (no flicker when you Alt-Tab)", new[] { "gxWindow", "1", "gxMaximize", "1" }),
            ("Frame rate cap 144, 30 when in the background", new[] { "maxFPS", "144", "maxFPSBk", "30" }),
            ("Maximum view distance", new[] { "farclip", "1277" }),
            ("Sharpest textures (16x anisotropic)", new[] { "textureFilteringMode", "5" }),
            ("Skip the intro movie", new[] { "movie", "0" }),
            ("Don't block out-of-date add-ons", new[] { "checkAddonVersion", "0" }),
            ("Skip the EULA / terms screens", new[] { "readEULA", "1", "readTOS", "1", "readTerminationWithoutNotice", "1" }),
            ("English (US) client and realm list", new[] { "locale", "enUS", "realmList", "{realm}" }),
        };

        public MainForm(string[] args = null)
        {
            shotMode = args != null && args.Contains("--shot");
            Text = "Kriis Launcher - WoW 3.3.5a";
            AutoScaleMode = AutoScaleMode.None;      // v1.3: scaled explicitly below (Dpi auto-scaling left controls at 96-dpi size)
            ClientSize = new Size(720, 560);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5F);
            BackColor = Paper;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var title = new Label { Text = "Kriis WoW", Font = new Font("Georgia", 20F, FontStyle.Bold), ForeColor = Ice, Location = new Point(16, 8), AutoSize = true };
            var sub = new Label { Text = "Wrath of the Lich King 3.3.5a  -  realm Kriis  -  launcher " + App.Version, Location = new Point(20, 48), AutoSize = true, ForeColor = Color.DimGray };
            var tabs = new TabControl { Location = new Point(12, 74), Size = new Size(696, 474), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
            Controls.AddRange(new Control[] { title, sub, tabs });

            var tInstall = new TabPage("Install game"); var tCfg = new TabPage("Configure"); var tAdd = new TabPage("Add-ons");
            var tAcct = new TabPage("Account"); var tLinks = new TabPage("Links");
            // v1.1.1 (Chris: "swap addons and account. Can't use addons until you have an account"): Account comes before Add-ons
            tabs.TabPages.AddRange(new[] { tInstall, tCfg, tAcct, tAdd, tLinks });
            // v1.3 (Chris: "fix the drag and expand launcher look"): anchors are measured from the parent's size when a control is
            // added - pages were still 200x100 then, so stretching misplaced everything. Give every page its real size first.
            SuspendLayout();
            foreach (TabPage tp in tabs.TabPages) tp.Size = new Size(688, 445);
            BuildInstall(tInstall); BuildConfigure(tCfg); BuildAddons(tAdd); BuildAccount(tAcct); BuildLinks(tLinks);
            ResumeLayout(true);
            // v1.3: text grows with Windows display scaling; make the controls grow with it (fixes cut-off button labels)
            float f;
            using (var g = CreateGraphics()) f = g.DpiX / 96f;
            if (Math.Abs(f - 1f) > 0.01f)
            {
                Scale(new SizeF(f, f));
                foreach (var lv in new[] { lvChecks, lvChars }) foreach (ColumnHeader c in lv.Columns) c.Width = (int)(c.Width * f);
                lstAdd.ColumnWidth = (int)(lstAdd.ColumnWidth * f);
            }
            MinimumSize = Size;
            int startTab = args == null ? -1 : Array.IndexOf(args, "--tab");
            if (startTab >= 0 && startTab + 1 < args.Length && int.TryParse(args[startTab + 1], out var ti) && ti >= 0 && ti < tabs.TabCount)
                Shown += (s, e) => tabs.SelectedIndex = ti;
            else if (File.Exists(Path.Combine(GamePath, "Wow.exe")))
                Shown += (s, e) => tabs.SelectedTab = tAcct;   // v1.7.1: game installed -> open where PLAY is
            tabs.SelectedIndexChanged += (s, e) =>
            {
                if (tabs.SelectedTab == tCfg) RunChecks();
                if (tabs.SelectedTab == tAdd) LoadAccounts();
            };
            if (shotMode) return;
            Shown += async (s, e) =>
            {
                lblRealm.Text = "Finding the Kriis server...";
                Facts.LoadCache();                                   // v1.5: last good facts.json first
                await Task.Run(() => App.ResolveServer());
                var freshFacts = await Task.Run(() => Facts.Refresh());
                if (freshFacts && !App.IsLan) await Task.Run(() => App.ResolveServer());   // the home host may have changed
                if (tabs.SelectedTab == tCfg) RunChecks();            // refresh the checks with the server facts
                await RefreshRealm(); UpdateMode();
                if (settings.saveLogin && settings.savedUser != "" && tPass.Text != "" && App.IsLan) await SignIn();
                if (await SelfUpdate()) return;          // v1.3: the launcher updates itself first...
                await AutoUpdateGame();                  // ...then the game files
            };
            FormClosing += (s, e) => { cts?.Cancel(); if (!shotMode) SaveSettings(); };
        }

        string GamePath => txtPath.Text.Trim();
        bool shotMode;

        // ---- --shot: non-interactive screen test ----
        public static int Shots(string dir)
        {
            Directory.CreateDirectory(dir);
            var o = new List<string> { "Kriis Launcher " + App.Version + " --shot " + DateTime.Now.ToString("s") };
            int clipped = 0;
            using (var f = new MainForm(new[] { "--shot" }))
            {
                f.StartPosition = FormStartPosition.Manual; f.Location = new Point(-30000, -30000); f.ShowInTaskbar = false;
                f.Show(); Application.DoEvents();
                using (var g = f.CreateGraphics()) o.Add($"window {f.Width}x{f.Height}, DPI scale {g.DpiX / 96f:0.00}");
                void Scene(string name, Action setup)
                {
                    setup(); Application.DoEvents(); System.Threading.Thread.Sleep(150); Application.DoEvents();
                    using (var b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(Path.Combine(dir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png); }
                    var bad = new List<string>(); ClipCheck(f, bad);
                    clipped += bad.Count;
                    o.Add((bad.Count == 0 ? "OK   " : "CLIP ") + name + (bad.Count == 0 ? "" : ": " + string.Join(" | ", bad)));
                }
                Scene("1-install", () => f.Pick("Install game"));
                Scene("2-configure", () => f.Pick("Configure"));
                Scene("3-signin", () => { f.Pick("Account"); f.pnlIn.Visible = false; f.pnlOut.Visible = true; f.Pick("Sign in"); });
                Scene("4-register-empty", () => { f.Pick("Register"); f.rUser.Text = f.rEmail.Text = f.rPass.Text = f.rPass2.Text = ""; });
                Scene("5-register-typing", () => { f.rUser.Text = "testname"; f.rPass.Text = "frost9wyrm"; f.rPass2.Text = "frost9wyr"; });
                Scene("6-register-ready", () => { f.rEmail.Text = "test@example.com"; f.rPass2.Text = "frost9wyrm"; });
                o.Add("     Create account enabled when every rule passes: " + f.btnReg.Enabled);
                if (!f.btnReg.Enabled) clipped++;
                Scene("7-check-email", () => { f.lblCheckMsg.Text = "Account testname created - check your email to confirm it."; f.lblCheckHint.Text = Rules.VerifyHint; f.pnlCheck.Visible = true; f.pnlCheck.BringToFront(); });
                Scene("8-reset", () => { f.pnlCheck.Visible = false; f.Pick("Reset password"); });
                Scene("9-signed-in", () => { f.pnlOut.Visible = false; f.pnlIn.Visible = true; f.Pick("Characters"); });
                Scene("10-change-password", () => f.Pick("Change password"));
                Scene("11-addons", () => f.Pick("Add-ons"));
                Scene("12-links", () => f.Pick("Links"));
                foreach (var t in new[] { f.rPass, f.rPass2 }) t.Clear();
                f.Hide();
            }
            o.Add(clipped == 0 ? "result: all screens fit" : "result: " + clipped + " problem(s)");
            File.WriteAllLines(Path.Combine(dir, "report.txt"), o);
            return clipped == 0 ? 0 : 1;
        }

        void Pick(string tabText)
        {
            TabPage Find(Control c) { foreach (Control k in c.Controls) { if (k is TabPage tp && tp.Text == tabText) return tp; var r = Find(k); if (r != null) return r; } return null; }
            var page = Find(this) ?? throw new Exception("no tab " + tabText);
            ((TabControl)page.Parent).SelectedTab = page;
        }

        // visible text past its parent's right edge, or wrapped text taller than its box
        static void ClipCheck(Control root, List<string> bad)
        {
            foreach (Control c in root.Controls)
            {
                if (!c.Visible) continue;
                if ((c is Label || c is CheckBox) && !string.IsNullOrEmpty(c.Text) && c.Parent != null)
                {
                    string id = "\"" + (c.Text.Length > 40 ? c.Text.Substring(0, 40) + "..." : c.Text).Replace("\n", " ") + "\"";
                    if (c.Right > c.Parent.ClientSize.Width + 1) bad.Add($"{id} ends at {c.Right}, parent is {c.Parent.ClientSize.Width} wide");
                    else if (c is Label l && !l.AutoSize)
                    {
                        var need = TextRenderer.MeasureText(l.Text, l.Font, new Size(l.Width, int.MaxValue), TextFormatFlags.WordBreak);
                        if (need.Height > l.Height + 2) bad.Add($"{id} needs {need.Height}px, box is {l.Height}");
                    }
                }
                ClipCheck(c, bad);
            }
        }
        void SaveSettings() { settings.path = GamePath; settings.hd = chkHD.Checked; settings.invite = txtInvite.Text.Trim(); App.Invite = settings.invite; settings.auto = chkAuto.Checked; settings.Save(); }
        static string TV(string v) => v == "{realm}" ? App.Realm : v;

        static Button Btn(string text, int x, int y, int w = 130, int h = 34) => new Button { Text = text, Location = new Point(x, y), Size = new Size(w, h) };
        static Label Lbl(string text, int x, int y, int w = 640, int h = 20) => new Label { Text = text, Location = new Point(x, y), Size = new Size(w, h) };

        // ================= Install game =================
        void BuildInstall(TabPage p)
        {
            lblRealm = Lbl("Realm: checking...", 14, 14, 650, 22);
            lblRealm.Font = new Font(Font, FontStyle.Bold);
            var lblPath = Lbl("Game folder", 14, 48, 200);
            txtPath = new TextBox { Location = new Point(14, 70), Size = new Size(540, 26), Text = settings.path, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            var btnBrowse = Btn("Browse...", 562, 68, 100, 30); btnBrowse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            chkHD = new CheckBox { Text = "Include the HD pack (better models, lighting; ~3 GB)", Location = new Point(14, 106), AutoSize = true, Checked = settings.hd };
            // v1.1: invite code - only needed outside the home network / Tailscale (game files ask for it there)
            var lblInv = Lbl("Invite code", 404, 108, 84); lblInv.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            txtInvite = new TextBox { Location = new Point(490, 104), Size = new Size(172, 26), Text = settings.invite, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            App.Invite = settings.invite;
            new ToolTip().SetToolTip(txtInvite, "Only needed when you're NOT on Chris's home network or Tailscale. Chris (or a GM) gives you one.");
            p.Controls.AddRange(new Control[] { lblInv, txtInvite });
            btnSync = Btn("Install / Update", 14, 142, 150, 40);
            btnCheck = Btn("Check files", 172, 142, 120, 40);
            btnStop = Btn("Stop", 300, 142, 80, 40); btnStop.Enabled = false;
            btnPlay = new Button { Text = "PLAY", Location = new Point(530, 362), Size = new Size(150, 52), BackColor = Ice, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 13F, FontStyle.Bold), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
            bar = new ProgressBar { Location = new Point(14, 200), Size = new Size(648, 20), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            lblStatus = Lbl("Press Check files to see what is needed, or Install / Update to get the game (about 20 GB the first time).", 14, 228, 648, 44);
            lblStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            chkAuto = new CheckBox { Text = "Keep the launcher and the game up to date automatically", Location = new Point(14, 276), AutoSize = true, Checked = settings.auto };
            p.Controls.Add(chkAuto);
            // v1.7: auto-login on PLAY with the saved sign-in
            // v1.7.1 (Chris: "Move the play button to the Account tab to be more consistent"): PLAY, the auto-login box and the
            // play status live on the Account tab; they are created here because SetBusy/Play use them from the start
            chkLogin = new CheckBox { Text = "Log me in when I press PLAY", Location = new Point(210, 368), AutoSize = true, Checked = settings.autoLogin, Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
            new ToolTip().SetToolTip(chkLogin, "Uses the sign-in saved with 'Save my sign-in' (encrypted, this PC only).");
            chkLogin.CheckedChanged += (s, e) => { settings.autoLogin = chkLogin.Checked; settings.Save(); };
            lblPlay = Lbl("", 10, 412, 510, 30); lblPlay.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            var playHint = Hint("PLAY is on the Account tab.", 402, 152, 260, 22); playHint.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            p.Controls.Add(playHint);
            var help = Lbl("Already have a 3.3.5a folder? Browse to it - only missing or changed files are downloaded. Nothing is ever deleted: a replaced file is kept in an 'archive' folder, and your WTF settings are left alone. Next: the Configure tab (realm, Vulkan, tweaks, desktop link) and the Account tab (register, sign in, PLAY).", 14, 306, 648, 80);
            help.ForeColor = Color.DimGray; help.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            p.Controls.AddRange(new Control[] { lblRealm, lblPath, txtPath, btnBrowse, chkHD, btnSync, btnCheck, btnStop, bar, lblStatus, help });

            btnBrowse.Click += (s, e) =>
            {
                using var d = new FolderBrowserDialog { Description = "Folder for the game (an existing 3.3.5a folder, or an empty one)", SelectedPath = GamePath };
                if (d.ShowDialog(this) == DialogResult.OK) { txtPath.Text = d.SelectedPath; SaveSettings(); }
            };
            btnSync.Click += async (s, e) => await RunSync(false);
            btnCheck.Click += async (s, e) => await RunSync(true);
            btnStop.Click += (s, e) => { cts?.Cancel(); lblStatus.Text = "Stopping after the current file..."; };
            btnPlay.Click += async (s, e) => await Play();
        }

        async Task<SyncResult> RunSync(bool checkOnly)
        {
            if (GamePath == "") { lblStatus.Text = "Pick a game folder first."; return null; }
            if (busy) return null;
            if (!checkOnly && GameRunning()) { lblStatus.Text = "Close the game first - files can't be updated while it is running."; return null; }
            SaveSettings();
            cts = new CancellationTokenSource();
            SetBusy(true);
            string root = GamePath; bool noHD = !chkHD.Checked; var token = cts.Token;
            var r = await Task.Run(() => Sync.Run(root, noHD, checkOnly, (pct, msg) => BeginInvoke((Action)(() =>
            {
                if (pct >= 0) bar.Value = Math.Max(0, Math.Min(100, pct));
                if (msg != null) lblStatus.Text = lblPlay.Text = msg;
            })), token));
            SetBusy(false);
            if (r.Error == null && !checkOnly && !r.Cancelled) { try { Game.SetRealm(root); } catch { } }
            if (r.Error == null && !checkOnly) { try { Game.ApplyDefaultOff(root); } catch (Exception ex) { App.Log("default-off: " + ex.Message); } }
            return r;
        }

        static bool GameRunning() => Process.GetProcessesByName("Wow").Length > 0;

        // v1.3: like normal launchers - update on start when the game is installed (never a 20 GB first install unasked)
        async Task AutoUpdateGame()
        {
            if (!chkAuto.Checked || !File.Exists(Path.Combine(GamePath, "Wow.exe")) || GameRunning()) return;
            lblStatus.Text = "Checking the game files...";
            await RunSync(false);
        }

        async Task<bool> SelfUpdate()
        {
            if (!chkAuto.Checked) return false;
            lblStatus.Text = "Checking for a launcher update...";
            var u = await Task.Run(() => Updater.Latest());
            if (!Updater.IsNewer(u)) { lblStatus.Text = "Launcher is up to date (" + App.Version + ")."; return false; }
            lblStatus.Text = $"Updating the launcher to {u.Ver} (from {u.From})...";
            SetBusy(true);
            var err = await Task.Run(() => Updater.Apply(u));
            if (err == null) { Close(); return true; }
            SetBusy(false);
            lblStatus.Text = "Launcher update skipped: " + err;
            return false;
        }

        void SetBusy(bool b) { busy = b; btnSync.Enabled = btnCheck.Enabled = btnPlay.Enabled = !b; btnStop.Enabled = b; txtPath.Enabled = !b; }

        async Task Play()
        {
            var exe = Path.Combine(GamePath, "Wow.exe");
            if (!File.Exists(exe)) { MessageBox.Show(this, "Wow.exe is not in that folder yet - press Install / Update first.", "Kriis Launcher"); return; }
            // v1.3: update what is needed before playing (fast when nothing changed - the hash cache skips unchanged files)
            if (chkAuto.Checked && !GameRunning())
            {
                var r = await RunSync(false);
                if (r != null && r.Cancelled) return;
                if (r != null && r.Error != null && r.Error.Contains("invite")) return;   // outside without a valid invite
            }
            try { Game.SetRealm(GamePath); } catch (Exception ex) { App.Log("realm set failed: " + ex.Message); }
            try { Game.ApplyDefaultOff(GamePath); } catch (Exception ex) { App.Log("default-off: " + ex.Message); }
            SaveSettings();
            // v1.7: auto-login - only with a saved sign-in, and never into a game that was already running
            bool already = GameRunning();
            string user = settings.saveLogin ? settings.savedUser : "";
            bool auto = chkLogin.Checked && !already && user != "" && settings.savedPass != "";
            if (auto)
                try { var c = Game.ReadConfig(GamePath); if (!c.TryGetValue("accountName", out var an) || !an.Equals(user, StringComparison.OrdinalIgnoreCase)) Game.WriteConfig(GamePath, new Dictionary<string, string> { ["accountName"] = user }); }
                catch (Exception ex) { App.Log("accountName: " + ex.Message); auto = false; }
            var proc = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = GamePath, UseShellExecute = true });
            App.Log("PLAY " + exe + (auto ? " (auto-login " + user + ")" : ""));
            if (!auto || proc == null)
            {
                lblStatus.Text = lblPlay.Text = already ? "The game is already open - switch to it (auto-login only runs when PLAY starts the game)."
                    : "Starting the game... log in with your Kriis account name (not an email address)."
                    + (chkLogin.Checked && user == "" ? " Tip: sign in with 'Save my sign-in' ticked and PLAY logs you in next time." : "");
                return;
            }
            lblStatus.Text = lblPlay.Text = "Starting the game - logging you in as " + user + "...";
            string blob = settings.savedPass;
            var msg = await Task.Run(() =>
            {
                var pw = Secret.Unprotect(blob);
                if (pw == "") return "Could not read the saved password - log in yourself, then sign in again on the Account tab.";
                return AutoLogin.Run(proc, pw, m => BeginInvoke((Action)(() => lblStatus.Text = lblPlay.Text = m)));
            });
            lblStatus.Text = lblPlay.Text = msg;
            App.Log("auto-login: " + msg);
        }

        async Task RefreshRealm()
        {
            lblRealm.Text = "Realm Kriis: checking...";
            try
            {
                var d = await Task.Run(() => api.Public());
                lblRealm.Text = App.Str(d, "running") == "running"
                    ? $"Realm Kriis: ONLINE - {App.Num(d, "players_online")} players, {App.Num(d, "bots_online")} bots in the world"
                    : "Realm Kriis: not running right now";
                lblRealm.ForeColor = App.Str(d, "running") == "running" ? Color.ForestGreen : Color.DarkGoldenrod;
            }
            catch { lblRealm.Text = "Realm Kriis: can't reach the server (home network or Tailscale needed)"; lblRealm.ForeColor = Color.Firebrick; }
        }

        // ================= Configure =================
        void BuildConfigure(TabPage p)
        {
            lvChecks = new ListView { Location = new Point(10, 10), Size = new Size(668, 190), View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
            lvChecks.Columns.Add("Check", 170); lvChecks.Columns.Add("Status", 70); lvChecks.Columns.Add("Details", 420);
            var btnRun = Btn("Check again", 10, 206, 100, 30);
            var btnRealm = Btn("Fix realm list", 116, 206, 110, 30);
            var btnConn = Btn("Check connection", 232, 206, 130, 30);
            // v1.0.1: Chris - "desktop" and "launcher" buttons didn't say what they do
            var btnLnk = Btn("Game icon on desktop", 368, 206, 152, 30);
            var btnLnkL = Btn("Launcher icon on desktop", 526, 206, 152, 30);
            var tip = new ToolTip();
            tip.SetToolTip(btnLnk, "Puts a 'WoW 3.3.5a (Kriis)' icon on your desktop that starts the game directly (skips this launcher).");
            tip.SetToolTip(btnLnkL, "Puts a 'Kriis Launcher' icon on your desktop that opens this launcher.");
            tip.SetToolTip(btnRealm, "Points the game at the Kriis realm (192.168.8.109) in realmlist.wtf.");
            tip.SetToolTip(btnConn, "Tests the login, world and web servers from this PC.");

            var gOpt = new GroupBox { Text = "Options", Location = new Point(10, 242), Size = new Size(250, 196), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
            var row = new FlowLayoutPanel { Location = new Point(10, 204), Size = new Size(668, 36), WrapContents = false, AutoScroll = false,
                                            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            foreach (var bb in new[] { btnRun, btnRealm, btnConn, btnLnk, btnLnkL })
            {
                bb.AutoSize = true; bb.AutoSizeMode = AutoSizeMode.GrowAndShrink; bb.Padding = new Padding(6, 2, 6, 2); bb.Margin = new Padding(0, 0, 6, 0);
                row.Controls.Add(bb);
            }
            chkLaa = new CheckBox { Text = "4 GB memory patch (for the HD pack)", Location = new Point(12, 26), AutoSize = true };
            chkVulkan = new CheckBox { Text = "Vulkan renderer (DXVK)", Location = new Point(12, 60), AutoSize = true };
            var btnOpt = Btn("Apply options", 12, 112, 120, 30);
            var optHelp = new Label { Text = "Old files are kept in archive\\.", Location = new Point(12, 150), Size = new Size(230, 36), ForeColor = Color.DimGray };
            gOpt.Controls.AddRange(new Control[] { chkLaa, chkVulkan, btnOpt, optHelp });

            var gTw = new GroupBox { Text = "Game settings (WTF\\Config.wtf)", Location = new Point(268, 242), Size = new Size(410, 196), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            tweaks = new CheckedListBox { Location = new Point(10, 20), Size = new Size(390, 136), CheckOnClick = true, BorderStyle = BorderStyle.None, BackColor = Paper, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
            foreach (var t in TweakList) tweaks.Items.Add(t.label);
            var btnTw = Btn("Apply settings", 10, 158, 120, 30);
            lblCfg = new Label { Location = new Point(136, 164), Size = new Size(264, 24), ForeColor = Color.DimGray };
            gTw.Controls.AddRange(new Control[] { tweaks, btnTw, lblCfg });
            p.Controls.AddRange(new Control[] { lvChecks, row, gOpt, gTw });

            btnRun.Click += (s, e) => RunChecks();
            btnRealm.Click += (s, e) => Guard(() => { Game.SetRealm(GamePath); RunChecks(); });
            btnConn.Click += async (s, e) => await CheckConnection();
            btnLnk.Click += (s, e) => Guard(() =>
            {
                var exe = Path.Combine(GamePath, "Wow.exe");
                if (!File.Exists(exe)) throw new Exception("install the game first");
                var l = Game.MakeShortcut("WoW 3.3.5a (Kriis)", exe, GamePath, "", "World of Warcraft 3.3.5a - realm Kriis");
                lblCfg.Text = "Game icon added to the desktop: " + Path.GetFileNameWithoutExtension(l); RunChecks();
            });
            btnLnkL.Click += (s, e) => Guard(() =>
            {
                var l = Game.MakeShortcut("Kriis Launcher", Application.ExecutablePath, Path.GetDirectoryName(Application.ExecutablePath), "", "Kriis Launcher - install, configure and play WoW 3.3.5a");
                lblCfg.Text = "Launcher icon added to the desktop: " + Path.GetFileNameWithoutExtension(l);
            });
            btnOpt.Click += async (s, e) => await ApplyOptions();
            btnTw.Click += (s, e) => Guard(() =>
            {
                var set = new Dictionary<string, string>();
                for (int i = 0; i < tweaks.Items.Count; i++)
                    if (tweaks.GetItemChecked(i)) { var kv = TweakList[i].kv; for (int k = 0; k < kv.Length; k += 2) set[kv[k]] = TV(kv[k + 1]); }
                if (set.Count == 0) throw new Exception("tick at least one setting");
                Game.WriteConfig(GamePath, set);
                lblCfg.Text = $"Saved {set.Count} settings (backup in WTF\\archive).";
                App.Log("Config.wtf: " + string.Join(", ", set.Keys));
                RunChecks();
            });
        }

        void Guard(Action a)
        {
            try { a(); }
            catch (Exception ex) { App.Log("error: " + ex); MessageBox.Show(this, ex.Message, "Kriis Launcher"); }
        }

        void AddCheck(string name, bool? ok, string detail)
        {
            var it = new ListViewItem(new[] { name, ok == true ? "OK" : ok == false ? "FIX" : "-", detail });
            it.ForeColor = ok == true ? Color.ForestGreen : ok == false ? Color.Firebrick : Color.DimGray;
            lvChecks.Items.Add(it);
        }

        void RunChecks()
        {
            lvChecks.Items.Clear();
            var root = GamePath;
            var ver = Game.ExeVersion(root);
            AddCheck("Server facts", Facts.Source == "server" ? true : (bool?)null, "from " + Facts.Source + " - realm " + App.Realm + ", login " + App.LoginPort + ", world " + App.WorldPort);
            AddCheck("Game", ver == "3.3.5.12340", ver == null ? "no Wow.exe in " + root : "Wow.exe " + ver + (ver == "3.3.5.12340" ? " (3.3.5a)" : " - not 3.3.5a 12340"));
            if (ver == null) { chkLaa.Checked = chkVulkan.Checked = false; return; }
            var locs = Game.LocaleDirs(root).ToList();
            if (locs.Count == 0) AddCheck("Realm list", false, "no Data\\<locale> folder");
            foreach (var d in locs)
            {
                var rl = Path.Combine(d, "realmlist.wtf");
                var txt = File.Exists(rl) ? File.ReadAllText(rl).Trim() : "(missing)";
                AddCheck("Realm list " + Path.GetFileName(d), txt.Equals(Game.RealmLine, StringComparison.OrdinalIgnoreCase), txt + (txt.Equals(Game.RealmLine, StringComparison.OrdinalIgnoreCase) ? "" : "  (should be: " + Game.RealmLine + ")"));
            }
            var laa = Game.IsLaa(root);
            chkLaa.Checked = laa == true;
            AddCheck("4 GB patch", laa == true, laa == true ? "on - the game can use 4 GB of memory" : "off - the HD pack can run out of memory");
            chkVulkan.Checked = Game.HasDxvk(root);
            AddCheck("Vulkan (DXVK)", null, chkVulkan.Checked ? "on (d3d9.dll in the game folder)" : "off - plain Direct3D 9");
            var cfg = Game.ReadConfig(root);
            AddCheck("Config.wtf", File.Exists(Game.ConfigPath(root)) ? true : (bool?)null, File.Exists(Game.ConfigPath(root)) ? cfg.Count + " settings" : "not made yet (the game makes it on first start)");
            string realmCfg = cfg.TryGetValue("realmList", out var rv) ? rv : "";
            if (realmCfg != "") AddCheck("  realmList", realmCfg == App.Realm, realmCfg);
            for (int i = 0; i < TweakList.Length; i++)
            {
                var kv = TweakList[i].kv; bool all = true;
                for (int k = 0; k < kv.Length; k += 2) if (!cfg.TryGetValue(kv[k], out var v) || v != TV(kv[k + 1])) all = false;
                tweaks.SetItemChecked(i, all);
            }
            var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "WoW 3.3.5a (Kriis).lnk");
            AddCheck("Game icon on desktop", File.Exists(lnk) ? true : (bool?)null, File.Exists(lnk) ? "'WoW 3.3.5a (Kriis)' is on the desktop (starts the game)" : "none - use 'Game icon on desktop' below");
            var lnkL = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Kriis Launcher.lnk");
            AddCheck("Launcher icon on desktop", File.Exists(lnkL) ? true : (bool?)null, File.Exists(lnkL) ? "'Kriis Launcher' is on the desktop (opens this launcher)" : "none - use 'Launcher icon on desktop' below");
        }

        async Task CheckConnection()
        {
            lblCfg.Text = "Checking the connection...";
            var results = await Task.Run(() => new[]
            {
                ("Login server " + App.LoginPort, Game.TcpOpen(App.RealmHost, App.LoginPort)),
                ("World server " + App.WorldPort, Game.TcpOpen(App.RealmHost, App.WorldPort)),
                ("Web server " + App.WebPort, Game.TcpOpen(App.RealmHost, App.WebPort)),
            });
            foreach (var (n, ok) in results) AddCheck(n, ok, ok ? "reachable at " + App.RealmHost : "no answer - on the home network or Tailscale?");
            await RefreshRealm();
            AddCheck("Realm status", lblRealm.ForeColor == Color.ForestGreen, lblRealm.Text.Replace("Realm Kriis: ", ""));
            lblCfg.Text = results.All(r => r.Item2) ? "Connection OK." : "Some checks failed - see the list.";
        }

        async Task ApplyOptions()
        {
            var root = GamePath; bool laa = chkLaa.Checked, vk = chkVulkan.Checked;
            lblCfg.Text = "Applying...";
            try
            {
                var msg = await Task.Run(() =>
                {
                    var m = new List<string>();
                    if (Game.ExeVersion(root) == null) throw new Exception("install the game first");
                    if (Game.IsLaa(root) != laa) { Game.SetLaa(root, laa); m.Add("4 GB patch " + (laa ? "on" : "off")); }
                    if (Game.HasDxvk(root) != vk)
                    {
                        if (vk) m.Add("Vulkan on (from " + Game.EnableDxvk(root, s => BeginInvoke((Action)(() => lblCfg.Text = s))) + ")");
                        else { Game.DisableDxvk(root); m.Add("Vulkan off"); }
                    }
                    return m.Count == 0 ? "Nothing to change." : string.Join(", ", m) + ".";
                });
                lblCfg.Text = msg;
            }
            catch (Exception ex) { lblCfg.Text = "Problem: " + ex.Message; App.Log("options error: " + ex); }
            RunChecks();
        }

        // ================= Add-ons =================
        void BuildAddons(TabPage p)
        {
            lblAdd = Lbl("Pick an account and character, tick the add-ons you want, then Save. The game reads this per character.", 12, 10, 660, 38);
            lblAdd.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            p.Controls.Add(Lbl("Account", 12, 52, 60)); cbAcct = new ComboBox { Location = new Point(76, 49), Size = new Size(160, 26), DropDownStyle = ComboBoxStyle.DropDownList };
            p.Controls.Add(Lbl("Character", 250, 52, 70)); cbChar = new ComboBox { Location = new Point(324, 49), Size = new Size(260, 26), DropDownStyle = ComboBoxStyle.DropDownList };
            lstAdd = new CheckedListBox { Location = new Point(12, 84), Size = new Size(664, 300), CheckOnClick = true, MultiColumn = true, ColumnWidth = 220, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
            var bAll = Btn("All on", 12, 394, 90, 30); var bNone = Btn("All off", 108, 394, 90, 30); var bSave = Btn("Save", 576, 394, 100, 30);
            var bOpen = Btn("Open AddOns folder", 210, 394, 150, 30);
            foreach (var b in new[] { bAll, bNone, bSave, bOpen }) b.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            bSave.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            p.Controls.AddRange(new Control[] { lblAdd, cbAcct, cbChar, lstAdd, bAll, bNone, bSave, bOpen });
            cbAcct.SelectedIndexChanged += (s, e) => LoadChars();
            cbChar.SelectedIndexChanged += (s, e) => LoadAddonStates();
            bAll.Click += (s, e) => { for (int i = 0; i < lstAdd.Items.Count; i++) lstAdd.SetItemChecked(i, true); };
            bNone.Click += (s, e) => { for (int i = 0; i < lstAdd.Items.Count; i++) lstAdd.SetItemChecked(i, false); };
            bOpen.Click += (s, e) => Guard(() => Process.Start("explorer.exe", Path.Combine(GamePath, "Interface", "AddOns")));
            bSave.Click += (s, e) => Guard(SaveAddons);
        }

        void LoadAccounts()
        {
            cbAcct.Items.Clear(); cbChar.Items.Clear(); lstAdd.Items.Clear(); lstAdd.Enabled = true;
            var accts = Game.Accounts(GamePath);
            foreach (var a in accts) cbAcct.Items.Add(a);
            if (accts.Count == 0)
            {
                lblAdd.Text = "Add-ons are set per character. First get an account (Account tab), log in to the game once and make a character, then come back here. (Add-on folders found: " + Game.AddonFolders(GamePath).Count + ")";
                lstAdd.Enabled = false;
                foreach (var a in Game.AddonFolders(GamePath)) lstAdd.Items.Add(a, true);
                return;
            }
            cbAcct.SelectedIndex = 0;
        }

        void LoadChars()
        {
            cbChar.Items.Clear();
            if (cbAcct.SelectedItem == null) return;
            var chars = Game.Characters(GamePath, (string)cbAcct.SelectedItem);
            if (chars.Count > 1) cbChar.Items.Add("All characters");
            foreach (var c in chars) cbChar.Items.Add(c);
            if (cbChar.Items.Count > 0) cbChar.SelectedIndex = 0;
            else { lblAdd.Text = "This account has no characters yet - make one in the game first."; LoadAddonStates(); }
        }

        List<string> TargetChars()
        {
            if (cbAcct.SelectedItem == null || cbChar.SelectedItem == null) return new List<string>();
            var sel = (string)cbChar.SelectedItem;
            return sel == "All characters" ? Game.Characters(GamePath, (string)cbAcct.SelectedItem) : new List<string> { sel };
        }

        string AddonsTxt(string ch) => Path.Combine(GamePath, "WTF", "Account", (string)cbAcct.SelectedItem, ch, "AddOns.txt");

        void LoadAddonStates()
        {
            lstAdd.Items.Clear();
            var t = TargetChars();
            var folders = Game.AddonFolders(GamePath);
            var off = t.Count > 0 ? Game.DisabledAddons(AddonsTxt(t[0]), folders) : new HashSet<string>(folders.Where(Game.IsDefaultOff), StringComparer.OrdinalIgnoreCase);
            foreach (var a in folders) lstAdd.Items.Add(a, !off.Contains(a));
            if (t.Count > 0) lblAdd.Text = $"{lstAdd.Items.Count} add-ons. Ticked = on for {(t.Count > 1 ? "all " + t.Count + " characters" : t[0])}. Save, then (re)start the game.";
        }

        void SaveAddons()
        {
            var t = TargetChars();
            if (t.Count == 0) throw new Exception("log in to the game once and make a character first");
            var lines = new List<string>();
            for (int i = 0; i < lstAdd.Items.Count; i++) lines.Add(lstAdd.Items[i] + ": " + (lstAdd.GetItemChecked(i) ? "enabled" : "disabled"));
            foreach (var ch in t)
            {
                var f = AddonsTxt(ch);
                App.BackupCopy(f, "launcher");
                File.WriteAllLines(f, lines, System.Text.Encoding.ASCII);
            }
            lblAdd.Text = $"Saved for {t.Count} character(s). Takes effect the next time the game starts.";
            App.Log($"AddOns.txt saved for {t.Count} character(s) of {cbAcct.SelectedItem}");
        }

        // ================= Account =================
        // v1.0.2 (Chris: "sign in/register have in tabs. arrange so that you can't change password if you haven't registered and
        // the like"): signed out you only see the Sign in | Register tabs; signed in you only see your account (Characters |
        // Change password) and Sign out. Change password cannot be reached without a session.
        Panel pnlOut, pnlIn; TabControl acctOutTabs; TabPage tReset; TextBox rInvite, rEmail, xWho, xCode, xPass, xPass2;
        Label lblIn, lblReg, lblRule, lblReset, lblNameHint, lblEmailHint, lblRegSide, lblCheckMsg, lblCheckHint, lblResend;
        Panel pnlCheck; Button btnReg; LinkLabel lnkResendIn;

        static Label Hint(string text, int x, int y, int w = 600, int h = 40) => new Label { Text = text, Location = new Point(x, y), Size = new Size(w, h), ForeColor = Color.DimGray };

        void BuildAccount(TabPage p)
        {
            // ---- signed out: Sign in | Register ----
            pnlOut = new Panel { Dock = DockStyle.Fill, Size = new Size(688, 356) };
            acctOutTabs = new TabControl { Location = new Point(8, 8), Size = new Size(672, 344), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
            // v1.2 (Chris: "reasonable minimum password requirements and email/account name separation. create ability to send a
            // password reset"): Register asks for an email that is NOT the account name; a Reset password tab sends a code by email.
            var tIn = new TabPage("Sign in"); var tReg = new TabPage("Register"); tReset = new TabPage("Reset password");
            acctOutTabs.TabPages.AddRange(new[] { tIn, tReg, tReset });

            tIn.Controls.Add(Lbl("Account name", 20, 24, 110)); tUser = new TextBox { Location = new Point(140, 21), Size = new Size(240, 26) };
            tIn.Controls.Add(Lbl("Password", 20, 60, 110)); tPass = new TextBox { Location = new Point(140, 57), Size = new Size(240, 26), UseSystemPasswordChar = true };
            btnLogin = Btn("Sign in", 140, 96, 120, 34);
            var lnkForgot = new LinkLabel { Text = "Forgot your password?", Location = new Point(270, 104), AutoSize = true, LinkColor = Ice };
            lblIn = new Label { Location = new Point(20, 144), Size = new Size(620, 24), Font = new Font(Font, FontStyle.Bold) };
            var inHint = Hint("Use your ACCOUNT NAME (the one you log in to the game with), not your email address.\nNo account yet? Open the Register tab.", 20, 196, 620, 44);
            // v1.6: an unconfirmed sign-up gets 403 {verify:true} from /me/login - offer to resend the link
            lnkResendIn = new LinkLabel { Text = "Resend the confirmation email", Location = new Point(20, 170), AutoSize = true, LinkColor = Ice, Visible = false };
            lnkResendIn.LinkClicked += async (s, e) => { lblIn.Text = "Sending..."; lblIn.Text = await Resend(tUser.Text.Trim(), tPass.Text, null); };
            tIn.Controls.Add(lnkResendIn);
            chkSave = new CheckBox { Text = "Save my sign-in on this PC", Location = new Point(390, 59), AutoSize = true, Checked = settings.saveLogin };
            chkSave.CheckedChanged += (s, e) => { if (!chkSave.Checked) ForgetLogin("Saved sign-in removed from this PC."); else { settings.saveLogin = true; settings.Save(); } };
            if (settings.saveLogin && settings.savedUser != "") { tUser.Text = settings.savedUser; tPass.Text = Secret.Unprotect(settings.savedPass); }
            tIn.Controls.AddRange(new Control[] { tUser, tPass, btnLogin, lnkForgot, lblIn, inHint, chkSave });

            // v1.6 (Chris 2026-12-03, OKPC's /innovate: "make the account creation process consistent ... including the launcher"):
            // same fields, order, rules and wording as the site; rules from facts.json account_rules; a live checklist under Password;
            // Create stays disabled until every rule passes; afterwards a "Check your email" panel with Resend.
            tReg.Controls.Add(Lbl("Account name", 20, 20, 120)); rUser = new TextBox { Location = new Point(150, 17), Size = new Size(240, 26) };
            tReg.Controls.Add(Lbl("Email", 20, 52, 120)); rEmail = new TextBox { Location = new Point(150, 49), Size = new Size(240, 26) };
            tReg.Controls.Add(Lbl("Password", 20, 84, 120)); rPass = new TextBox { Location = new Point(150, 81), Size = new Size(240, 26), UseSystemPasswordChar = true };
            lblRule = new Label { Location = new Point(150, 110), Size = new Size(240, 120), ForeColor = Color.DimGray };
            tReg.Controls.Add(Lbl("Password again", 20, 235, 120)); rPass2 = new TextBox { Location = new Point(150, 232), Size = new Size(240, 26), UseSystemPasswordChar = true };
            tReg.Controls.Add(Lbl("Invite code", 20, 267, 120)); rInvite = new TextBox { Location = new Point(150, 264), Size = new Size(240, 26) };
            btnReg = Btn("Create account", 150, 298, 140, 34); btnReg.Enabled = false;
            lblReg = new Label { Location = new Point(298, 300), Size = new Size(360, 44), Font = new Font(Font, FontStyle.Bold) };
            lblNameHint = Hint("", 400, 20, 255, 22); lblEmailHint = Hint("", 400, 46, 255, 34);
            lblRegSide = Hint("", 400, 110, 255, 150);
            tReg.Controls.AddRange(new Control[] { rUser, rEmail, rPass, lblRule, rPass2, rInvite, btnReg, lblReg, lblNameHint, lblEmailHint, lblRegSide });
            EventHandler live = (s, e) => UpdateRegister();
            rUser.TextChanged += live; rEmail.TextChanged += live; rPass.TextChanged += live; rPass2.TextChanged += live;
            tReg.Enter += live;

            // after a successful sign-up: "Check your email" (the account stays disabled until the emailed link is opened)
            pnlCheck = new Panel { Dock = DockStyle.Fill, Visible = false, BackColor = SystemColors.Window };
            var chkTitle = new Label { Text = "Check your email", Location = new Point(20, 20), AutoSize = true, Font = new Font(Font.FontFamily, 13F, FontStyle.Bold), ForeColor = Ice };
            lblCheckMsg = new Label { Location = new Point(20, 58), Size = new Size(620, 64), Font = new Font(Font, FontStyle.Bold) };
            lblCheckHint = Hint("", 20, 126, 620, 60);
            var btnResend = Btn("Resend email", 20, 194, 130, 34);
            var btnBack = Btn("Back to sign in", 160, 194, 140, 34);
            lblResend = new Label { Location = new Point(20, 238), Size = new Size(620, 44) };
            pnlCheck.Controls.AddRange(new Control[] { chkTitle, lblCheckMsg, lblCheckHint, btnResend, btnBack, lblResend,
                Hint("Nothing arriving? Check spam, then press Resend. Wrong address? Go back and sign up again with the right one, or ask Chris.", 20, 290, 620, 40) });
            tReg.Controls.Add(pnlCheck); pnlCheck.BringToFront();
            btnResend.Click += async (s, e) => { lblResend.Text = "Sending..."; lblResend.Text = await Resend(rUser.Text.Trim(), rPass.Text, rEmail.Text.Trim()); };
            btnBack.Click += (s, e) =>
            {
                tUser.Text = rUser.Text.Trim(); rPass.Clear(); rPass2.Clear(); lblResend.Text = ""; pnlCheck.Visible = false;
                acctOutTabs.SelectedIndex = 0; lblIn.Text = "Open the link in the email, then sign in."; tPass.Focus();
            };

            // Reset password: step 1 = send a code to the account's email; step 2 = code + new password
            tReset.Controls.Add(Hint("Step 1 - we email a reset code to the address saved on your account.", 20, 14, 620, 22));
            tReset.Controls.Add(Lbl("Account or email", 20, 44, 125)); xWho = new TextBox { Location = new Point(150, 41), Size = new Size(240, 26) };
            var btnSend = Btn("Send reset code", 400, 39, 140, 30);
            tReset.Controls.Add(Hint("Step 2 - type the code from the email and your new password.", 20, 88, 620, 22));
            tReset.Controls.Add(Lbl("Code", 20, 118, 125)); xCode = new TextBox { Location = new Point(150, 115), Size = new Size(140, 26) };
            tReset.Controls.Add(Lbl("New password", 20, 150, 125)); xPass = new TextBox { Location = new Point(150, 147), Size = new Size(240, 26), UseSystemPasswordChar = true };
            tReset.Controls.Add(Lbl("New password again", 20, 182, 128)); xPass2 = new TextBox { Location = new Point(150, 179), Size = new Size(240, 26), UseSystemPasswordChar = true };
            var btnReset = Btn("Set new password", 150, 214, 150, 34);
            lblReset = new Label { Location = new Point(20, 258), Size = new Size(630, 40), Font = new Font(Font, FontStyle.Bold) };
            tReset.Controls.AddRange(new Control[] { xWho, btnSend, xCode, xPass, xPass2, btnReset, lblReset,
                Hint("No email on your account, or no code arriving? Ask Chris - a GM can reset it for you.", 20, 300, 620, 22) });
            pnlOut.Controls.Add(acctOutTabs);
            lnkForgot.LinkClicked += (s, e) => { xWho.Text = tUser.Text.Trim(); acctOutTabs.SelectedTab = tReset; };
            btnSend.Click += async (s, e) => await SendResetCode();
            btnReset.Click += async (s, e) => await ConfirmReset();
            AcceptButtonFor(xPass2, btnReset);

            // ---- signed in: account header, Characters | Change password, Sign out ----
            pnlIn = new Panel { Dock = DockStyle.Fill, Visible = false, Size = new Size(688, 356) };
            lblAcct = Lbl("", 12, 12, 450, 24); lblAcct.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; lblAcct.Font = new Font(Font.FontFamily, 11F, FontStyle.Bold); lblAcct.ForeColor = Ice;
            btnLogout = Btn("Sign out", 578, 8, 100, 30); btnLogout.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var btnRefresh = Btn("Refresh", 472, 8, 100, 30); btnRefresh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            var inTabs = new TabControl { Location = new Point(8, 44), Size = new Size(672, 304), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
            var tChars = new TabPage("Characters"); var tPw = new TabPage("Change password");
            inTabs.TabPages.AddRange(new[] { tChars, tPw });
            lvChars = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true };
            foreach (var (h, w) in new[] { ("Character", 150), ("Level", 60), ("Race / class", 190), ("Played", 80), ("Status", 150) }) lvChars.Columns.Add(h, w);
            tChars.Controls.Add(lvChars);

            tPw.Controls.Add(Lbl("Current password", 20, 24, 130)); tOld = new TextBox { Location = new Point(160, 21), Size = new Size(240, 26), UseSystemPasswordChar = true };
            tPw.Controls.Add(Lbl("New password", 20, 60, 130)); tNew = new TextBox { Location = new Point(160, 57), Size = new Size(240, 26), UseSystemPasswordChar = true };
            tPw.Controls.Add(Lbl("New password again", 20, 96, 135)); tNew2 = new TextBox { Location = new Point(160, 93), Size = new Size(240, 26), UseSystemPasswordChar = true };
            var btnPw = Btn("Change password", 160, 132, 150, 34);
            tPw.Controls.AddRange(new Control[] { tOld, tNew, tNew2, btnPw, Hint("Password: " + Rules.PasswordHint + ". Works in the game straight away.", 20, 180, 620, 44) });
            pnlIn.Controls.AddRange(new Control[] { lblAcct, btnRefresh, btnLogout, inTabs });

            var btnDash = Btn("Open the web dashboard", 10, 364, 190, 30); btnDash.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            var host = new Panel { Location = new Point(0, 0), Size = new Size(688, 356), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
            host.Controls.AddRange(new Control[] { pnlOut, pnlIn });
            p.Controls.AddRange(new Control[] { host, btnDash, chkLogin, btnPlay, lblPlay });

            AcceptButtonFor(tPass, btnLogin);
            AcceptButtonFor(rInvite, btnReg);
            AcceptButtonFor(tNew2, btnPw);
            btnLogin.Click += async (s, e) => await SignIn();
            btnLogout.Click += async (s, e) =>
            {
                try { await Task.Run(() => api.Call("/api/wow/me/logout")); } catch { }
                ShowSignedOut("Signed out.");
            };
            btnRefresh.Click += async (s, e) => { try { await LoadInfo(); } catch (Exception ex) { HandleSessionError(ex); } };
            btnReg.Click += async (s, e) => await Register();
            btnPw.Click += async (s, e) => await ChangePassword();
            btnDash.Click += (s, e) => Process.Start(App.Server + "/wow/");
        }

        CheckBox chkSave;

        void ShowSignedIn() { pnlOut.Visible = false; pnlIn.Visible = true; }

        // v1.4: honour "Save my sign-in": ticked = keep name + encrypted password (+ the game's own account-name box); unticked = keep nothing
        void RememberLogin(string user, string pw)
        {
            if (!chkSave.Checked) { ForgetLogin(null); return; }
            settings.saveLogin = true; settings.savedUser = user; settings.savedPass = Secret.Protect(pw); settings.Save();
            try { if (File.Exists(Path.Combine(GamePath, "Wow.exe"))) Game.WriteConfig(GamePath, new Dictionary<string, string> { ["accountName"] = user }); } catch (Exception ex) { App.Log("accountName: " + ex.Message); }
        }

        void ForgetLogin(string message)
        {
            bool had = settings.savedUser != "" || settings.savedPass != "";
            settings.saveLogin = false; settings.savedUser = ""; settings.savedPass = ""; settings.Save();
            try { if (had && File.Exists(Game.ConfigPath(GamePath))) Game.WriteConfig(GamePath, new Dictionary<string, string> { ["accountName"] = "" }); } catch { }
            if (message != null) lblIn.Text = message;
        }

        // v1.1: home network / Tailscale = everything; outside = public site: no sign-in there (Chris: no logins on the public site)
        void UpdateMode()
        {
            bool lan = App.IsLan;
            btnLogin.Enabled = lan; tUser.Enabled = lan; tPass.Enabled = lan;
            if (!lan) lblIn.Text = "Sign-in works on Chris's home network or Tailscale only. You can still Register (with an invite) and play.";
            else if (lblIn.Text.StartsWith("Sign-in works")) lblIn.Text = "";
            if (rInvite.Text == "") rInvite.Text = settings.invite;
            Text = "Kriis Launcher - WoW 3.3.5a" + (lan ? "" : "  (outside the home network: " + App.PublicServer.Replace("https://", "") + ")");
        }

        void ShowSignedOut(string why)
        {
            api.Session = ""; api.User = ""; api.Gm = -1;
            lvChars.Items.Clear(); tOld.Clear(); tNew.Clear(); tNew2.Clear();
            pnlIn.Visible = false; pnlOut.Visible = true;
            acctOutTabs.SelectedIndex = 0;
            lblIn.Text = why;
        }

        void HandleSessionError(Exception ex)
        {
            if (ex is ApiError ae && ae.Code == 401) ShowSignedOut("Your session ended - please sign in again.");
            else MessageBox.Show(this, ex.Message, "Kriis Launcher");
        }

        static void AcceptButtonFor(TextBox t, Button b) => t.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; b.PerformClick(); } };

        static readonly string[] GmNames = { "player", "moderator", "game master", "administrator" };

        async Task SignIn()
        {
            string u = tUser.Text.Trim(), pw = tPass.Text;
            if (u == "" || pw == "") { lblIn.Text = "Type your account name and password."; return; }
            lblIn.Text = "Signing in..."; btnLogin.Enabled = false; lnkResendIn.Visible = false;
            try
            {
                var j = await Task.Run(() => api.Call("/api/wow/me/login", new Dictionary<string, object> { ["user"] = u, ["pass"] = pw }));
                api.Session = App.Str(j, "session"); api.User = App.Str(j, "user"); api.Gm = (int)App.Num(j, "gm");
                if (api.Session == "") throw new Exception("the server did not start a session");
                RememberLogin(u, pw);
                if (!chkSave.Checked) tPass.Clear();
                lblIn.Text = "";
                ShowSignedIn();
                await LoadInfo();
                App.Log("signed in as " + api.User);
            }
            catch (ApiError ex) when (ex.Code == 403 && ex.Verify) { lblIn.Text = ex.Message; lnkResendIn.Visible = true; }
            catch (Exception ex) { lblIn.Text = "Sign-in failed: " + ex.Message; }
            finally { btnLogin.Enabled = true; }
        }

        async Task LoadInfo()
        {
            var d = await Task.Run(() => api.Call("/api/wow/me/info"));
            var gmName = api.Gm >= 0 && api.Gm < GmNames.Length ? GmNames[api.Gm] : "level " + api.Gm;
            lvChars.Items.Clear();
            foreach (var c in App.Arr(d, "characters"))
                lvChars.Items.Add(new ListViewItem(new[] { App.Str(c, "name"), App.Str(c, "level"), App.Str(c, "race") + " " + App.Str(c, "cls"), App.Str(c, "played_h") + " h", c.TryGetValue("online", out var o) && o is bool b && b ? "online" : "offline" }));
            var email = App.Str(d, "email");
            lblAcct.Text = $"Signed in as {api.User}  -  {gmName}  -  {lvChars.Items.Count} character(s)" + (lvChars.Items.Count == 0 ? " (make one in the game)" : "") +
                           (email != "" ? "  -  reset email " + email : "  -  no reset email on file");
        }

        // v1.6: rule text from facts.json; Create only when every rule passes and both passwords match
        void UpdateRegister()
        {
            lblNameHint.Text = Rules.NameHint;
            lblEmailHint.Text = "Only for the confirm link and password resets - never shown to players.";
            lblRegSide.Text = Rules.VerifyHint + "\n\nThe invite code comes from Chris (only needed outside the home network).";
            lblRule.Text = Policy.Live(rUser.Text.Trim(), rPass.Text, rPass2.Text);
            btnReg.Enabled = Policy.AllOk(rUser.Text.Trim(), rEmail.Text.Trim(), rPass.Text, rPass2.Text);
            if (lblReg.Text != "Creating...") lblReg.Text = rUser.Text.Trim() != "" && Policy.Name(rUser.Text.Trim()) != null ? Policy.Name(rUser.Text.Trim())
                : rEmail.Text.Trim() != "" && Policy.Email(rEmail.Text) != null ? Policy.Email(rEmail.Text) : "";
        }

        async Task Register()
        {
            // the server enforces the same rules (this only saves a round trip); the password is never logged or saved
            string u = rUser.Text.Trim(), em = rEmail.Text.Trim(), pw = rPass.Text, inv = rInvite.Text.Trim();
            var bad = Policy.Name(u) ?? Policy.Email(em) ?? Policy.Password(u, pw) ?? (pw != rPass2.Text ? "The two passwords don't match." : null);
            if (bad != null) { lblReg.Text = bad; return; }
            lblReg.Text = "Creating..."; btnReg.Enabled = false;
            try
            {
                var body = new Dictionary<string, object> { ["user"] = u, ["email"] = em, ["pass"] = pw };
                if (inv != "") body["invite"] = inv;
                var j = await Task.Run(() => api.Call("/api/wow/register", body));
                lblReg.Text = "";
                if (inv != "") { txtInvite.Text = inv; SaveSettings(); }   // v1.1: the same code unlocks game files from outside
                if (chkSave.Checked) RememberLogin(u, pw);   // v1.7: so PLAY can log a new player in (Sign in is home-network only)
                tUser.Text = u; tPass.Clear();
                App.Log("registered " + u + (j.TryGetValue("verify", out var v) && v is bool vb && vb ? " (waiting for email confirmation)" : ""));
                if (j.TryGetValue("verify", out var vv) && vv is bool need && need)
                {
                    // the password stays only in the (hidden) box so Resend can prove who is asking; Back clears it
                    lblCheckMsg.Text = App.Str(j, "msg") != "" ? App.Str(j, "msg") : "Account " + u + " created - check your email to confirm it.";
                    if (j.TryGetValue("sent", out var sv) && sv is bool sent && !sent) lblCheckMsg.Text += "\nThe email could not be sent just now - press Resend in a minute.";
                    lblCheckHint.Text = Rules.VerifyHint;
                    lblResend.Text = ""; pnlCheck.Visible = true; pnlCheck.BringToFront();
                }
                else
                {
                    rPass.Clear(); rPass2.Clear();
                    acctOutTabs.SelectedIndex = 0;
                    lblIn.Text = (App.Str(j, "msg") != "" ? App.Str(j, "msg") : "Account " + u + " created.") + " Sign in with your new password.";
                    tPass.Focus();
                }
            }
            // 404, or 401 from the admin catch-all (no public register route yet on the server) = sign-up not switched on
            catch (ApiError ex) when (ex.NotLive) { lblReg.Text = "Sign-up from the launcher isn't switched on yet - ask Chris to make your account."; }
            catch (ApiError ex) when (ex.Code == 429) { lblReg.Text = "Too many sign-ups from this address - try again in an hour."; }
            catch (Exception ex) { lblReg.Text = ex.Message; }
            finally { if (!pnlCheck.Visible) UpdateRegister(); }
        }

        // v1.6: POST /api/wow/register {resend:true,user,pass,email?} -> {msg}; returns the text to show
        async Task<string> Resend(string u, string pw, string em)
        {
            if (u == "" || pw == "") return "Type your account name and password first.";
            try
            {
                var body = new Dictionary<string, object> { ["resend"] = true, ["user"] = u, ["pass"] = pw };
                if (!string.IsNullOrEmpty(em)) body["email"] = em;
                var j = await Task.Run(() => api.Call("/api/wow/register", body));
                return App.Str(j, "msg") != "" ? App.Str(j, "msg") : "Sent - check your email (and spam).";
            }
            catch (ApiError ex) when (ex.Code == 429) { return "Resent too often - try again later."; }
            catch (Exception ex) { return "Couldn't resend: " + ex.Message; }
        }

        // ---- password reset (v1.2). The server answers step 1 the same way whether or not the account exists. ----
        async Task SendResetCode()
        {
            var who = xWho.Text.Trim();
            if (who.Length < 3) { lblReset.Text = "Type your account name or the email on your account."; return; }
            lblReset.Text = "Sending...";
            try
            {
                var j = await Task.Run(() => api.Call("/api/wow/reset/request", new Dictionary<string, object> { ["who"] = who }));
                lblReset.Text = App.Str(j, "msg") != "" ? App.Str(j, "msg") : "If that account has an email, a code is on its way (valid 30 minutes). Check spam too.";
                xCode.Focus();
            }
            catch (ApiError ex) when (ex.NotLive) { lblReset.Text = "Password reset isn't switched on yet - ask Chris."; }
            catch (Exception ex) { lblReset.Text = "Couldn't send: " + ex.Message; }
        }

        async Task ConfirmReset()
        {
            string who = xWho.Text.Trim(), code = xCode.Text.Trim(), pw = xPass.Text;
            if (who.Length < 3 || code == "") { lblReset.Text = "Fill in step 1 and the code from the email."; return; }
            // the account name may be unknown here (they may have typed the email) - the server re-checks "not containing the name"
            var bad = Policy.Password(who.Contains("@") ? null : who, pw) ?? (pw != xPass2.Text ? "The two passwords don't match." : null);
            if (bad != null) { lblReset.Text = bad; return; }
            lblReset.Text = "Setting the new password...";
            try
            {
                var j = await Task.Run(() => api.Call("/api/wow/reset/confirm", new Dictionary<string, object> { ["who"] = who, ["code"] = code, ["pass"] = pw }));
                xPass.Clear(); xPass2.Clear(); xCode.Clear();
                tUser.Text = App.Str(j, "user") != "" ? App.Str(j, "user") : (who.Contains("@") ? "" : who);
                acctOutTabs.SelectedIndex = 0;
                if (settings.saveLogin && settings.savedUser.Equals(tUser.Text, StringComparison.OrdinalIgnoreCase)) { settings.savedPass = ""; settings.Save(); tPass.Clear(); }
                lblIn.Text = "Password changed - sign in with the new one (it works in the game too).";
                tPass.Focus();
            }
            catch (ApiError ex) when (ex.NotLive) { lblReset.Text = "Password reset isn't switched on yet - ask Chris."; }
            catch (Exception ex) { lblReset.Text = "Couldn't reset: " + ex.Message; }
        }

        async Task ChangePassword()
        {
            if (api.Session == "") { ShowSignedOut("Sign in first."); return; }   // unreachable from the UI; belt and braces
            if (tOld.Text == "") { MessageBox.Show(this, "Type your current password.", "Change password"); return; }
            var bad = Policy.Password(api.User, tNew.Text) ?? (tNew.Text != tNew2.Text ? "The two new passwords don't match." : null);
            if (bad != null) { MessageBox.Show(this, bad, "Change password"); return; }
            string o = tOld.Text, n = tNew.Text;
            try
            {
                var j = await Task.Run(() => api.Call("/api/wow/me/password", new Dictionary<string, object> { ["old"] = o, ["new"] = n }));
                tOld.Clear(); tNew.Clear(); tNew2.Clear();
                if (settings.saveLogin && settings.savedUser.Equals(api.User, StringComparison.OrdinalIgnoreCase)) RememberLogin(api.User, n);
                MessageBox.Show(this, App.Str(j, "msg") != "" ? App.Str(j, "msg") : "Password changed.", "Change password");
            }
            catch (Exception ex) { HandleSessionError(ex is ApiError ae && ae.Code == 401 ? ex : new Exception("Couldn't change it: " + ex.Message)); }
        }

        // ================= Links =================
        void BuildLinks(TabPage p)
        {
            int y = 20;
            foreach (var (t, u) in new[]
            {
                ("Kriis WoW home - dashboard, characters, GM tools", App.Server + "/wow/"),
                ("Wiki - how everything works", App.Server + "/wow/wiki"),
                ("Game Servers (all our servers)", App.Server + "/"),
                ("Launcher logs folder", App.LogDir),
            })
            {
                var l = new LinkLabel { Text = t, Tag = u, Location = new Point(20, y), AutoSize = true, LinkColor = Ice };
                l.LinkClicked += (s, e) => Guard(() => Process.Start((string)((LinkLabel)s).Tag));
                p.Controls.Add(l); y += 34;
            }
            p.Controls.Add(Lbl("Kriis Launcher " + App.Version + " - .NET Framework 4.8 (built into Windows 10/11). Settings and logs: " + App.Dir, 20, y + 10, 640, 40));
        }
    }
}
