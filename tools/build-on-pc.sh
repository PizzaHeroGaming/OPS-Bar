#!/bin/bash
# Copy the source to the Windows PC and build it there (WinForms needs Windows to build).
set -e
HERE="$(cd "$(dirname "$0")/.." && pwd)"
# Build PC: set OPS_PC (user@host), OPS_PC_KEY (ssh key) and OPS_PC_DIR (build folder on the PC) in the
# environment or in ~/.config/opsbar-dev.env (see tools/dev.env.example).
[ -f "$HOME/.config/opsbar-dev.env" ] && . "$HOME/.config/opsbar-dev.env"
: "${OPS_PC:?set OPS_PC (see tools/dev.env.example)}"; : "${OPS_PC_KEY:=$HOME/.ssh/id_ed25519}"; : "${OPS_PC_DIR:?set OPS_PC_DIR}"
PC="$OPS_PC"; KEY="$OPS_PC_KEY"; DEST="$OPS_PC_DIR"
ssh -i $KEY $PC "powershell -Command \"New-Item -ItemType Directory -Force '$DEST' | Out-Null; Remove-Item -Recurse -Force '$DEST/src' -ErrorAction SilentlyContinue\"" >/dev/null 2>&1 || true
scp -q -r -i $KEY "$HERE/src" "$PC:$DEST/"
ssh -i $KEY $PC "powershell -Command \"cd '$DEST/src/OpsBar'; dotnet build -c ${1:-Release} -nologo -v q 2>&1 | Select-Object -Last 25\"" 2>&1 | grep -v -e 'post-quantum' -e 'store now' -e 'may need to be upgraded'
