#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DIST_DIR="$SCRIPT_DIR/dist"
NUGET_CACHE="${NUGET_CACHE:-/tmp/mulinux-nuget}"
UID_HOST="$(id -u)"
GID_HOST="$(id -g)"

mkdir -p "$DIST_DIR" "$NUGET_CACHE"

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
    set -e
    dotnet publish MuLinuxLauncher.csproj -c Release -r win-x64 --self-contained true \
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
      -o /src/dist/win-x64
    dotnet publish MuLinuxLauncher.csproj -c Release -r linux-x64 --self-contained true \
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
      -o /src/dist/linux-x64
    cp /src/dist/win-x64/MuLinuxLauncher.exe /src/dist/MuLinux-win-x64.exe
    cp /src/dist/linux-x64/MuLinuxLauncher /src/dist/MuLinux-linux-x64
    chmod +x /src/dist/MuLinux-linux-x64
    chown -R ${UID_HOST}:${GID_HOST} /src/bin /src/obj /src/dist
  "

echo "=== Empacotando AppImage (x86_64) ==="
APPDIR="$SCRIPT_DIR/MuLinux.AppDir"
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

docker run --rm \
  -v "$SCRIPT_DIR:/src" \
  -w /src \
  debian:bookworm-slim \
  bash -lc "
    set -e
    apt-get update -qq && apt-get install -y -qq curl ca-certificates squashfs-tools file >/dev/null
    curl -fsSL -o /usr/local/bin/appimagetool \
      https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage
    chmod +x /usr/local/bin/appimagetool
    ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 /usr/local/bin/appimagetool /src/MuLinux.AppDir /src/dist/MuLinux-x86_64.AppImage
    chmod +x /src/dist/MuLinux-x86_64.AppImage
    chown ${UID_HOST}:${GID_HOST} /src/dist/MuLinux-x86_64.AppImage
  "

rm -rf "$APPDIR"
ls -lh "$DIST_DIR/MuLinux-win-x64.exe" "$DIST_DIR/MuLinux-linux-x64" "$DIST_DIR/MuLinux-x86_64.AppImage"
