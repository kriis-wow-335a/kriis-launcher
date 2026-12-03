"""apply_btnrow_fix.py - launcher 1.3.0: the Configure button row becomes a FlowLayoutPanel of auto-sized buttons, so no label
is cut off at any display scaling (Chris: "fix the drag and expand launcher look")."""
p = r"Y:\Dev\KriisLauncher\MainForm.cs"
s = open(p, encoding="utf-8").read()
a = "            foreach (var bb in new[] { btnRun, btnRealm, btnConn, btnLnk, btnLnkL }) bb.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;\n"
b = ("            var row = new FlowLayoutPanel { Location = new Point(10, 204), Size = new Size(668, 36), WrapContents = false, AutoScroll = false,\n"
     "                                            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };\n"
     "            foreach (var bb in new[] { btnRun, btnRealm, btnConn, btnLnk, btnLnkL })\n"
     "            {\n"
     "                bb.AutoSize = true; bb.AutoSizeMode = AutoSizeMode.GrowAndShrink; bb.Padding = new Padding(6, 2, 6, 2); bb.Margin = new Padding(0, 0, 6, 0);\n"
     "                row.Controls.Add(bb);\n"
     "            }\n")
c = "            p.Controls.AddRange(new Control[] { lvChecks, btnRun, btnRealm, btnConn, btnLnk, btnLnkL, gOpt, gTw });"
d = "            p.Controls.AddRange(new Control[] { lvChecks, row, gOpt, gTw });"
for x, y in ((a, b), (c, d)):
    assert s.count(x) == 1, x[:60]
    s = s.replace(x, y)
open(p, "w", encoding="utf-8", newline="\n").write(s)
print("ok")
