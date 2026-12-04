// Tests.cs - Kriis Launcher self-tests (v1.2). Chris 2026-12-02: "keep the interface simple and keep it secured on the backend.
// create tests and test it from inside and out."
//   Part A: account-rule unit tests (Policy) - offline.
//   Part B: server security checks - every request is deliberately INVALID, so no account is ever created or changed:
//     the server must refuse weak/invalid sign-ups itself (not just the launcher), must not leak whether an account exists on
//     password-reset requests, must reject bad reset codes, and must keep account data behind a session.
// Usage: KriisLauncher.exe --test <report.txt> [lan|public]. Exit 0 = all passed, 1 = failures, 2 = could not run.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;

namespace KriisLauncher
{
    static class Tests
    {
        static readonly List<string> o = new List<string>();
        static int pass, fail, skip;
        public static bool WithSignup;

        static void Check(string name, bool ok, string detail = "")
        {
            if (ok) pass++; else fail++;
            o.Add((ok ? "PASS " : "FAIL ") + name + (detail != "" ? "  (" + detail + ")" : ""));
        }
        static void Skip(string name, string why) { skip++; o.Add("SKIP " + name + "  (" + why + ")"); }

        public static int Run(string report, string which)
        {
            o.Clear(); pass = fail = skip = 0;
            o.Add("Kriis Launcher " + App.Version + " tests " + DateTime.Now.ToString("s"));
            Unit();
            try
            {
                if (which == "lan") App.Server = App.LanServer;
                else if (which == "public") App.Server = App.PublicServer;
                else if (App.ResolveServer() == null) { Skip("server tests", "no Kriis server reachable"); return Done(report); }
                o.Add("server: " + App.Server);
                Server();
            }
            catch (Exception e) { o.Add("ERROR " + e.Message); fail++; }
            return Done(report);
        }

        static int Done(string report)
        {
            o.Add($"result: {pass} passed, {fail} failed, {skip} skipped");
            File.WriteAllLines(report, o);
            return fail == 0 ? 0 : 1;
        }

