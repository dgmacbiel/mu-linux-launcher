#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

usage() {
  cat <<'EOF'
Uso:
  ./release.sh <versao> "<notas da versao>" [--dry-run] [--skip-build]

Exemplo:
  ./release.sh 1.3.5 "Correcao de acentos no auto-update Windows e limpeza de ambiente AppImage."

O que o script faz:
  1. Valida versao semver, branch main, working tree limpo e tag inexistente.
  2. Atualiza versao em MuLinuxLauncher.csproj, MainWindow.axaml e docs/index.html.
  3. Executa ./build.sh (a menos que --skip-build seja passado).
  4. Faz commit e push do bump de versao em main.
  5. Publica a GitHub Release v<versao> com os 3 binarios (marcada como Latest).
  6. Atualiza manifest.json com URLs versionadas (/releases/download/v<versao>/...) e SHA-256 reais.
  7. Faz commit e push do manifest.json e valida digests com a GitHub Release.
EOF
}

if [[ $# -lt 2 ]]; then
  usage
  exit 1
fi

RAW_VERSION="$1"
RELEASE_NOTES_INPUT="$2"
shift 2

DRY_RUN=false
SKIP_BUILD=false

while [[ $# -gt 0 ]]; do
  case "$1" in
    --dry-run) DRY_RUN=true ;;
    --skip-build) SKIP_BUILD=true ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Opcao desconhecida: $1" >&2; usage; exit 1 ;;
  esac
  shift
done

VERSION="${RAW_VERSION#v}"
VERSION="${VERSION#V}"
TAG="v${VERSION}"

if [[ ! "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "Erro: versao invalida '$RAW_VERSION'. Use o formato X.Y.Z (ex: 1.3.5)." >&2
  exit 1
fi

if [[ -z "${RELEASE_NOTES_INPUT// }" ]]; then
  echo "Erro: informe as notas da versao." >&2
  exit 1
fi

if [[ "$RELEASE_NOTES_INPUT" == "${TAG}:"* ]]; then
  FULL_NOTES="$RELEASE_NOTES_INPUT"
else
  FULL_NOTES="${TAG}: ${RELEASE_NOTES_INPUT}"
fi

for cmd in git python3 sha256sum gh; do
  if ! command -v "$cmd" >/dev/null 2>&1; then
    echo "Erro: comando obrigatorio nao encontrado: $cmd" >&2
    exit 1
  fi
done

BRANCH="$(git rev-parse --abbrev-ref HEAD)"
if [[ "$BRANCH" != "main" ]]; then
  echo "Erro: execute a release a partir da branch 'main' (atual: '$BRANCH')." >&2
  exit 1
fi

if [[ -n "$(git status --porcelain)" ]]; then
  echo "Erro: existem alteracoes nao commitadas no repositorio. Faca commit antes de rodar ./release.sh." >&2
  git status -s >&2
  exit 1
fi

if git rev-parse "$TAG" >/dev/null 2>&1; then
  echo "Erro: a tag local '$TAG' ja existe." >&2
  exit 1
fi

if [[ "$DRY_RUN" == "false" ]]; then
  gh auth status >/dev/null
  if gh release view "$TAG" >/dev/null 2>&1; then
    echo "Erro: a release '$TAG' ja existe no GitHub." >&2
    exit 1
  fi
fi

REPO_SLUG="$(gh repo view --json nameWithOwner -q .nameWithOwner 2>/dev/null || echo 'dgmacbiel/mu-linux-launcher')"
BASE_DOWNLOAD_URL="https://github.com/${REPO_SLUG}/releases/download/${TAG}"

if [[ "$DRY_RUN" == "true" ]]; then
  echo "=== DRY-RUN: Release ${TAG} (${REPO_SLUG}) ==="
  echo "Arquivos que seriam atualizados: MuLinuxLauncher.csproj, MainWindow.axaml, docs/index.html, manifest.json"
  echo "Build: $([[ "$SKIP_BUILD" == "true" ]] && echo 'pulado (--skip-build)' || echo './build.sh')"
  echo "URLs versionadas no manifest.json:"
  echo "  - ${BASE_DOWNLOAD_URL}/MuLinux-win-x64.exe"
  echo "  - ${BASE_DOWNLOAD_URL}/MuLinux-x86_64.AppImage"
  echo "  - ${BASE_DOWNLOAD_URL}/MuLinux-linux-x64"
  echo "Notas: ${FULL_NOTES}"
  exit 0
fi

echo "=== 1/6 Atualizando versao nos arquivos para ${VERSION} ==="
python3 - "$VERSION" <<'PY'
import re
import sys
from pathlib import Path

ver = sys.argv[1]

def update_file(path_str: str, replacements: list[tuple[str, str]]) -> None:
    p = Path(path_str)
    text = p.read_text(encoding="utf-8")
    for pattern, repl in replacements:
        new_text, count = re.subn(pattern, repl, text)
        if count == 0:
            raise SystemExit(f"Padrao nao encontrado em {path_str}: {pattern}")
        text = new_text
    p.write_text(text, encoding="utf-8")

update_file("MuLinuxLauncher.csproj", [
    (r"<Version>[0-9]+\.[0-9]+\.[0-9]+</Version>", f"<Version>{ver}</Version>"),
    (r"<AssemblyVersion>[0-9]+\.[0-9]+\.[0-9]+\.0</AssemblyVersion>", f"<AssemblyVersion>{ver}.0</AssemblyVersion>"),
    (r"<FileVersion>[0-9]+\.[0-9]+\.[0-9]+\.0</FileVersion>", f"<FileVersion>{ver}.0</FileVersion>"),
])

update_file("MainWindow.axaml", [
    (r'Text="AppImage v[0-9]+\.[0-9]+\.[0-9]+"', f'Text="AppImage v{ver}"'),
])

update_file("docs/index.html", [
    (r'styles\.css\?v=[0-9]+\.[0-9]+\.[0-9]+', f'styles.css?v={ver}'),
    (r'app\.js\?v=[0-9]+\.[0-9]+\.[0-9]+', f'app.js?v={ver}'),
    (r'>Launcher v[0-9]+\.[0-9]+\.[0-9]+<', f'>Launcher v{ver}<'),
])
PY

if [[ "$SKIP_BUILD" == "false" ]]; then
  echo "=== 2/6 Executando ./build.sh ==="
  ./build.sh
else
  echo "=== 2/6 Pulando build (--skip-build) ==="
fi

WIN_BIN="$SCRIPT_DIR/dist/MuLinux-win-x64.exe"
APPIMAGE_BIN="$SCRIPT_DIR/dist/MuLinux-x86_64.AppImage"
LINUX_BIN="$SCRIPT_DIR/dist/MuLinux-linux-x64"

for f in "$WIN_BIN" "$APPIMAGE_BIN" "$LINUX_BIN"; do
  if [[ ! -s "$f" ]]; then
    echo "Erro: artefato ausente ou vazio: $f" >&2
    exit 1
  fi
done

WIN_SHA="$(sha256sum "$WIN_BIN" | awk '{print $1}')"
APPIMAGE_SHA="$(sha256sum "$APPIMAGE_BIN" | awk '{print $1}')"
LINUX_SHA="$(sha256sum "$LINUX_BIN" | awk '{print $1}')"

echo "=== 3/6 Commit e push do bump de versao ==="
git add MuLinuxLauncher.csproj MainWindow.axaml docs/index.html
if ! git diff --cached --quiet; then
  git commit -m "Launcher ${TAG}: atualiza versao para release"
fi
git push origin main

echo "=== 4/6 Publicando GitHub Release ${TAG} ==="
gh release create "$TAG" \
  "$WIN_BIN" \
  "$APPIMAGE_BIN" \
  "$LINUX_BIN" \
  --title "Mu Linux Launcher ${TAG}" \
  --notes "$FULL_NOTES" \
  --latest

echo "=== 5/6 Atualizando manifest.json com URLs versionadas e SHA-256 ==="
python3 - "$VERSION" "$BASE_DOWNLOAD_URL" "$WIN_SHA" "$APPIMAGE_SHA" "$LINUX_SHA" "$FULL_NOTES" <<'PY'
import json
import sys
from pathlib import Path

ver, base_url, win_sha, appimage_sha, linux_sha, notes = sys.argv[1:7]
p = Path("manifest.json")
data = json.loads(p.read_text(encoding="utf-8"))

data["version"] = ver
data["windowsDownloadUrl"] = f"{base_url}/MuLinux-win-x64.exe"
data["linuxAppImageDownloadUrl"] = f"{base_url}/MuLinux-x86_64.AppImage"
data["linuxBinaryDownloadUrl"] = f"{base_url}/MuLinux-linux-x64"
data["windowsSha256"] = win_sha
data["linuxAppImageSha256"] = appimage_sha
data["linuxBinarySha256"] = linux_sha
data["releaseNotes"] = notes

p.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
PY

python3 -m json.tool manifest.json >/dev/null
git add manifest.json
git commit -m "manifest.json: atualiza para ${TAG} com URLs versionadas e SHA-256"
git push origin main

echo "=== 6/6 Conferindo digests publicados na GitHub Release ==="
gh release view "$TAG" --json tagName,assets --jq '{tag: .tagName, assets: [.assets[] | {name, size, digest}]}'
echo "Release ${TAG} concluida com sucesso!"
