"""apply_160_layout.py - launcher 1.6.0 layout fixes found in a screenshot at Chris's display scaling (KriisPC, 2026-12-03):
- the checklist's case note wrapped to two lines and pushed "both passwords match" out of its box -> shorter note
  (the full reason stays in Rules.PasswordHint);
- Sign in: the "Save my sign-in" checkbox and the footer note ran past the right edge -> shorter texts."""
core = r"Y:\Dev\KriisLauncher\Core.cs"
form = r"Y:\Dev\KriisLauncher\MainForm.cs"


def edit(path, pairs):
    s = open(path, encoding="utf-8").read()
    for a, b in pairs:
        assert s.count(a) == 1, (path, a[:80])
        s = s.replace(a, b)
    open(path, "w", encoding="utf-8", newline="\n").write(s)


edit(core, [('            sb.Append("      capitals don\'t count (the game ignores case)\\n");',
             '            sb.Append("      capitals don\'t count\\n");')])
edit(form, [
    ('Text = "Save my sign-in on this PC (encrypted for your Windows account)"', 'Text = "Save my sign-in on this PC"'),
    ('Hint("Your password is only kept if you tick \\"Save my sign-in\\" - then encrypted for your Windows account.", 210, 405, 470, 22)',
     'Hint("Passwords are kept only if you tick \\"Save my sign-in\\" (encrypted for your Windows user).", 210, 405, 470, 22)'),
])
print("ok")
