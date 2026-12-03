"""apply_tab_arg.py - launcher 1.3.0: `--tab <index>` opens the launcher on a given tab (support links, screenshot tests)."""
p = r"Y:\Dev\KriisLauncher\MainForm.cs"
s = open(p, encoding="utf-8").read()
R = [("            Application.Run(new MainForm());", "            Application.Run(new MainForm(args));"),
     ("        public MainForm()\n", "        public MainForm(string[] args = null)\n"),
     ("            tabs.SelectedIndexChanged += (s, e) =>",
      "            int startTab = args == null ? -1 : Array.IndexOf(args, \"--tab\");\n"
      "            if (startTab >= 0 && startTab + 1 < args.Length && int.TryParse(args[startTab + 1], out var ti) && ti >= 0 && ti < tabs.TabCount)\n"
      "                Shown += (s, e) => tabs.SelectedIndex = ti;\n"
      "            tabs.SelectedIndexChanged += (s, e) =>")]
for a, b in R:
    assert s.count(a) == 1, a[:60]
    s = s.replace(a, b)
open(p, "w", encoding="utf-8", newline="\n").write(s)
print("ok")
