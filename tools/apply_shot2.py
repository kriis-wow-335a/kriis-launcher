"""apply_shot2.py - finish apply_shot.py: set shotMode at the start of the constructor (its signature has "= null"), and
report the real DPI scale (Graphics.DpiX, the value the window is scaled by)."""
form = r"Y:\Dev\KriisLauncher\MainForm.cs"
s = open(form, encoding="utf-8").read()
sig = "        public MainForm(string[] args = null)"
assert s.count(sig) == 1 and s.count("shotMode = args") == 0
j = s.index("{", s.index(sig)) + 1
s = s[:j] + "\n            shotMode = args != null && args.Contains(\"--shot\");" + s[j:]
a = 'o.Add($"window {f.Width}x{f.Height}, DPI scale {f.DeviceDpi / 96f:0.00}");'
assert s.count(a) == 1
s = s.replace(a, 'using (var g = f.CreateGraphics()) o.Add($"window {f.Width}x{f.Height}, DPI scale {g.DpiX / 96f:0.00}");')
open(form, "w", encoding="utf-8", newline="\n").write(s)
print("ok")