        // ---------------- A: rules ----------------
        static void Unit()
        {
            Check("name ok", Policy.Name("Kriis") == null);
            Check("name too short", Policy.Name("ab") != null);
            Check("name too long", Policy.Name("abcdefghijklmnopq") != null);
            Check("name no email", Policy.Name("me@x.com") != null);
            Check("name no space", Policy.Name("my name") != null);
            Check("pw ok", Policy.Password("kriis", "frost9wyrm") == null);
            Check("pw 16 ok", Policy.Password("kriis", "abcdefgh12345678") == null);
            Check("pw short", Policy.Password("kriis", "ab12") != null);
            Check("pw 17 too long", Policy.Password("kriis", "abcdefgh123456789") != null);
            Check("pw no digit", Policy.Password("kriis", "frostwyrmx") != null);
            Check("pw no letter", Policy.Password("kriis", "12345678") != null);
            Check("pw space", Policy.Password("kriis", "frost 9wyrm") != null);
            Check("pw contains name", Policy.Password("kriis", "KRIIS2026x") != null);
            Check("pw symbol counts as digit-or-symbol", Policy.Password("kriis", "frost!wyrm") == null);
            Check("pw non-keyboard char rejected", Policy.Password("kriis", "frost9wyrm\u00e9") != null);
            Check("pw message names the rule", (Policy.Password("kriis", "frostwyrmx") ?? "").Contains("a digit or symbol"));
            Check("checklist has the 5 rules + case note + match", Policy.Live("kriis", "frost9wyrm", "frost9wyrm").Split('\n').Length == 7);
            Check("create needs every rule and a match", Policy.AllOk("Kriis", "p@example.com", "frost9wyrm", "frost9wyrm") && !Policy.AllOk("Kriis", "p@example.com", "frost9wyrm", "frost9wyrX") && !Policy.AllOk("Kriis", "", "frost9wyrm", "frost9wyrm"));
            Check("email ok", Policy.Email("player@example.com") == null);
            Check("email bad", Policy.Email("player") != null);
            Check("email no tld", Policy.Email("player@host") != null);
            // v1.4 saved sign-in: DPAPI round trip, never stored as plain text, tampered blob reads back as nothing
            var blob = Secret.Protect("frost9wyrm");
            Check("saved password round-trips", Secret.Unprotect(blob) == "frost9wyrm");
            Check("saved password is not plain text", !blob.Contains("frost9wyrm") && !System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(blob)).Contains("frost9wyrm"));
            var bad = Convert.FromBase64String(blob); bad[bad.Length / 2] ^= 0xFF;
            Check("tampered saved password is rejected", Secret.Unprotect(Convert.ToBase64String(bad)) == "");
            Check("empty stays empty", Secret.Protect("") == "" && Secret.Unprotect("") == "");
            // v1.5 facts.json: valid file applies, any bad value changes nothing
            Dictionary<string, object> F(string lh = "10.0.0.5", string pr = "set realmlist play.example.org:43724", long pl = 43724) => new Dictionary<string, object>
            { ["lan_host"] = lh, ["public_host"] = "play.example.org", ["lan_realmlist"] = "set realmlist " + lh, ["public_realmlist"] = pr,
              ["lan_login_port"] = 3724L, ["public_login_port"] = pl, ["lan_world_port"] = 8085L, ["world_port"] = 48085L };
            var keep = (Facts.LanHost, Facts.PublicHost, Facts.LanRealmlist, Facts.PublicRealmlist, Facts.LanLogin, Facts.PublicLogin, Facts.LanWorld, Facts.PublicWorld, Facts.DxvkSha, Facts.Source);
            Check("facts: valid file applies", Facts.Apply(F(), "test") == null && Facts.LanHost == "10.0.0.5" && Facts.PublicLogin == 43724);
            Check("facts: bad host rejected, nothing changed", Facts.Apply(F(lh: "evil host;rm"), "test") != null && Facts.LanHost == "10.0.0.5");
            Check("facts: bad realmlist rejected", Facts.Apply(F(pr: "set realmlist x\r\nset patchlist evil"), "test") != null && Facts.PublicRealmlist == "set realmlist play.example.org:43724");
            Check("facts: bad port rejected", Facts.Apply(F(pl: 70000), "test") != null && Facts.PublicLogin == 43724);
            Check("facts: missing fields rejected", Facts.Apply(new Dictionary<string, object>(), "test") != null);
            var withWeb = F(); withWeb["lan_web_port"] = 8080L;
            Check("facts: lan_web_port read", Facts.Apply(withWeb, "test") == null && Facts.LanWeb == 8080 && App.LanServer.EndsWith(":8080"));
            var badWeb = F(); badWeb["lan_web_port"] = 0L;
            Check("facts: bad lan_web_port rejected", Facts.Apply(badWeb, "test") != null && Facts.LanWeb == 8080);
            Check("facts: file without lan_web_port keeps the last value", Facts.Apply(F(), "test") == null && Facts.LanWeb == 8080);
            // v1.6 account_rules from facts.json: numbers and flags apply, a bad block changes nothing, then restore defaults
            var rk = new Dictionary<string, object> { ["name_min"] = 4L, ["password_min"] = 10L, ["password_needs_digit_or_symbol"] = false, ["password_hint"] = "test hint" };
            Check("rules: facts block applies", Rules.Apply(rk, "test") == null && Rules.PwMin == 10 && Rules.NameMin == 4 && !Rules.NeedDigitOrSymbol && Rules.PasswordHint == "test hint");
            Check("rules: numbers drive the checks", Policy.Password("kriis", "frostwyrm9") == null && Policy.Password("kriis", "frost9wyr") != null && Policy.Name("abc") != null);
            Check("rules: bad block rejected, nothing changed", Rules.Apply(new Dictionary<string, object> { ["password_min"] = 99L }, "test") != null && Rules.PwMin == 10);
            Check("rules: non-bool flag rejected", Rules.Apply(new Dictionary<string, object> { ["password_not_name"] = "yes" }, "test") != null);
            Check("rules: min above max rejected", Rules.Apply(new Dictionary<string, object> { ["password_min"] = 12L, ["password_max"] = 9L }, "test") != null);
            Check("rules: live facts.json values restore", Rules.Apply(new Dictionary<string, object> { ["name_min"] = 3L, ["password_min"] = 8L, ["password_needs_digit_or_symbol"] = true,
                ["password_hint"] = "8-16 characters with a letter and a digit or symbol; no spaces; not your account name (capitals don't count - the game ignores case)" }, "test") == null && Rules.PwMin == 8);
            // v1.5.2 ElvUI ships switched off, never overriding the player's choice
            var gr = Path.Combine(Path.GetTempPath(), "kl-defoff-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                foreach (var a in new[] { "ElvUI", "ElvUI_OptionsUI", "Bagnon", "WeakAuras" }) Directory.CreateDirectory(Path.Combine(gr, "Interface", "AddOns", a));
                string c1 = Path.Combine(gr, "WTF", "Account", "ACC", "Kriis", "One"), c2 = Path.Combine(gr, "WTF", "Account", "ACC", "Kriis", "Two");
                Directory.CreateDirectory(c1); Directory.CreateDirectory(c2);
                File.WriteAllText(Path.Combine(c1, "AddOns.txt"), "Bagnon: enabled\r\nElvUI: enabled\r\n");   // player opted in to ElvUI
                Check("default-off: changes the files that need it", Game.ApplyDefaultOff(gr) == 2);
                var l1 = Game.AddonLines(Path.Combine(c1, "AddOns.txt")); var l2 = Game.AddonLines(Path.Combine(c2, "AddOns.txt"));
                Check("default-off: player's ElvUI opt-in kept", l1["ElvUI"] && !l1["ElvUI_OptionsUI"] && l1["Bagnon"]);
                Check("default-off: new character gets ElvUI off, others untouched", !l2["ElvUI"] && !l2["ElvUI_OptionsUI"] && !l2.ContainsKey("Bagnon") && !l2.ContainsKey("WeakAuras"));
                Check("default-off: second run changes nothing", Game.ApplyDefaultOff(gr) == 0);
                var c3 = Path.Combine(gr, "WTF", "Account", "ACC", "Kriis", "Three"); Directory.CreateDirectory(c3);
                var off3 = Game.DisabledAddons(Path.Combine(c3, "AddOns.txt"), Game.AddonFolders(gr));
                Check("default-off: Add-ons tab shows ElvUI unticked before the file exists", off3.Contains("ElvUI") && off3.Contains("ElvUI_OptionsUI") && !off3.Contains("Bagnon"));
            }
            finally { try { Directory.Delete(gr, true); } catch { } }
            (Facts.LanHost, Facts.PublicHost, Facts.LanRealmlist, Facts.PublicRealmlist, Facts.LanLogin, Facts.PublicLogin, Facts.LanWorld, Facts.PublicWorld, Facts.DxvkSha, Facts.Source) = keep;
            Facts.LanWeb = 7393;
        }

