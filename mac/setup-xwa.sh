#!/usr/bin/env bash
# Set up X-Wing Alliance (your own GOG copy) on macOS with Wine.
# Usage: ./setup-xwa.sh /path/to/setup_star_wars_x-wing_alliance_*.exe
set -euo pipefail

INSTALLER="${1:-}"
PREFIX="${XWA_PREFIX:-$HOME/Games/xwa-prefix}"
LAUNCHER="$HOME/Games/X-Wing Alliance.command"

if [[ -z "$INSTALLER" || ! -f "$INSTALLER" ]]; then
  echo "Usage: $0 /path/to/GOG-installer.exe" >&2
  exit 1
fi

# 1. Rosetta on Apple Silicon
if [[ "$(uname -m)" == "arm64" ]] && ! /usr/bin/pgrep -q oahd; then
  echo "==> Installing Rosetta 2"
  softwareupdate --install-rosetta --agree-to-license
fi

# 2. Homebrew + Wine
if ! command -v brew >/dev/null; then
  echo "Homebrew is required: https://brew.sh" >&2
  exit 1
fi
if ! command -v wine >/dev/null; then
  echo "==> Installing Wine"
  brew install --cask wine-stable
  # Wine builds are unsigned; clear the quarantine flag so macOS will run them.
  xattr -dr com.apple.quarantine "/Applications/Wine Stable.app" 2>/dev/null || true
fi

# 3. Prefix
export WINEPREFIX="$PREFIX"
export WINEDEBUG=-all
mkdir -p "$PREFIX"
echo "==> Initialising Wine prefix at $PREFIX"
wineboot --init
wine reg add 'HKCU\Software\Wine\X11 Driver' /v GrabFullscreen /d Y /f >/dev/null 2>&1 || true

# 4. Install the game
echo "==> Running the installer (click through the installer window)"
wine "$INSTALLER"
wineserver --wait

# 5. Find the exe
EXE="$(find "$PREFIX/drive_c" -iname 'xwingalliance.exe' -print -quit)"
if [[ -z "$EXE" ]]; then
  echo "Couldn't find XWINGALLIANCE.EXE in the prefix. Did the install finish?" >&2
  exit 1
fi
GAMEDIR="$(dirname "$EXE")"
echo "==> Found game at $GAMEDIR"

# 6. Launcher
cat > "$LAUNCHER" <<EOF
#!/usr/bin/env bash
export WINEPREFIX="$PREFIX"
export WINEDEBUG=-all
cd "$GAMEDIR"
exec wine "$(basename "$EXE")"
EOF
chmod +x "$LAUNCHER"

echo "==> Done. Double-click: $LAUNCHER"
