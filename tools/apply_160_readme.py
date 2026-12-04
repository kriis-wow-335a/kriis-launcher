"""apply_160_readme.py - README for 1.6.0: account rules now come from facts.json (same as server + site), email verify,
resend, and the non-interactive --shot screen test."""
p = r"Y:\Dev\KriisLauncher\README.md"
s = open(p, encoding="utf-8").read()
old = s[s.index("## Account rules"):s.index("## Rules it follows")]
new = """## Account rules

Since 1.6.0 the rules come from the server's `/wow/facts.json` (`account_rules`), the same file the server and the website
read, so all three always agree (built-in defaults only before the first fetch). Today: account name 3-16 letters or digits
(never an email); password 8-16 characters with a letter and a digit or symbol, no spaces, not the account name, printable
ASCII only, capitals ignored (the 3.3.5a client upper-cases passwords). Email is required. **The server enforces the rules**;
the launcher checks them early with a live checklist, and *Create account* stays disabled until every rule passes.

After signing up, a **Check your email** panel appears: the account can log in once the emailed link is opened (24 h).
*Resend email* asks again; signing in to an unconfirmed account shows the server's message plus a resend link.

"""
s = s.replace(old, new)
a = "`POST /api/wow/register {user, email, pass, invite}`,"
assert s.count(a) == 1
s = s.replace(a, "`POST /api/wow/register {user, email, pass, invite}` (-> `{msg, verify, sent}`; resend: `{resend: true, user, pass, email?}`; an unconfirmed account gets 403 `{verify: true}` at `/me/login`),")
s = s.rstrip("\n") + """

## Non-interactive screen test

`KriisLauncher.exe --shot <folder>` opens the window off-screen with no server start-up (no sign-in, update or game sync),
walks every tab and account screen with test values typed by code (nothing is submitted), saves one PNG per screen at the
real display scaling and checks every visible text for clipping. `report.txt` in the folder; exit 0 = all screens fit.
Run it with `--test` before every release.
"""
open(p, "w", encoding="utf-8", newline="\n").write(s)
print("ok")
