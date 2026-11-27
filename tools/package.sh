#!/bin/bash
# Build a Release on the Windows PC and pack it as dist/OPSBar-<version>.zip (OPSBar.exe + WebView2 dlls, no .pdb).
# Users unzip anywhere and run OPSBar.exe -> the setup window installs it.
set -e
HERE="$(cd "$(dirname "$0")/.." && pwd)"
# Build PC: set OPS_PC (user@host), OPS_PC_KEY (ssh key) and OPS_PC_DIR (build folder on the PC) in the
# environment or in ~/.config/opsbar-dev.env (see tools/dev.env.example).
[ -f "$HOME/.config/opsbar-dev.env" ] && . "$HOME/.config/opsbar-dev.env"
: "${OPS_PC:?set OPS_PC (see tools/dev.env.example)}"; : "${OPS_PC_KEY:=$HOME/.ssh/id_ed25519}"; : "${OPS_PC_DIR:?set OPS_PC_DIR}"
PC="$OPS_PC"; KEY="$OPS_PC_KEY"; SRC="$OPS_PC_DIR"
VER=$(grep -oP '(?<=<Version>)[^<]+' "$HERE/src/OpsBar/OpsBar.csproj")
bash "$HERE/tools/build-on-pc.sh" Release | grep -E "error|succeeded"
Q() { grep -v -e 'post-quantum' -e 'store now' -e 'may need to be upgraded' || true; }
ssh -i $KEY $PC "powershell -Command \"\$o='$SRC/dist'; Remove-Item -Recurse -Force \$o -EA 0; New-Item -ItemType Directory \$o | Out-Null; \$s='$SRC/stage/OPSBar'; Remove-Item -Recurse -Force '$SRC/stage' -EA 0; New-Item -ItemType Directory \$s -Force | Out-Null; Copy-Item -Recurse '$SRC/src/OpsBar/bin/Release/net48/*' \$s; Get-ChildItem \$s -Recurse -Include *.pdb,portable,portable.txt | Remove-Item; Compress-Archive -Path \$s -DestinationPath \$o/OPSBar-$VER.zip\"" 2>&1 | Q
mkdir -p "$HERE/dist"; scp -q -i $KEY "$PC:$SRC/dist/OPSBar-$VER.zip" "$HERE/dist/" 2>&1 | Q
ls -la "$HERE/dist/OPSBar-$VER.zip"; sha256sum "$HERE/dist/OPSBar-$VER.zip"
