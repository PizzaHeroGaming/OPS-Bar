# Run a script file in the logged-in desktop session (SSH runs in a background session that can't show windows).
param([string]$script, [string]$out = 'C:\Users\tester\ui-out.txt')
$a = New-ScheduledTaskAction -Execute powershell.exe -Argument "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$script`""
$p = New-ScheduledTaskPrincipal -UserId tester -LogonType Interactive
Register-ScheduledTask -TaskName OpsTestRun -Action $a -Principal $p -Force | Out-Null
Start-ScheduledTask OpsTestRun
$t0 = Get-Date; while ((Get-ScheduledTask OpsTestRun).State -eq 'Running' -and ((Get-Date) - $t0).TotalSeconds -lt 60) { Start-Sleep -Milliseconds 300 }
Unregister-ScheduledTask OpsTestRun -Confirm:$false
