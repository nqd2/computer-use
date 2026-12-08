#!/usr/bin/env bash
set -euo pipefail

# Build self-contained LinuxComputerUse.McpServer binary for linux-x64 (or linux-arm64)
RID="${1:-linux-x64}"
CONFIG="${2:-Release}"
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
PROJECT="${REPO_ROOT}/src/LinuxComputerUse.McpServer/LinuxComputerUse.McpServer.csproj"
OUT_DIR="${REPO_ROOT}/artifacts/${RID}"

echo "==> Publishing LinuxComputerUse.McpServer (${CONFIG}, ${RID})..."
dotnet publish "${PROJECT}" \
  -c "${CONFIG}" \
  -r "${RID}" \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -o "${OUT_DIR}"

chmod +x "${OUT_DIR}/LinuxComputerUse.McpServer"
echo "==> Done! Binary written to: ${OUT_DIR}/LinuxComputerUse.McpServer"
