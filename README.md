# Kriis Launcher

A small Windows launcher for **World of Warcraft 3.3.5a (Wrath of the Lich King)** on the private **Kriis** realm
(AzerothCore + Playerbots). It installs and updates the game, configures it, manages add-ons and handles your account.

- **Download:** [Releases](../../releases) → `KriisLauncher.exe` (about 90 KB). Also served by the Kriis server at `/wow/KriisLauncher.exe`.
- **Needs:** Windows 10 or 11. It runs on .NET Framework 4.8, which is built into Windows, so there is nothing else to install.
- **Not signed:** the first run of a downloaded copy may show Windows SmartScreen's "unknown publisher" box (More info → Run anyway).

## Tabs

| Tab | What it does |
|---|---|
| **Install game** | Realm status, game folder, HD pack on/off, **Install / Update** (downloads only missing or changed files, each checked by SHA-256), **Check files**, Stop (PLAY moved to the Account tab in 1.7.1). An **invite code** field is used only outside the home network. |
| **Configure** | Checks Wow.exe (3.3.5.12340), `realmlist.wtf`, the 4 GB patch, Vulkan and `Config.wtf`. Buttons: **Fix realm list**, **Check connection** (login 3724, world 8085, web), **Game icon on desktop**, **Launcher icon on desktop**. Options: **4 GB memory patch** and **Vulkan (DXVK 3.2)** on/off. Eight `Config.wtf` tweaks (windowed fullscreen, fps caps, view distance, 16x anisotropic, skip intro, add-on version check, EULA screens, locale/realm). |
| **Account** | **PLAY** + **Log me in when I press PLAY** at the bottom, on both the signed-in and signed-out screens (1.7.1, Chris: "Move the play button to the Account tab"); the launcher opens on this tab once the game is installed. Signed out: **Sign in** (with *Forgot your password?*), **Register** (account name + a separate email used only for password resets) and **Reset password** (email code -> new password). Signed in: **Characters** and **Change password**, Refresh, Sign out. Sign-in works at home or over Tailscale only; Register and Reset work anywhere (an invite code is needed from outside). |
| **Add-ons** | Comes after Account (you need an account and a character first). Turn add-ons on or off **per character** (`WTF\Account\<acct>\<realm>\<char>\AddOns.txt`), or for all of an account's characters. **ElvUI ships switched off** (it replaces the whole UI and overlaps Bagnon): after every update and before Play the launcher writes `ElvUI: disabled` (and each `ElvUI_*` folder) for characters whose file doesn't mention it yet. Tick it to opt in; the launcher never changes a choice you made. |
| **Links** | Kriis WoW home, wiki, game servers, the launcher's log folder. |

## Account rules

Since 1.6.0 the rules come from the server's `/wow/facts.json` (`account_rules`), the same file the server and the website
read, so all three always agree (built-in defaults only before the first fetch). Today: account name 3-16 letters or digits
(never an email); password 8-16 characters with a letter and a digit or symbol, no spaces, not the account name, printable
ASCII only, capitals ignored (the 3.3.5a client upper-cases passwords). Email is required. **The server enforces the rules**;
the launcher checks them early with a live checklist, and *Create account* stays disabled until every rule passes.

After signing up, a **Check your email** panel appears: the account can log in once the emailed link is opened (24 h).
*Resend email* asks again; signing in to an unconfirmed account shows the server's message plus a resend link.

## Rules it follows

- **Nothing is ever deleted.** A replaced or removed file goes to an `archive\` folder beside it (`<name>.bak-<date>-<why>`).
- A 4 GB-patched `Wow.exe` counts as up to date. Its hash is compared with the large-address bit and PE checksum zeroed (`norm_sha256` in the manifest).
- The hash cache is `.kriis-sync-cache.json` in the game folder, the same format as the PowerShell `Kriis-WoW-Sync.ps1`.
- Passwords go only to the Kriis server. They are kept on the PC only if **Save my sign-in** is ticked - then encrypted with Windows DPAPI for the current Windows user (and the game's own account-name box is filled). Unticking wipes it. Settings and logs: `%APPDATA%\KriisLauncher\`.
- **Auto-update:** on start the launcher updates itself (from the Kriis server's `/wow/launcher.json`, else the latest GitHub release; SHA-256 and version stamp checked, old exe kept in `archive\`), then updates the game files. PLAY updates first. Never while the game runs, never a first 20 GB install unasked. Untick *Keep the launcher and the game up to date automatically* to turn it off.
- **Server facts:** realm hosts, login/world ports and both realmlist lines come from the server's `/wow/facts.json` (the same file both websites use). Order: built-in defaults, then the last good copy saved in `%APPDATA%\KriisLauncheracts.json`, then a fresh copy once the server answers. A file with any invalid value is ignored as a whole. Configure shows where the values came from.
- Server order: `http://192.168.8.109:7393` (home or Tailscale) first, then `https://wow.wernercd.com`. Realm: home `192.168.8.109` (login 3724, world 8085); outside `wow.wernercd.com:43724` (login 43724, world 48085).

