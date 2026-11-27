#!/bin/bash
# Pull the latest OPS Bar build from the PC, push it into the VM, restart it with a fresh pins.json.
[ -f "$HOME/.config/opsbar-dev.env" ] && . "$HOME/.config/opsbar-dev.env"
O="-i $HOME/.ssh/win11_test -o StrictHostKeyChecking=no -o UserKnownHostsFile=/dev/null -o LogLevel=ERROR"
B=$HOME/win11-test/shared/OPSBar; rm -rf "$B"; mkdir -p "$B"
scp -q -r -i "$OPS_PC_KEY" "$OPS_PC:$OPS_PC_DIR/src/OpsBar/bin/Release/net48/*" "$B/" 2>&1 | grep -v -e post-quantum -e 'store now' -e 'may need'
touch "$B/portable"   # dev/test copies skip the setup window (delete it in the VM to test installing)
chmod -R a+rX "$B"
ssh $O -p 12222 tester@127.0.0.1 "powershell -Command \"Get-Process OPSBar -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1; Remove-Item \$env:LOCALAPPDATA\\OPSBar\\pins.json -ErrorAction SilentlyContinue\""
scp -q -r $O -P 12222 "$B"/* tester@127.0.0.1:C:/Users/tester/OPSBar/
ssh $O -p 12222 tester@127.0.0.1 "powershell -Command \"(Get-Item C:\\Users\\tester\\OPSBar\\OPSBar.exe).LastWriteTime\""
