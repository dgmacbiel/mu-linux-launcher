#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DIST_DIR="$SCRIPT_DIR/dist"
NUGET_CACHE="${NUGET_CACHE:-/tmp/mulinux-nuget}"
TOOLS_CACHE="${TOOLS_CACHE:-/tmp/mulinux-tools}"
APPIMAGETOOL_CACHE="$TOOLS_CACHE/appimagetool-x86_64.AppImage"
APPIMAGE_DOCKER_IMAGE="${APPIMAGE_DOCKER_IMAGE:-mulinux-appimagetool:bookworm}"
UID_HOST="$(id -u)"
GID_HOST="$(id -g)"
APPDIR="$SCRIPT_DIR/MuLinux.AppDir"

cleanup() {
  rm -rf "$APPDIR" "$DIST_DIR"/*.new
}
trap cleanup EXIT

mkdir -p "$DIST_DIR" "$NUGET_CACHE" "$TOOLS_CACHE"

echo "=== Compilando MuLinuxLauncher (win-x64 + linux-x64) via Docker ==="
docker run --rm \
  -e DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  -e NUGET_PACKAGES=/nuget \
  -v "$NUGET_CACHE:/nuget" \
  -v "$SCRIPT_DIR:/src" \
  -w /src \
  mcr.microsoft.com/dotnet/sdk:8.0 \
  bash -lc "
    set -euo pipefail
    dotnet publish MuLinuxLauncher.csproj -c Release -r win-x64 --self-contained true \
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
      -o /src/dist/win-x64
    dotnet publish MuLinuxLauncher.csproj -c Release -r linux-x64 --self-contained true \
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
      -o /src/dist/linux-x64

    cp /src/dist/win-x64/MuLinuxLauncher.exe /src/dist/MuLinux-win-x64.exe.new
    chown ${UID_HOST}:${GID_HOST} /src/dist/MuLinux-win-x64.exe.new
    mv -f /src/dist/MuLinux-win-x64.exe.new /src/dist/MuLinux-win-x64.exe

    cp /src/dist/linux-x64/MuLinuxLauncher /src/dist/MuLinux-linux-x64.new
    chmod +x /src/dist/MuLinux-linux-x64.new
    chown ${UID_HOST}:${GID_HOST} /src/dist/MuLinux-linux-x64.new
    mv -f /src/dist/MuLinux-linux-x64.new /src/dist/MuLinux-linux-x64

    chown -R ${UID_HOST}:${GID_HOST} /src/bin /src/obj /src/dist/win-x64 /src/dist/linux-x64
  "

echo "=== Empacotando AppImage (x86_64) ==="
rm -rf "$APPDIR"
mkdir -p "$APPDIR/usr/bin" "$APPDIR/usr/share/icons/hicolor/256x256/apps"
cp "$DIST_DIR/linux-x64/MuLinuxLauncher" "$APPDIR/usr/bin/MuLinuxLauncher"
chmod +x "$APPDIR/usr/bin/MuLinuxLauncher"
cp "$SCRIPT_DIR/Assets/app-icon.png" "$APPDIR/mulinux.png"
cp "$SCRIPT_DIR/Assets/app-icon.png" "$APPDIR/.DirIcon"
cp "$SCRIPT_DIR/Assets/app-icon.png" "$APPDIR/usr/share/icons/hicolor/256x256/apps/mulinux.png"

cat > "$APPDIR/mulinux.desktop" <<'DESK'
[Desktop Entry]
Type=Application
Name=Mu Linux
Comment=Launcher oficial do Mu Linux (Season 6 OpenMU)
Exec=MuLinuxLauncher
Icon=mulinux
Categories=Game;
Terminal=false
DESK

cat > "$APPDIR/AppRun" <<'RUN'
#!/usr/bin/env bash
HERE="$(dirname "$(readlink -f "${0}")")"
exec "$HERE/usr/bin/MuLinuxLauncher" "$@"
RUN
chmod +x "$APPDIR/AppRun"

if [[ ! -s "$APPIMAGETOOL_CACHE" ]]; then
  echo "Baixando appimagetool para cache em $APPIMAGETOOL_CACHE..."
  curl -fsSL -o "${APPIMAGETOOL_CACHE}.tmp" \
    https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage
  chmod +x "${APPIMAGETOOL_CACHE}.tmp"
  mv -f "${APPIMAGETOOL_CACHE}.tmp" "$APPIMAGETOOL_CACHE"
fi

if ! docker image inspect "$APPIMAGE_DOCKER_IMAGE" >/dev/null 2>&1; then
  echo "Criando imagem Docker local em cache ($APPIMAGE_DOCKER_IMAGE)..."
  docker build -q -t "$APPIMAGE_DOCKER_IMAGE" - <<'DOCKERFILE'
FROM debian:bookworm-slim
RUN apt-get update -qq \
 && apt-get install -y -qq --no-install-recommends squashfs-tools file ca-certificates \
 && apt-get clean
DOCKERFILE
fi

docker run --rm \
  -v "$SCRIPT_DIR:/src" \
  -v "$APPIMAGETOOL_CACHE:/usr/local/bin/appimagetool:ro" \
  -w /src \
  "$APPIMAGE_DOCKER_IMAGE" \
  bash -lc "
    set -euo pipefail
    ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 /usr/local/bin/appimagetool /src/MuLinux.AppDir /src/dist/MuLinux-x86_64.AppImage.new
    chmod +x /src/dist/MuLinux-x86_64.AppImage.new
    chown ${UID_HOST}:${GID_HOST} /src/dist/MuLinux-x86_64.AppImage.new
    mv -f /src/dist/MuLinux-x86_64.AppImage.new /src/dist/MuLinux-x86_64.AppImage
  "

echo "=== Artefatos gerados ==="
ls -lh "$DIST_DIR/MuLinux-win-x64.exe" "$DIST_DIR/MuLinux-linux-x64" "$DIST_DIR/MuLinux-x86_64.AppImage"
echo "=== SHA-256 ==="
sha256sum "$DIST_DIR/MuLinux-win-x64.exe" "$DIST_DIR/MuLinux-linux-x64" "$DIST_DIR/MuLinux-x86_64.AppImage"
