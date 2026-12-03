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
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => { App.Log("UI error: " + e.Exception); MessageBox.Show(e.Exception.Message, "Kriis Launcher"); };
            App.Log("=== Kriis Launcher " + App.Version + " started ===");
            Application.Run(new MainForm());
            return 0;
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
            try
            {
                o.Add("Wow.exe: " + (Game.ExeVersion(root) ?? "missing"));
                o.Add("4GB flag: " + Game.IsLaa(root));
                o.Add("DXVK: " + Game.HasDxvk(root));
                foreach (var d in Game.LocaleDirs(root)) o.Add("realmlist " + Path.GetFileName(d) + ": " + File.ReadAllText(Path.Combine(d, "realmlist.wtf")).Trim());
                var cfg = Game.ReadConfig(root);
                o.Add("Config.wtf: " + cfg.Count + " settings; realmList=" + (cfg.TryGetValue("realmList", out var rl) ? rl : "-"));
                o.Add("add-on folders: " + Game.AddonFolders(root).Count + "; accounts: " + string.Join(",", Game.Accounts(root)));
                o.Add("tcp 3724/8085/7393: " + Game.TcpOpen(App.Realm, 3724) + "/" + Game.TcpOpen(App.Realm, 8085) + "/" + Game.TcpOpen(App.Realm, 7393));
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
        Label lblRealm, lblStatus; TextBox txtPath; CheckBox chkHD; Button btnSync, btnCheck, btnStop, btnPlay; ProgressBar bar;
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
            ("English (US) client and realm list", new[] { "locale", "enUS", "realmList", App.Realm }),
        };

        public MainForm()
        {
            Text = "Kriis Launcher - WoW 3.3.5a";
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96F, 96F);
            ClientSize = new Size(720, 560);
            MinimumSize = new Size(736, 599);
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
            tabs.TabPages.AddRange(new[] { tInstall, tCfg, tAdd, tAcct, tLinks });
            BuildInstall(tInstall); BuildConfigure(tCfg); BuildAddons(tAdd); BuildAccount(tAcct); BuildLinks(tLinks);
            tabs.SelectedIndexChanged += (s, e) =>
            {
                if (tabs.SelectedTab == tCfg) RunChecks();
                if (tabs.SelectedTab == tAdd) LoadAccounts();
            };
            Shown += async (s, e) => await RefreshRealm();
            FormClosing += (s, e) => { cts?.Cancel(); SaveSettings(); };
        }

        string GamePath => txtPath.Text.Trim();
        void SaveSettings() { settings.path = GamePath; settings.hd = chkHD.Checked; settings.Save(); }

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
            chkHD = new CheckBox { Text = "Include the HD pack (better models and lighting, about 3 GB)", Location = new Point(14, 106), AutoSize = true, Checked = settings.hd };
            btnSync = Btn("Install / Update", 14, 142, 150, 40);
            btnCheck = Btn("Check files", 172, 142, 120, 40);
            btnStop = Btn("Stop", 300, 142, 80, 40); btnStop.Enabled = false;
            btnPlay = new Button { Text = "PLAY", Location = new Point(512, 136), Size = new Size(150, 52), BackColor = Ice, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 13F, FontStyle.Bold), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            bar = new ProgressBar { Location = new Point(14, 200), Size = new Size(648, 20), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            lblStatus = Lbl("Press Check files to see what is needed, or Install / Update to get the game (about 20 GB the first time).", 14, 228, 648, 44);
            lblStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            var help = Lbl("Already have a 3.3.5a folder? Browse to it - only missing or changed files are downloaded. Nothing is ever deleted: a replaced file is kept in an 'archive' folder, and your WTF settings are left alone. Next: the Configure tab (realm, Vulkan, tweaks, desktop link) and the Account tab (register, sign in).", 14, 290, 648, 80);
            help.ForeColor = Color.DimGray; help.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            p.Controls.AddRange(new Control[] { lblRealm, lblPath, txtPath, btnBrowse, chkHD, btnSync, btnCheck, btnStop, btnPlay, bar, lblStatus, help });

            btnBrowse.Click += (s, e) =>
            {
                using var d = new FolderBrowserDialog { Description = "Folder for the game (an existing 3.3.5a folder, or an empty one)", SelectedPath = GamePath };
                if (d.ShowDialog(this) == DialogResult.OK) { txtPath.Text = d.SelectedPath; SaveSettings(); }
            };
            btnSync.Click += (s, e) => StartSync(false);
            btnCheck.Click += (s, e) => StartSync(true);
            btnStop.Click += (s, e) => { cts?.Cancel(); lblStatus.Text = "Stopping after the current file..."; };
            btnPlay.Click += (s, e) => Play();
        }

        async void StartSync(bool checkOnly)
        {
            if (GamePath == "") { lblStatus.Text = "Pick a game folder first."; return; }
            SaveSettings();
            cts = new CancellationTokenSource();
            SetBusy(true);
            string root = GamePath; bool noHD = !chkHD.Checked; var token = cts.Token;
            var r = await Task.Run(() => Sync.Run(root, noHD, checkOnly, (pct, msg) => BeginInvoke((Action)(() =>
            {
                if (pct >= 0) bar.Value = Math.Max(0, Math.Min(100, pct));
                if (msg != null) lblStatus.Text = msg;
            })), token));
            SetBusy(false);
            if (r.Error == null && !checkOnly && !r.Cancelled) { try { Game.SetRealm(root); } catch { } }
        }

        void SetBusy(bool busy) { btnSync.Enabled = btnCheck.Enabled = btnPlay.Enabled = !busy; btnStop.Enabled = busy; txtPath.Enabled = !busy; }

        void Play()
        {
            var exe = Path.Combine(GamePath, "Wow.exe");
            if (!File.Exists(exe)) { MessageBox.Show(this, "Wow.exe is not in that folder yet - press Install / Update first.", "Kriis Launcher"); return; }
            try { Game.SetRealm(GamePath); } catch (Exception ex) { App.Log("realm set failed: " + ex.Message); }
            SaveSettings();
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = GamePath, UseShellExecute = true });
            lblStatus.Text = "Starting the game... log in with your Kriis account name (not an email address).";
            App.Log("PLAY " + exe);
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
            lvChecks = new ListView { Location = new Point(10, 10), Size = new Size(668, 190), View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            lvChecks.Columns.Add("Check", 170); lvChecks.Columns.Add("Status", 70); lvChecks.Columns.Add("Details", 420);
            var btnRun = Btn("Check again", 10, 206, 110, 30);
            var btnRealm = Btn("Fix realm list", 126, 206, 120, 30);
            var btnConn = Btn("Check connection", 252, 206, 140, 30);
            var btnLnk = Btn("Desktop shortcut", 398, 206, 140, 30);
            var btnLnkL = Btn("Launcher shortcut", 544, 206, 134, 30);

            var gOpt = new GroupBox { Text = "Options", Location = new Point(10, 242), Size = new Size(250, 196) };
            chkLaa = new CheckBox { Text = "4 GB memory patch for Wow.exe\n(needed with the HD pack)", Location = new Point(12, 22), Size = new Size(230, 40) };
            chkVulkan = new CheckBox { Text = "Vulkan renderer (DXVK)\nsmoother on modern GPUs", Location = new Point(12, 66), Size = new Size(230, 40) };
            var btnOpt = Btn("Apply options", 12, 112, 120, 30);
            var optHelp = new Label { Text = "Old files are kept in archive\\.", Location = new Point(12, 150), Size = new Size(230, 36), ForeColor = Color.DimGray };
            gOpt.Controls.AddRange(new Control[] { chkLaa, chkVulkan, btnOpt, optHelp });

            var gTw = new GroupBox { Text = "Game settings (WTF\\Config.wtf)", Location = new Point(268, 242), Size = new Size(410, 196), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            tweaks = new CheckedListBox { Location = new Point(10, 20), Size = new Size(390, 136), CheckOnClick = true, BorderStyle = BorderStyle.None, BackColor = Paper };
            foreach (var t in TweakList) tweaks.Items.Add(t.label);
            var btnTw = Btn("Apply settings", 10, 158, 120, 30);
            lblCfg = new Label { Location = new Point(136, 164), Size = new Size(264, 24), ForeColor = Color.DimGray };
            gTw.Controls.AddRange(new Control[] { tweaks, btnTw, lblCfg });
            p.Controls.AddRange(new Control[] { lvChecks, btnRun, btnRealm, btnConn, btnLnk, btnLnkL, gOpt, gTw });

            btnRun.Click += (s, e) => RunChecks();
            btnRealm.Click += (s, e) => Guard(() => { Game.SetRealm(GamePath); RunChecks(); });
            btnConn.Click += async (s, e) => await CheckConnection();
            btnLnk.Click += (s, e) => Guard(() =>
            {
                var exe = Path.Combine(GamePath, "Wow.exe");
                if (!File.Exists(exe)) throw new Exception("install the game first");
                var l = Game.MakeShortcut("WoW 3.3.5a (Kriis)", exe, GamePath, "", "World of Warcraft 3.3.5a - realm Kriis");
                lblCfg.Text = "Shortcut made: " + Path.GetFileName(l); RunChecks();
            });
            btnLnkL.Click += (s, e) => Guard(() =>
            {
                var l = Game.MakeShortcut("Kriis Launcher", Application.ExecutablePath, Path.GetDirectoryName(Application.ExecutablePath), "", "Kriis Launcher - install, configure and play WoW 3.3.5a");
                lblCfg.Text = "Shortcut made: " + Path.GetFileName(l);
            });
            btnOpt.Click += async (s, e) => await ApplyOptions();
            btnTw.Click += (s, e) => Guard(() =>
            {
                var set = new Dictionary<string, string>();
                for (int i = 0; i < tweaks.Items.Count; i++)
                    if (tweaks.GetItemChecked(i)) { var kv = TweakList[i].kv; for (int k = 0; k < kv.Length; k += 2) set[kv[k]] = kv[k + 1]; }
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
            AddCheck("Game", ver == "3.3.5.12340", ver == null ? "no Wow.exe in " + root : "Wow.exe " + ver + (ver == "3.3.5.12340" ? " (3.3.5a)" : " - not 3.3.5a 12340"));
            if (ver == null) { chkLaa.Checked = chkVulkan.Checked = false; return; }
            var locs = Game.LocaleDirs(root).ToList();
            if (locs.Count == 0) AddCheck("Realm list", false, "no Data\\<locale> folder");
            foreach (var d in locs)
            {
                var rl = Path.Combine(d, "realmlist.wtf");
                var txt = File.Exists(rl) ? File.ReadAllText(rl).Trim() : "(missing)";
                AddCheck("Realm list " + Path.GetFileName(d), txt.Equals(Game.RealmLine, StringComparison.OrdinalIgnoreCase), txt);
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
                for (int k = 0; k < kv.Length; k += 2) if (!cfg.TryGetValue(kv[k], out var v) || v != kv[k + 1]) all = false;
                tweaks.SetItemChecked(i, all);
            }
            var lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "WoW 3.3.5a (Kriis).lnk");
            AddCheck("Desktop shortcut", File.Exists(lnk) ? true : (bool?)null, File.Exists(lnk) ? "on the desktop" : "none (button below)");
        }

        async Task CheckConnection()
        {
            lblCfg.Text = "Checking the connection...";
            var results = await Task.Run(() => new[]
            {
                ("Login server 3724", Game.TcpOpen(App.Realm, 3724)),
                ("World server 8085", Game.TcpOpen(App.Realm, 8085)),
                ("Web server 7393", Game.TcpOpen(App.Realm, 7393)),
            });
            foreach (var (n, ok) in results) AddCheck(n, ok, ok ? "reachable at " + App.Realm : "no answer - on the home network or Tailscale?");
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
            cbAcct.Items.Clear(); cbChar.Items.Clear(); lstAdd.Items.Clear();
            var accts = Game.Accounts(GamePath);
            foreach (var a in accts) cbAcct.Items.Add(a);
            if (accts.Count == 0)
            {
                lblAdd.Text = "No characters yet: log in to the game once and make a character, then come back here. (Add-on folders found: " + Game.AddonFolders(GamePath).Count + ")";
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
            var off = t.Count > 0 ? Game.DisabledAddons(AddonsTxt(t[0])) : new HashSet<string>();
            foreach (var a in Game.AddonFolders(GamePath)) lstAdd.Items.Add(a, !off.Contains(a));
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
        void BuildAccount(TabPage p)
        {
            var gIn = new GroupBox { Text = "Sign in", Location = new Point(10, 8), Size = new Size(330, 132) };
            gIn.Controls.Add(Lbl("Account", 12, 28, 70)); tUser = new TextBox { Location = new Point(90, 25), Size = new Size(226, 26) };
            gIn.Controls.Add(Lbl("Password", 12, 62, 70)); tPass = new TextBox { Location = new Point(90, 59), Size = new Size(226, 26), UseSystemPasswordChar = true };
            btnLogin = Btn("Sign in", 90, 92, 100, 30); btnLogout = Btn("Sign out", 196, 92, 100, 30); btnLogout.Enabled = false;
            gIn.Controls.AddRange(new Control[] { tUser, tPass, btnLogin, btnLogout });

            var gReg = new GroupBox { Text = "New player? Register", Location = new Point(348, 8), Size = new Size(330, 132), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            gReg.Controls.Add(Lbl("Account", 12, 28, 70)); rUser = new TextBox { Location = new Point(90, 25), Size = new Size(226, 26) };
            gReg.Controls.Add(Lbl("Password", 12, 58, 70)); rPass = new TextBox { Location = new Point(90, 55), Size = new Size(108, 26), UseSystemPasswordChar = true };
            rPass2 = new TextBox { Location = new Point(208, 55), Size = new Size(108, 26), UseSystemPasswordChar = true };
            var btnReg = Btn("Register", 90, 92, 100, 30);
            gReg.Controls.AddRange(new Control[] { rUser, rPass, rPass2, btnReg });

            lblAcct = Lbl("Not signed in. Sign in to see your account and characters.", 12, 148, 664, 22);
            lblAcct.Font = new Font(Font, FontStyle.Bold);
            lvChars = new ListView { Location = new Point(10, 174), Size = new Size(668, 150), View = View.Details, FullRowSelect = true, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            foreach (var (h, w) in new[] { ("Character", 150), ("Level", 60), ("Race / class", 190), ("Played", 80), ("Status", 160) }) lvChars.Columns.Add(h, w);

            var gPw = new GroupBox { Text = "Change password", Location = new Point(10, 330), Size = new Size(668, 64), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            tOld = new TextBox { Location = new Point(12, 26), Size = new Size(150, 26), UseSystemPasswordChar = true };
            tNew = new TextBox { Location = new Point(170, 26), Size = new Size(150, 26), UseSystemPasswordChar = true };
            tNew2 = new TextBox { Location = new Point(328, 26), Size = new Size(150, 26), UseSystemPasswordChar = true };
            var btnPw = Btn("Change", 488, 24, 90, 30);
            var cue = Lbl("current  /  new  /  new again", 584, 30, 80, 30); cue.ForeColor = Color.DimGray; cue.Font = new Font(Font.FontFamily, 7.5F);
            gPw.Controls.AddRange(new Control[] { tOld, tNew, tNew2, btnPw, cue });
            var btnDash = Btn("Open the web dashboard", 10, 402, 190, 30);
            var note = Lbl("Passwords are sent to the Kriis server only and never saved on this PC.", 210, 409, 470, 22); note.ForeColor = Color.DimGray;
            p.Controls.AddRange(new Control[] { gIn, gReg, lblAcct, lvChars, gPw, btnDash, note });

            AcceptButtonFor(tPass, btnLogin);
            btnLogin.Click += async (s, e) => await SignIn();
            btnLogout.Click += async (s, e) =>
            {
                try { await Task.Run(() => api.Call("/api/wow/me/logout")); } catch { }
                api.Session = ""; api.User = ""; api.Gm = -1; lvChars.Items.Clear();
                lblAcct.Text = "Signed out."; btnLogout.Enabled = false; btnLogin.Enabled = true;
            };
            btnReg.Click += async (s, e) => await Register();
            btnPw.Click += async (s, e) => await ChangePassword();
            btnDash.Click += (s, e) => Process.Start(App.Server + "/wow/");
        }

        static void AcceptButtonFor(TextBox t, Button b) => t.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; b.PerformClick(); } };

        static readonly string[] GmNames = { "player", "moderator", "game master", "administrator" };

        async Task SignIn()
        {
            string u = tUser.Text.Trim(), pw = tPass.Text;
            if (u == "" || pw == "") { lblAcct.Text = "Type your account name and password."; return; }
            lblAcct.Text = "Signing in...";
            try
            {
                var j = await Task.Run(() => api.Call("/api/wow/me/login", new Dictionary<string, object> { ["user"] = u, ["pass"] = pw }));
                api.Session = App.Str(j, "session"); api.User = App.Str(j, "user"); api.Gm = (int)App.Num(j, "gm");
                tPass.Clear();
                btnLogout.Enabled = true;
                await LoadInfo();
                App.Log("signed in as " + api.User);
            }
            catch (Exception ex) { lblAcct.Text = "Sign-in failed: " + ex.Message; }
        }

        async Task LoadInfo()
        {
            var d = await Task.Run(() => api.Call("/api/wow/me/info"));
            var gmName = api.Gm >= 0 && api.Gm < GmNames.Length ? GmNames[api.Gm] : "level " + api.Gm;
            lvChars.Items.Clear();
            foreach (var c in App.Arr(d, "characters"))
                lvChars.Items.Add(new ListViewItem(new[] { App.Str(c, "name"), App.Str(c, "level"), App.Str(c, "race") + " " + App.Str(c, "cls"), App.Str(c, "played_h") + " h", c.TryGetValue("online", out var o) && o is bool b && b ? "online" : "offline" }));
            lblAcct.Text = $"Signed in as {api.User}  -  {gmName}  -  {lvChars.Items.Count} character(s)" + (lvChars.Items.Count == 0 ? " (make one in the game)" : "");
        }

        async Task Register()
        {
            string u = rUser.Text.Trim(), pw = rPass.Text;
            if (u.Length < 3 || pw.Length < 6) { MessageBox.Show(this, "Pick an account name (3+ letters) and a password (6+ characters).", "Register"); return; }
            if (pw != rPass2.Text) { MessageBox.Show(this, "The two passwords don't match.", "Register"); return; }
            try
            {
                var j = await Task.Run(() => api.Call("/api/wow/register", new Dictionary<string, object> { ["user"] = u, ["pass"] = pw }));
                rPass.Clear(); rPass2.Clear();
                MessageBox.Show(this, App.Str(j, "msg") != "" ? App.Str(j, "msg") : "Account " + u + " created. Sign in on the left, or log in to the game.", "Register");
                tUser.Text = u;
                App.Log("registered " + u);
            }
            catch (ApiError ex) when (ex.Code == 404)
            {
                MessageBox.Show(this, "Sign-up from the launcher isn't switched on yet. Ask Chris to make your account.", "Register");
            }
            catch (Exception ex) { MessageBox.Show(this, "Couldn't register: " + ex.Message, "Register"); }
        }

        async Task ChangePassword()
        {
            if (api.Session == "") { MessageBox.Show(this, "Sign in first.", "Change password"); return; }
            if (tNew.Text.Length < 6 || tNew.Text != tNew2.Text) { MessageBox.Show(this, "The new password needs 6+ characters and both copies must match.", "Change password"); return; }
            string o = tOld.Text, n = tNew.Text;
            try
            {
                var j = await Task.Run(() => api.Call("/api/wow/me/password", new Dictionary<string, object> { ["old"] = o, ["new"] = n }));
                tOld.Clear(); tNew.Clear(); tNew2.Clear();
                MessageBox.Show(this, App.Str(j, "msg") != "" ? App.Str(j, "msg") : "Password changed.", "Change password");
            }
            catch (Exception ex) { MessageBox.Show(this, "Couldn't change it: " + ex.Message, "Change password"); }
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
