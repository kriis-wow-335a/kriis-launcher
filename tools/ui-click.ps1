# ui-click.ps1 v1 (2026-12-03, KriisPC Claude) - drive a TEST launcher window for layout checks: clicks at window-relative
# physical pixels and optional typing. Only for the launcher under test; never submits anything by itself.
# Usage: & tools\ui-click.ps1 -ProcessId <pid> -Steps @(@{x=158;y=220}, @{x=453;y=279;text="abc"})
param([int]$ProcessId, [object[]]$Steps)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class UiC {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  public struct RECT { public int L, T, R, B; }
}
"@
[UiC]::SetProcessDPIAware() | Out-Null
$h = (Get-Process -Id $ProcessId).MainWindowHandle
$r = New-Object UiC+RECT; [UiC]::GetWindowRect($h, [ref]$r) | Out-Null
foreach ($s in $Steps) {
    [UiC]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 300
    Write-Host "click $($s.x),$($s.y)"
    [UiC]::SetCursorPos($r.L + $s.x, $r.T + $s.y) | Out-Null
    [UiC]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60; [UiC]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 500
    if ($s.text) { [System.Windows.Forms.SendKeys]::SendWait($s.text); Start-Sleep -Milliseconds 300 }
}
