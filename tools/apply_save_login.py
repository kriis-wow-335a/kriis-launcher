"""apply_save_login.py - launcher 1.4.0: "Save my sign-in" checkbox (Chris: "make sure the launcher has a 'save info' checkbox
for logins and respects the selection"). Ticked: account name + DPAPI-encrypted password (CurrentUser) in settings.json, auto
sign-in at home, and SET accountName in the game's Config.wtf. Unticked: nothing kept; unticking wipes what was saved."""
import re
core = r"Y:\Dev\KriisLauncher\Core.cs"
form = r"Y:\Dev\KriisLauncher\MainForm.cs"
proj = r"Y:\Dev\KriisLauncher\KriisLauncher.csproj"


def edit(path, pairs):
    s = open(path, encoding="utf-8").read()
    for a, b in pairs:
        assert s.count(a) == 1, (path, a[:70])
        s = s.replace(a, b)
    open(path, "w", encoding="utf-8", newline="\n").write(s)


edit(proj, [('    <Reference Include="System.Web.Extensions" />',
             '    <Reference Include="System.Web.Extensions" />\n    <Reference Include="System.Security" />')])

edit(core, [
    ('        public bool auto = true;     // v1.3: keep the launcher and game up to date automatically\n',
     '        public bool auto = true;     // v1.3: keep the launcher and game up to date automatically\n'
     '        public bool saveLogin;       // v1.4: "Save my sign-in" ticked\n'
     '        public string savedUser = "", savedPass = "";   // savedPass = DPAPI (CurrentUser) blob, base64 - never plain text\n'),
    ('                    s.invite = App.Str(d, "invite");',
     '                    s.invite = App.Str(d, "invite");\n'
     '                    if (d.ContainsKey("saveLogin") && d["saveLogin"] is bool sl) s.saveLogin = sl;\n'
     '                    s.savedUser = App.Str(d, "savedUser"); s.savedPass = App.Str(d, "savedPass");'),
    ('["invite"] = invite, ["auto"] = auto }',
     '["invite"] = invite, ["auto"] = auto, ["saveLogin"] = saveLogin, ["savedUser"] = savedUser, ["savedPass"] = savedPass }'),
    ('    class SyncResult {',
     '    // v1.4: saved sign-in. Windows DPAPI, CurrentUser scope: only this Windows account on this PC can decrypt it.\n'
     '    static class Secret\n'
     '    {\n'
     '        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("KriisLauncher/login/v1");\n'
     '        public static string Protect(string plain) =>\n'
     '            string.IsNullOrEmpty(plain) ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));\n'
     '        public static string Unprotect(string blob)\n'
     '        {\n'
     '            try { return string.IsNullOrEmpty(blob) ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(blob), Entropy, DataProtectionScope.CurrentUser)); }\n'
     '            catch { return ""; }\n'
     '        }\n'
     '    }\n\n'
     '    class SyncResult {'),
])

s = open(core, encoding="utf-8").read()
if "using System.Security.Cryptography;" in s and "ProtectedData" in s:
    pass  # ProtectedData lives in System.Security.Cryptography (System.Security.dll)
open(core, "w", encoding="utf-8", newline="\n").write(s)

edit(form, [
    # checkbox under the password, moves nothing else
    ('            tIn.Controls.AddRange(new Control[] { tUser, tPass, btnLogin, lnkForgot, lblIn, inHint });',
     '            chkSave = new CheckBox { Text = "Save my sign-in on this PC (encrypted for your Windows account)", Location = new Point(390, 59), AutoSize = true, Checked = settings.saveLogin };\n'
     '            chkSave.CheckedChanged += (s, e) => { if (!chkSave.Checked) ForgetLogin("Saved sign-in removed from this PC."); else { settings.saveLogin = true; settings.Save(); } };\n'
     '            if (settings.saveLogin && settings.savedUser != "") { tUser.Text = settings.savedUser; tPass.Text = Secret.Unprotect(settings.savedPass); }\n'
     '            tIn.Controls.AddRange(new Control[] { tUser, tPass, btnLogin, lnkForgot, lblIn, inHint, chkSave });'),
    ('            var note = Hint("Passwords go to the Kriis server only and are never saved on this PC.", 210, 405, 470, 22);',
     '            var note = Hint("Your password is only kept if you tick \\"Save my sign-in\\" - then encrypted for your Windows account.", 210, 405, 470, 22);'),
    # remember on successful sign-in, respecting the box
    ('                tPass.Clear(); lblIn.Text = "";',
     '                RememberLogin(u, pw);\n'
     '                if (!chkSave.Checked) tPass.Clear();\n'
     '                lblIn.Text = "";'),
    # after a reset, a saved password is stale
    ('                lblIn.Text = "Password changed - sign in with the new one (it works in the game too).";',
     '                if (settings.saveLogin && settings.savedUser.Equals(tUser.Text, StringComparison.OrdinalIgnoreCase)) { settings.savedPass = ""; settings.Save(); tPass.Clear(); }\n'
     '                lblIn.Text = "Password changed - sign in with the new one (it works in the game too).";'),
    # change password keeps the saved copy current
    ('                MessageBox.Show(this, App.Str(j, "msg") != "" ? App.Str(j, "msg") : "Password changed.", "Change password");',
     '                if (settings.saveLogin && settings.savedUser.Equals(api.User, StringComparison.OrdinalIgnoreCase)) RememberLogin(api.User, n);\n'
     '                MessageBox.Show(this, App.Str(j, "msg") != "" ? App.Str(j, "msg") : "Password changed.", "Change password");'),
    # auto sign-in at start when saved (home network only - sign-in is LAN-only)
    ('                await RefreshRealm(); UpdateMode();',
     '                await RefreshRealm(); UpdateMode();\n'
     '                if (settings.saveLogin && settings.savedUser != "" && tPass.Text != "" && App.IsLan) await SignIn();'),
    ('        void ShowSignedIn() { pnlOut.Visible = false; pnlIn.Visible = true; }',
     '        CheckBox chkSave;\n\n'
     '        void ShowSignedIn() { pnlOut.Visible = false; pnlIn.Visible = true; }\n\n'
     '        // v1.4: honour "Save my sign-in": ticked = keep name + encrypted password (+ the game\'s own account-name box); unticked = keep nothing\n'
     '        void RememberLogin(string user, string pw)\n'
     '        {\n'
     '            if (!chkSave.Checked) { ForgetLogin(null); return; }\n'
     '            settings.saveLogin = true; settings.savedUser = user; settings.savedPass = Secret.Protect(pw); settings.Save();\n'
     '            try { if (File.Exists(Path.Combine(GamePath, "Wow.exe"))) Game.WriteConfig(GamePath, new Dictionary<string, string> { ["accountName"] = user }); } catch (Exception ex) { App.Log("accountName: " + ex.Message); }\n'
     '        }\n\n'
     '        void ForgetLogin(string message)\n'
     '        {\n'
     '            bool had = settings.savedUser != "" || settings.savedPass != "";\n'
     '            settings.saveLogin = false; settings.savedUser = ""; settings.savedPass = ""; settings.Save();\n'
     '            try { if (had && File.Exists(Game.ConfigPath(GamePath))) Game.WriteConfig(GamePath, new Dictionary<string, string> { ["accountName"] = "" }); } catch { }\n'
     '            if (message != null) lblIn.Text = message;\n'
     '        }'),
])
print("ok")
