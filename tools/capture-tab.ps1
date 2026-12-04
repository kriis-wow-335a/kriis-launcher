# capture-tab.ps1 v1 (2026-12-03, KriisPC Claude) - select a tab of a running Kriis Launcher by name (UI Automation) and save
# a DPI-correct PNG of its window (PrintWindow). For layout checks of the launcher; changes nothing in the launcher itself.
# Usage: & tools\capture-tab.ps1 -Tab Register -Out $env:TEMP\reg.png [-Type @{ "Account name"="abc" }]
param([string[]]$Tab = @(), [string]$Out = "$env:TEMP\kl-tab.png", [int]$ProcessId = 0)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  public struct RECT { public int L, T, R, B; }
}
"@
[W]::SetProcessDPIAware() | Out-Null
$p = if ($ProcessId) { Get-Process -Id $ProcessId } else { Get-Process KriisLauncher | Sort-Object StartTime | Select-Object -Last 1 }
if (-not $p -or $p.MainWindowHandle -eq 0) { throw "no Kriis Launcher window" }
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
foreach ($t in $Tab) {
    Write-Host "selecting tab $t"
    $c = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::TabItem)),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $t)))
    $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $c)
    if (-not $el) { throw "tab '$t' not found" }
    $el.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 600
}
$r = New-Object W+RECT; [W]::GetWindowRect($p.MainWindowHandle, [ref]$r) | Out-Null
$bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [System.Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
[W]::PrintWindow($p.MainWindowHandle, $dc, 2) | Out-Null
$g.ReleaseHdc($dc); $g.Dispose(); $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
Write-Host "saved $Out ($($r.R - $r.L)x$($r.B - $r.T))"
