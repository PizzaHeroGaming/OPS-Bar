#!/bin/bash
# vm.sh run <script.ps1 in ~/win11-test/shared>  -> runs it on the VM desktop (screenshots land in shared/shot.png)
# vm.sh ps '<powershell>'                         -> runs over SSH (background session)
O="-i $HOME/.ssh/win11_test -o StrictHostKeyChecking=no -o UserKnownHostsFile=/dev/null -o LogLevel=ERROR"
case "$1" in
  run) scp -q $O -P 12222 $HOME/win11-test/shared/*.ps1 tester@127.0.0.1:C:/Users/tester/ && ssh $O -p 12222 tester@127.0.0.1 "powershell -ExecutionPolicy Bypass -File C:\\Users\\tester\\run-ui.ps1 -script C:\\Users\\tester\\$2" ;;
  ps)  ssh $O -p 12222 tester@127.0.0.1 "powershell -Command \"$2\"" ;;
esac
