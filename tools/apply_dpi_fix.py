"""apply_dpi_fix.py - one-off source edit for launcher 1.3.0: explicit DPI scaling + single-line option checkboxes.
(Written as a file because the Bash tool rewrites \\\\ inside heredocs.)"""
p = r"Y:\Dev\KriisLauncher\MainForm.cs"
s = open(p, encoding="utf-8").read()
R = []


def rep(a, b):
    assert s.count(a) == 1, ("not unique/missing", a[:80])
    R.append((a, b))


rep("            AutoScaleMode = AutoScaleMode.Dpi;\n            AutoScaleDimensions = new SizeF(96F, 96F);\n",
    "            AutoScaleMode = AutoScaleMode.None;      // v1.3: scaled explicitly below (Dpi auto-scaling left controls at 96-dpi size)\n")
rep("            ResumeLayout(true);\n",
    "            ResumeLayout(true);\n"
    "            // v1.3: text grows with Windows display scaling; make the controls grow with it (fixes cut-off button labels)\n"
    "            float f;\n"
    "            using (var g = CreateGraphics()) f = g.DpiX / 96f;\n"
    "            if (Math.Abs(f - 1f) > 0.01f)\n"
    "            {\n"
    "                Scale(new SizeF(f, f));\n"
    "                foreach (var lv in new[] { lvChecks, lvChars }) foreach (ColumnHeader c in lv.Columns) c.Width = (int)(c.Width * f);\n"
    "                lstAdd.ColumnWidth = (int)(lstAdd.ColumnWidth * f);\n"
    "            }\n"
    "            MinimumSize = Size;\n")
rep("            MinimumSize = new Size(736, 599);\n", "")
rep('            chkLaa = new CheckBox { Text = "4 GB memory patch for Wow.exe\\n(needed with the HD pack)", Location = new Point(12, 22), Size = new Size(230, 40) };',
    '            chkLaa = new CheckBox { Text = "4 GB memory patch (for the HD pack)", Location = new Point(12, 26), AutoSize = true };')
rep('            chkVulkan = new CheckBox { Text = "Vulkan renderer (DXVK)\\nsmoother on modern GPUs", Location = new Point(12, 66), Size = new Size(230, 40) };',
    '            chkVulkan = new CheckBox { Text = "Vulkan renderer (DXVK)", Location = new Point(12, 60), AutoSize = true };')
for a, b in R:
    s = s.replace(a, b)
open(p, "w", encoding="utf-8", newline="\n").write(s)
print("applied", len(R))