        // ---------------- B: server ----------------
        static (int code, string body) Post(string path, Dictionary<string, object> body, string session = "")
        {
            var req = (HttpWebRequest)WebRequest.Create(App.Server + path);
            req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 15000;
            req.UserAgent = "KriisLauncher-test/" + App.Version;
            req.Headers["X-Game-Servers"] = "1";
            if (session != "") req.Headers["X-Account-Session"] = session;
            var b = System.Text.Encoding.UTF8.GetBytes(App.Json().Serialize(body ?? new Dictionary<string, object>()));
            using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            return Read(req);
        }

        static (int code, string body) Get(string path, bool invite = false)
        {
            var req = (HttpWebRequest)WebRequest.Create(App.Server + path);
            req.Timeout = 15000; req.UserAgent = "KriisLauncher-test/" + App.Version;
            if (invite) req.Headers["X-Kriis-Invite"] = "definitely-not-a-real-invite";
            req.Method = "GET";
            return Read(req, head: true);
        }

        static (int, string) Read(HttpWebRequest req, bool head = false)
        {
            try
            {
                using var r = (HttpWebResponse)req.GetResponse();
                using var sr = new StreamReader(r.GetResponseStream());
                var t = head ? new string(new char[0]) : sr.ReadToEnd();
                if (head) { var buf = new char[300]; int n = sr.Read(buf, 0, buf.Length); t = new string(buf, 0, n); }
                return ((int)r.StatusCode, t);
            }
            catch (WebException e) when (e.Response is HttpWebResponse r)
            {
                using var sr = new StreamReader(r.GetResponseStream());
                return ((int)r.StatusCode, sr.ReadToEnd());
            }
        }

        static string Err(string body) { try { return App.Str(App.ParseObj(body), "error"); } catch { return body.Length > 80 ? body.Substring(0, 80) : body; } }

