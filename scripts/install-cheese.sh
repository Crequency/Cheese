#!/usr/bin/env sh
# First-install path for Cheese on Linux / macOS (and git-bash on Windows).
# Requires the .NET SDK selected by global.json (8.0.414+) and NuGet access.
# Usage: sh scripts/install-cheese.sh [--version 0.1.0] [--tool-path DIR] [--keep-output]
set -eu

VERSION="${CHEESE_VERSION:-0.1.0}"
TOOL_PATH="${CHEESE_TOOL_PATH:-$HOME/.cheese-tool}"
KEEP_OUTPUT=0

while [ "$#" -gt 0 ]; do
  case "$1" in
    --version) VERSION="$2"; shift 2 ;;
    --tool-path|--install-dir) TOOL_PATH="$2"; shift 2 ;;
    --keep-output) KEEP_OUTPUT=1; shift ;;
    *) echo "[cheese-install] unknown argument: $1" >&2; exit 2 ;;
  esac
done

if ! printf '%s' "$VERSION" | grep -Eq '^[0-9]+[.][0-9]+[.][0-9]+([.][0-9]+)?$'; then
  echo "[cheese-install] version must be numeric such as 0.1.0 or 0.1.0.0 (got '$VERSION')" >&2
  exit 2
fi

ROOT="$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)"
PROJECT="$ROOT/Cheese/Cheese.csproj"
if [ ! -f "$PROJECT" ]; then
  echo "[cheese-install] Cheese.csproj not found under $ROOT" >&2
  exit 2
fi

if ! command -v dotnet >/dev/null 2>&1; then
  echo '[cheese-install] .NET SDK 8.0.414+ is required. Install it from https://dotnet.microsoft.com/download/dotnet/8.0 and re-run.' >&2
  exit 3
fi

if ! SDK_VERSION="$(cd "$ROOT" && dotnet --version)"; then
  echo '[cheese-install] dotnet --version failed' >&2
  exit 3
fi
echo "[cheese-install] SDK selected by global.json: $SDK_VERSION"

if [ -x "$TOOL_PATH/cheese" ]; then
  INSTALLED="$("$TOOL_PATH/cheese" --version 2>&1 || true)"
  case "$INSTALLED" in
    "$VERSION"|"$VERSION"+*) echo "[cheese-install] $TOOL_PATH/cheese already reports $VERSION; nothing to do."; exit 0 ;;
  esac
fi

OUT="$(mktemp -d)"
if [ "$KEEP_OUTPUT" -ne 1 ]; then
  trap 'rm -rf "$OUT"' EXIT INT TERM
fi

echo "[cheese-install] building Cheese $VERSION from $ROOT"
# GeneratePackageOnBuild=true means `dotnet pack` alone does not rerun the build; build explicitly first.
(cd "$ROOT" && dotnet build "$PROJECT" -c Release "-p:CheeseVersion=$VERSION" -m:4) || { echo '[cheese-install] dotnet build failed' >&2; exit 4; }
echo "[cheese-install] packing Cheese $VERSION"
(cd "$ROOT" && dotnet pack "$PROJECT" -c Release "-p:CheeseVersion=$VERSION" -o "$OUT" --no-build) || { echo '[cheese-install] dotnet pack failed' >&2; exit 4; }

if [ -x "$TOOL_PATH/cheese" ]; then
  dotnet tool update cheese --tool-path "$TOOL_PATH" --version "$VERSION" --add-source "$OUT" || { echo '[cheese-install] dotnet tool update failed' >&2; exit 4; }
else
  dotnet tool install cheese --tool-path "$TOOL_PATH" --version "$VERSION" --add-source "$OUT" || { echo '[cheese-install] dotnet tool install failed' >&2; exit 4; }
fi

if [ ! -x "$TOOL_PATH/cheese" ]; then
  echo "[cheese-install] installation finished but $TOOL_PATH/cheese was not found" >&2
  exit 4
fi

REPORTED="$("$TOOL_PATH/cheese" --version 2>&1 || true)"
echo "$REPORTED"
case "$REPORTED" in
  "$VERSION"|"$VERSION"+*|"Cheese $VERSION"|"Cheese $VERSION"+*) ;;
  *) echo "[cheese-install] installed tool reports '$REPORTED' instead of $VERSION" >&2; exit 4 ;;
esac
echo "[cheese-install] installed: $TOOL_PATH/cheese"
echo "[cheese-install] add to PATH: export PATH=\"$TOOL_PATH:\$PATH\""
