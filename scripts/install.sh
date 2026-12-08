#!/usr/bin/env bash
set -euo pipefail

# Installer & dependency checker for LinuxComputerUse.McpServer (Hyprland & X11)
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
INSTALL_DIR="${HOME}/.local/bin"

ARCH="$(uname -m)"
case "${ARCH}" in
  x86_64)  RID="linux-x64" ;;
  aarch64) RID="linux-arm64" ;;
  *)       echo "Unsupported architecture: ${ARCH}"; exit 1 ;;
esac

# Detect session type
if [[ -n "${HYPRLAND_INSTANCE_SIGNATURE:-}" ]]; then
  SESSION="hyprland"
elif [[ -n "${DISPLAY:-}" ]]; then
  SESSION="x11"
else
  SESSION="unknown"
fi

echo "==> Detected Linux session: ${SESSION} (${RID})"

check_tool() {
  local tool="$1"
  if command -v "${tool}" >/dev/null 2>&1; then
    echo "  [OK]      ${tool}"
    return 0
  else
    echo "  [MISSING] ${tool}"
    return 1
  fi
}

echo "==> Checking runtime dependencies..."
MISSING=0
if [[ "${SESSION}" == "hyprland" ]]; then
  check_tool hyprctl || MISSING=1
  check_tool grim    || MISSING=1
  check_tool ydotool || MISSING=1
  check_tool wtype   || true
else
  check_tool wmctrl  || MISSING=1
  check_tool xdotool || MISSING=1
  check_tool maim    || check_tool import || MISSING=1
fi

check_tool python3 || true

if [[ "${MISSING}" -ne 0 ]]; then
  echo ""
  echo "Some required tools are missing. Install them for your distro:"
  if [[ "${SESSION}" == "hyprland" ]]; then
    echo "  Arch Linux:    sudo pacman -S grim ydotool wtype gtk-layer-shell python-gobject python-cairo"
    echo "  Debian/Ubuntu: sudo apt install grim ydotool wtype libgtk-layer-shell0 python3-gi python3-cairo gir1.2-atspi-2.0"
    echo "  Fedora:        sudo dnf install grim ydotool wtype gtk-layer-shell python3-gobject python3-cairo at-spi2-core"
    echo "  Note: Enable ydotoold daemon: systemctl --user enable --now ydotool"
  else
    echo "  Arch Linux:    sudo pacman -S wmctrl xdotool maim xorg-xprop python-gobject python-cairo"
    echo "  Debian/Ubuntu: sudo apt install wmctrl xdotool maim x11-utils python3-gi python3-cairo gir1.2-atspi-2.0"
    echo "  Fedora:        sudo dnf install wmctrl xdotool maim xprop python3-gobject python3-cairo at-spi2-core"
  fi
  echo ""
fi

echo "==> Building and installing LinuxComputerUse.McpServer..."
bash "${SCRIPT_DIR}/publish-linux.sh" "${RID}" Release

mkdir -p "${INSTALL_DIR}"
cp "${REPO_ROOT}/artifacts/${RID}/LinuxComputerUse.McpServer" "${INSTALL_DIR}/LinuxComputerUse.McpServer"
chmod +x "${INSTALL_DIR}/LinuxComputerUse.McpServer"

echo "==> Installed to ${INSTALL_DIR}/LinuxComputerUse.McpServer"
echo "    Add it to your MCP client config as:"
echo "    { \"command\": \"${INSTALL_DIR}/LinuxComputerUse.McpServer\", \"args\": [] }"
