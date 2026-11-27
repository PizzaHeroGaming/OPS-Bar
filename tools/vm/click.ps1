param([int]$x, [int]$y, [string]$button = 'left')
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class M { [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e); }
'@
[M]::SetCursorPos($x, $y); Start-Sleep -Milliseconds 200
if ($button -eq 'right') { [M]::mouse_event(0x8, 0, 0, 0, [UIntPtr]::Zero); [M]::mouse_event(0x10, 0, 0, 0, [UIntPtr]::Zero) }
else { [M]::mouse_event(0x2, 0, 0, 0, [UIntPtr]::Zero); [M]::mouse_event(0x4, 0, 0, 0, [UIntPtr]::Zero) }
