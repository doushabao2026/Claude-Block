#!/bin/sh
# Claude-Block - WSL-side installer.
#
# Driven by Claude-Block.exe; also runnable by hand:
#   wsl -u root -e bash /mnt/c/Users/<you>/AppData/Local/Claude-Block/install-wsl.sh enable-root
#   wsl         -e bash /mnt/c/Users/<you>/AppData/Local/Claude-Block/install-wsl.sh enable-user
#
# The wrapper (claude.wsl.sh) sits next to this file.

set -eu

HERE=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
SRC="$HERE/claude.wsl.sh"
STATE=/var/lib/claude-cn-gate
FLAG="$STATE/on"

if [ ! -f "$SRC" ]; then
    echo "wrapper source missing: $SRC" >&2
    exit 2
fi

install_wrapper() {
    dest="$1"
    mkdir -p "$(dirname "$dest")"
    install -m 0755 "$SRC" "$dest"
    # A CRLF shebang is fatal; normalise no matter how the file was written.
    sed -i 's/\r$//' "$dest"
    echo "installed $dest"
}

remove_wrapper() {
    dest="$1"
    if [ -e "$dest" ]; then
        rm -f "$dest"
        echo "removed $dest"
    else
        echo "absent $dest"
    fi
}

case "${1:-status}" in
    enable-root)
        [ "$(id -u)" -eq 0 ] || { echo "enable-root needs root" >&2; exit 2; }
        mkdir -p "$STATE"
        date -Iseconds > "$FLAG"
        install_wrapper /usr/local/sbin/claude
        ;;
    enable-user)
        install_wrapper "$HOME/.local/bin/claude"
        ;;
    disable-root)
        [ "$(id -u)" -eq 0 ] || { echo "disable-root needs root" >&2; exit 2; }
        rm -f "$FLAG"
        remove_wrapper /usr/local/sbin/claude
        ;;
    disable-user)
        remove_wrapper "$HOME/.local/bin/claude"
        ;;
    status)
        if [ -e "$FLAG" ]; then
            echo "flag:      ON  ($FLAG, $(cat "$FLAG" 2>/dev/null))"
        else
            echo "flag:      off ($FLAG)"
        fi
        for f in /usr/local/sbin/claude "$HOME/.local/bin/claude"; do
            if [ -e "$f" ]; then echo "wrapper:   present $f"; else echo "wrapper:   absent  $f"; fi
        done
        echo "real:      $(readlink -f /usr/local/bin/claude 2>/dev/null || echo none)"
        echo "resolves:  $(command -v claude 2>/dev/null || echo none)"
        ;;
    *)
        echo "usage: $0 enable-root|enable-user|disable-root|disable-user|status" >&2
        exit 2
        ;;
esac