        static void Server()
        {
            var (c, b) = Get("/api/wow/public");
            Check("public status answers", c == 200, "HTTP " + c);
            Check("facts.json loads and validates", Facts.Refresh() && Facts.Source == "server", $"realm {App.Realm} login {App.LoginPort} world {App.WorldPort}");
            Check("account_rules come from the server's facts.json", Rules.Source == "server", $"name {Rules.NameMin}-{Rules.NameMax}, password {Rules.PwMin}-{Rules.PwMax}");
            // resend for an account that doesn't exist / wrong password must not succeed (and must not say which)
            var (cr, br) = Post("/api/wow/register", new Dictionary<string, object> { ["resend"] = true, ["user"] = "zz9notauser", ["pass"] = "wrong1234x" });
            if (cr == 404 || (cr == 401 && br.Contains("GM"))) Skip("resend refuses unknown account", "register not live here");
            else if (cr == 429) Skip("resend refuses unknown account", "rate limited");
            else Check("resend refuses unknown account / wrong password", cr >= 400 && cr < 500 || (cr == 200 && !br.ToLowerInvariant().Contains("sent")), "HTTP " + cr + " " + Err(br));

            // account data needs a session
            (c, b) = Post("/api/wow/me/info", null);
            Check("me/info without session is refused", c == 401 || c == 403 || c == 404, "HTTP " + c);
            (c, b) = Post("/api/wow/me/info", null, "forged-session-token-0000");
            Check("me/info with a forged session is refused", c == 401 || c == 403 || c == 404, "HTTP " + c);
            (c, b) = Post("/api/wow/me/login", new Dictionary<string, object> { ["user"] = "zz9notauser", ["pass"] = "wrong1234x" });
            Check("login with a wrong password is refused", c == 401 || c == 403 || c == 404 || c == 429, "HTTP " + c);

            // sign-up rules must be enforced by the SERVER (each request is invalid on purpose). Opt-in (--with-signup): on a server
            // that does not enforce a rule yet, an "invalid" request could really create an account.
            if (!WithSignup) Skip("server sign-up rule checks", "run with --with-signup once the server enforces the v1.2 rules");
            else {
            var name = "zzt" + DateTime.Now.ToString("HHmmss");
            foreach (var (label, user, email, pw) in new[]
            {
                ("short password", name, "zzt@example.invalid", "ab1"),
                ("password over 16", name, "zzt@example.invalid", "abcdefgh123456789"),
                ("password without digit", name, "zzt@example.invalid", "frostwyrmzz"),
                ("password containing the name", name, "zzt@example.invalid", name + "1"),
                ("name with a space", "zz t", "zzt@example.invalid", "frost9wyrm"),
                ("email as account name", "zzt@example.invalid", "zzt@example.invalid", "frost9wyrm"),
                ("missing email", name, "", "frost9wyrm"),
            })
            {
                (c, b) = Post("/api/wow/register", new Dictionary<string, object> { ["user"] = user, ["email"] = email, ["pass"] = pw });
                if (c == 429) { Skip("server refuses sign-up: " + label, "rate limited (6/hour) - run again later"); continue; }
                bool notLive = c == 404 || (c == 401 && b.Contains("GM"));
                if (notLive) { Skip("server refuses sign-up: " + label, "register not live here"); continue; }
                Check("server refuses sign-up: " + label, c >= 400 && c < 500, "HTTP " + c + " " + Err(b));
                if (c >= 200 && c < 300) o.Add("     !!! the server ACCEPTED an invalid sign-up for '" + user + "' - tell OKPC to delete it and enforce the rule");
            }
            }

            // password reset: same answer whether or not the account exists (no account enumeration); bad codes refused
            var (c1, b1) = Post("/api/wow/reset/request", new Dictionary<string, object> { ["who"] = "zz9notauser" });
            var (c2, b2) = Post("/api/wow/reset/request", new Dictionary<string, object> { ["who"] = "nobody@example.invalid" });
            if (c1 == 404 || (c1 == 401 && b1.Contains("GM"))) Skip("reset request", "reset not live here");
            else if (c1 == 429) Skip("reset request", "rate limited");
            else
            {
                Check("reset request for an unknown account looks like success", c1 == 200, "HTTP " + c1);
                Check("reset answers don't reveal which accounts exist", c1 == c2 && Msg(b1) == Msg(b2), Msg(b1) + " | " + Msg(b2));
                (c, b) = Post("/api/wow/reset/confirm", new Dictionary<string, object> { ["who"] = "zz9notauser", ["code"] = "000000", ["pass"] = "frost9wyrm" });
                Check("reset with a wrong code is refused", c >= 400 && c < 500, "HTTP " + c + " " + Err(b));
                (c, b) = Post("/api/wow/reset/confirm", new Dictionary<string, object> { ["who"] = "zz9notauser", ["code"] = "000000", ["pass"] = "ab1" });
                Check("reset with a weak password is refused", c >= 400 && c < 500, "HTTP " + c);
            }

            // game files from outside need a real invite
            if (!App.IsLan)
            {
                (c, b) = Get("/wow/manifest.json");
                Check("outside: game files without invite are refused", c == 403 || c == 401, "HTTP " + c);
                (c, b) = Get("/wow/manifest.json", invite: true);
                Check("outside: a fake invite is refused", c == 403 || c == 401, "HTTP " + c);
                Check("outside: login server " + App.LoginPort + " reachable", Game.TcpOpen(App.RealmHost, App.LoginPort), App.RealmHost);
                (c, b) = Post("/api/wow/me/info", null);
                Check("outside: account API is not exposed", c == 404 || c == 403 || c == 401, "HTTP " + c);
            }
            else
            {
                (c, b) = Get("/wow/manifest.json");
                Check("home: game files need no invite", c == 200, "HTTP " + c);
            }
        }

        static string Msg(string body) { try { var d = App.ParseObj(body); return App.Str(d, "msg") + App.Str(d, "error"); } catch { return body; } }
    }
}
