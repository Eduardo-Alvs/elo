#!/bin/sh
# Empacota o Elo para Linux a partir dos binários publicados em dist/linux-<arch>/elo.
# Gera em dist/: Elo-Linux-<arch>.deb, Elo-Linux-<arch>.AppImage, Elo-Linux-<arch>.tar.gz
# e Elo-Importador-Linux-<arch>.AppImage (o mesmo binário, aberto com --importar).
# Uso (no Linux ou no WSL):  sh packaging/linux/package.sh <versão> [x64 arm64]
set -eu
VERSION="$1"; shift
ARCHS="${*:-x64 arm64}"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
DIST="$ROOT/dist"
PKG="$ROOT/packaging/linux"
TOOLS="$ROOT/packaging/.tools"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
mkdir -p "$TOOLS"

for ARCH in $ARCHS; do
    case "$ARCH" in
        x64)   DEB_ARCH=amd64; AI_ARCH=x86_64 ;;
        arm64) DEB_ARCH=arm64; AI_ARCH=aarch64 ;;
        *) echo "arquitetura desconhecida: $ARCH"; exit 1 ;;
    esac
    BIN="$DIST/linux-$ARCH/elo"
    [ -f "$BIN" ] || { echo "faltando $BIN (rode build-linux.ps1)"; exit 1; }
    echo "=== Linux $ARCH ==="

    # ---------- .deb ----------
    D="$WORK/deb-$ARCH"
    mkdir -p "$D/DEBIAN" "$D/opt/elo" "$D/usr/bin" "$D/usr/share/applications" "$D/usr/share/icons/hicolor/256x256/apps"
    install -m 755 "$BIN" "$D/opt/elo/elo"
    ln -s /opt/elo/elo "$D/usr/bin/elo"
    printf '#!/bin/sh\nexec /opt/elo/elo --importar "$@"\n' > "$D/usr/bin/elo-importador"
    chmod 755 "$D/usr/bin/elo-importador"
    install -m 644 "$PKG/elo.desktop" "$D/usr/share/applications/elo.desktop"
    install -m 644 "$PKG/elo-importador.desktop" "$D/usr/share/applications/elo-importador.desktop"
    install -m 644 "$PKG/elo.png" "$D/usr/share/icons/hicolor/256x256/apps/elo.png"
    SIZE=$(du -sk "$D" | cut -f1)
    cat > "$D/DEBIAN/control" <<CONTROL
Package: elo
Version: $VERSION
Section: net
Priority: optional
Architecture: $DEB_ARCH
Installed-Size: $SIZE
Depends: libfontconfig1, libx11-6, libice6, libsm6
Recommends: remmina
Maintainer: Elo <noreply@github.com>
Homepage: https://github.com/Eduardo-Alvs/elo
Description: Acesso remoto por AnyDesk, RustDesk, TeamViewer e RDP
 Cole o ID que o cliente mandou, clique em um app e, se nao for ele,
 tente o proximo. Lembra qual aplicativo cada cliente usa e organiza
 as maquinas em abas.
CONTROL
    dpkg-deb --root-owner-group --build "$D" "$DIST/Elo-Linux-$ARCH.deb" >/dev/null

    # ---------- .tar.gz ----------
    T="$WORK/tar-$ARCH/elo"
    mkdir -p "$T"
    install -m 755 "$BIN" "$T/elo"
    cp "$PKG/elo.desktop" "$PKG/elo.png" "$T/"
    printf '#!/bin/sh\nexec "$(dirname "$(readlink -f "$0")")/elo" --importar "$@"\n' > "$T/elo-importador"
    chmod 755 "$T/elo-importador"
    tar -C "$WORK/tar-$ARCH" -czf "$DIST/Elo-Linux-$ARCH.tar.gz" elo

    # ---------- AppImage (Elo e Importador) ----------
    make_appdir() { # $1 = pasta, $2 = arquivo .desktop, $3 = argumentos extras
        mkdir -p "$1/usr/bin"
        install -m 755 "$BIN" "$1/usr/bin/elo"
        cp "$PKG/$2" "$1/$2"
        cp "$PKG/elo.png" "$1/elo.png"
        printf '#!/bin/sh\nexec "$(dirname "$(readlink -f "$0")")/usr/bin/elo" %s"$@"\n' "$3" > "$1/AppRun"
        chmod +x "$1/AppRun"
    }
    A="$WORK/Elo-$ARCH.AppDir"
    I="$WORK/Elo-Importador-$ARCH.AppDir"
    make_appdir "$A" elo.desktop ""
    make_appdir "$I" elo-importador.desktop "--importar "
    if [ ! -x "$TOOLS/appimagetool/AppRun" ]; then
        curl -fsSL -o "$TOOLS/appimagetool.AppImage" \
            https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage
        chmod +x "$TOOLS/appimagetool.AppImage"
        (cd "$TOOLS" && ./appimagetool.AppImage --appimage-extract >/dev/null && rm -rf appimagetool && mv squashfs-root appimagetool)
    fi
    RUNTIME="$TOOLS/runtime-$AI_ARCH"
    [ -f "$RUNTIME" ] || curl -fsSL -o "$RUNTIME" \
        "https://github.com/AppImage/type2-runtime/releases/download/continuous/runtime-$AI_ARCH"
    ARCH=$AI_ARCH "$TOOLS/appimagetool/AppRun" --no-appstream --runtime-file "$RUNTIME" "$A" "$DIST/Elo-Linux-$ARCH.AppImage" >/dev/null 2>&1
    ARCH=$AI_ARCH "$TOOLS/appimagetool/AppRun" --no-appstream --runtime-file "$RUNTIME" "$I" "$DIST/Elo-Importador-Linux-$ARCH.AppImage" >/dev/null 2>&1
    chmod +x "$DIST/Elo-Linux-$ARCH.AppImage" "$DIST/Elo-Importador-Linux-$ARCH.AppImage"
done

ls -la "$DIST"/Elo-Linux-* "$DIST"/Elo-Importador-Linux-*
