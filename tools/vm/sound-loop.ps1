# looping test sound in its own hidden process (it becomes an app session in the mixer)
Start-Process powershell.exe -WindowStyle Hidden -ArgumentList '-NoProfile','-Command','$p = New-Object System.Media.SoundPlayer "C:\Windows\Media\Alarm01.wav"; $p.PlayLooping(); Start-Sleep 900'
