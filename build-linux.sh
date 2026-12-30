#!/usr/bin/env bash
#
# Compile le module UDR « html_clean » pour Linux (NativeAOT) et l'installe dans
# les kits Firebird de FbExpert.
#
#   sudo bash build-linux.sh
#   sudo bash build-linux.sh --kits 5.0,6.0
#   bash build-linux.sh --no-install
#
# NativeAOT ne se compile pas depuis Windows vers Linux (cross-OS non pris en
# charge) : ce script doit être exécuté sur la machine Linux cible.
#
set -Eeuo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
KITS="5.0"
DATA_DIR="/var/lib/fbexpert"
TARGET=""
INSTALL=1
INSTALL_DEPS=0

die() { printf 'ERREUR : %s\n' "$*" >&2; exit 1; }
log() { printf '\033[1;34m[udr]\033[0m %s\n' "$*"; }
ok()  { printf '\033[1;32m[udr]\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33m[udr]\033[0m %s\n' "$*"; }

usage() {
    sed -n '2,/^set -Eeuo pipefail/p' "${BASH_SOURCE[0]}" | sed '$d' | sed 's/^# \{0,1\}//'
}

while [ $# -gt 0 ]; do
    case "$1" in
        --kit)        [ $# -ge 2 ] || die "valeur manquante pour --kit"; KITS="$2"; shift 2 ;;
        --kit=*)      KITS="${1#*=}"; shift ;;
        --kits)       [ $# -ge 2 ] || die "valeur manquante pour --kits"; KITS="$2"; shift 2 ;;
        --kits=*)     KITS="${1#*=}"; shift ;;
        --data-dir)   [ $# -ge 2 ] || die "valeur manquante pour --data-dir"; DATA_DIR="$2"; shift 2 ;;
        --data-dir=*) DATA_DIR="${1#*=}"; shift ;;
        --target)     [ $# -ge 2 ] || die "valeur manquante pour --target"; TARGET="$2"; shift 2 ;;
        --target=*)   TARGET="${1#*=}"; shift ;;
        --no-install) INSTALL=0; shift ;;
        --install-deps) INSTALL_DEPS=1; shift ;;
        -h|--help)    usage; exit 0 ;;
        *) die "option inconnue : $1 (--help pour l'aide)" ;;
    esac
done

KITS="$(printf '%s' "$KITS" | tr ',' ' ')"

command -v dotnet >/dev/null 2>&1 \
    || die "SDK .NET introuvable. Installez dotnet-sdk-10.0 (ou relancez avec --install-deps)."

DOTNET_MAJOR="$(dotnet --version | cut -d. -f1)"
[ "$DOTNET_MAJOR" -ge 10 ] \
    || die "SDK .NET 10 requis (détecté : $(dotnet --version))."

if [ "$INSTALL_DEPS" -eq 1 ]; then
    command -v dnf >/dev/null 2>&1 || die "dnf introuvable : installez clang et zlib-devel manuellement."
    log "Installation des prérequis (clang, zlib-devel, dotnet-sdk-10.0)..."
    dnf install -y clang zlib-devel dotnet-sdk-10.0
fi

command -v clang >/dev/null 2>&1 \
    || warn "clang introuvable : NativeAOT en a besoin (dnf install clang zlib-devel)."

log "Publication NativeAOT linux-x64..."
dotnet publish "$SCRIPT_DIR/FbExpert.Udr.Html.csproj" -c Release -r linux-x64 -v minimal

MODULE="$SCRIPT_DIR/bin/Release/net10.0/linux-x64/publish/FbExpertUdrHtml.so"
[ -f "$MODULE" ] || die "Module introuvable après publication : $MODULE"
ok "Module : $MODULE ($(stat -c %s "$MODULE") octets)"

if [ "$INSTALL" -eq 0 ]; then
    exit 0
fi

install_one() {
    local destination="$1"
    mkdir -p "$destination"
    install -m 0755 "$MODULE" "$destination/FbExpertUdrHtml.so"

    if [ "$(id -u)" -eq 0 ] && id fbexpert >/dev/null 2>&1; then
        chown fbexpert:fbexpert "$destination/FbExpertUdrHtml.so"
    fi

    ok "Installé : $destination/FbExpertUdrHtml.so"
}

if [ -n "$TARGET" ]; then
    install_one "$TARGET"
else
    for kit in $KITS; do
        install_one "$DATA_DIR/engines/$kit/plugins/udr"
    done
fi

cat <<'EOF'

Déclaration SQL (une fois par base) :

  CREATE OR ALTER FUNCTION HTML_CLEAN (
      HTML BLOB SUB_TYPE TEXT CHARACTER SET UTF8,
      SUPPRESS_IMG     BOOLEAN DEFAULT FALSE,
      SUPPRESS_LINK    BOOLEAN DEFAULT FALSE,
      SUPPRESS_TABLE   BOOLEAN DEFAULT FALSE,
      SUPPRESS_LIST    BOOLEAN DEFAULT FALSE,
      SUPPRESS_HEADING BOOLEAN DEFAULT FALSE,
      SOURCE_CHARSET   VARCHAR(31) CHARACTER SET UTF8 DEFAULT 'UTF8',
      TARGET_CHARSET   VARCHAR(31) CHARACTER SET UTF8 DEFAULT 'UTF8',
      TEXT_ONLY        BOOLEAN DEFAULT FALSE)
  RETURNS BLOB SUB_TYPE TEXT CHARACTER SET UTF8
  EXTERNAL NAME 'FbExpertUdrHtml!html_clean'
  ENGINE udr;

La page /udr de FbExpert installe, vérifie (architecture, symbole
firebird_udr_plugin) et teste aussi le module.
EOF
