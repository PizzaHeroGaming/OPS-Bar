Start-Process C:\Users\tester\OPSBar\OPSBar.exe; Start-Sleep 8
Add-Type -AssemblyName System.Windows.Forms; [System.Windows.Forms.SendKeys]::SendWait('^%o'); Start-Sleep 3
& C:\Users\tester\shot.ps1