## Server API it uses

`GET /wow/manifest.json`, `GET /wow/file?g=&p=`, `GET /api/wow/public`, `POST /api/wow/register {user, email, pass, invite}` (-> `{msg, verify, sent}`; resend: `{resend: true, user, pass, email?}`; an unconfirmed account gets 403 `{verify: true}` at `/me/login`), `POST /api/wow/reset/request {who}`, `POST /api/wow/reset/confirm {who, code, pass}`,
`POST /api/wow/me/{login,info,password,logout}` (headers `X-Game-Servers: 1`, `X-Account-Session`), and
`GET /wow/extras/dxvk-x32-d3d9.dll` (+ `.sha256`). Game files from outside need the header `X-Kriis-Invite`.

## Build

```
dotnet build -c Release        # -> bin\Release\net48\KriisLauncher.exe
```

Any .NET SDK 6+ works. The project targets `net48` and the SDK fetches the reference assemblies. Test switches (no window):

```
KriisLauncher.exe --selftest <game folder> <report.txt>     # check-only sync + config checks
KriisLauncher.exe --trysync  <scratch folder> <report.txt> <n>   # real download, stopped after n files
KriisLauncher.exe --testopts <scratch folder> <report.txt>  # 4GB on/off, DXVK on/off, Config.wtf - scratch copies only
KriisLauncher.exe --test <report.txt> [lan|public] [--with-signup]  # rule unit tests + server security checks (invalid requests only)
```

## Files

`Core.cs` (settings, log, sync engine, game-folder helpers, API client, account rules), `MainForm.cs` (the window and the test switches), `Tests.cs` (`--test`),
`app.manifest` (asInvoker, DPI aware), `kriis.ico`.

Part of [kriis-wow-335a](https://github.com/kriis-wow-335a), which also mirrors the public 3.3.5a add-ons.

## Non-interactive screen test

`KriisLauncher.exe --shot <folder>` opens the window off-screen with no server start-up (no sign-in, update or game sync),
walks every tab and account screen with test values typed by code (nothing is submitted), saves one PNG per screen at the
real display scaling and checks every visible text for clipping. `report.txt` in the folder; exit 0 = all screens fit.
Run it with `--test` before every release.

## Auto-login (1.7.0)

Chris, 2026-12-05: "make the wow launcher play automatically login". With **Save my sign-in** ticked (Sign in at home, or
Register anywhere) and **Log me in when I press PLAY** ticked, PLAY writes `accountName` into `Config.wtf` (only if it differs),
starts the game, waits for the window, then reads which glue screen the 3.3.5a client shows (a text field at 0x00B6A9E0 in
Wow.exe 12340 - read only, never written). When it says `login` it posts the saved password and Enter to that window
(PostMessage, so no global keystrokes), then waits for the screen to change: "Logged in - pick your character", or a
plain message saying to log in yourself. Never runs into a game that was already open, and sends nothing if the login screen
does not show within 90 s. The password is decrypted (DPAPI) only for that moment and never logged.

Test: `KriisLauncher.exe --autologin-probe <game folder> <out folder>` starts the game with the made-up account
`kriisprobe`, types a dummy password + Enter (the server refuses it - one failed login, no real account), saves
`1-login.png`, `2-typed.png`, `3-after-enter.png` + `probe.txt`, closes the game and restores `accountName`. Exit 0 =
the login screen was seen, the typing landed and the refusal kept it on the login screen. Not run while Wow.exe is open.
