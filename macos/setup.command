#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"

if [[ "$(uname -s)" != Darwin ]]; then
    echo "Этот установщик предназначен для macOS." >&2
    exit 1
fi

if ! command -v python3 >/dev/null || ! python3 -c 'import sys, tkinter; assert sys.version_info >= (3, 10)' 2>/dev/null; then
    echo "Установите Python 3.10+ с Tkinter с https://www.python.org/downloads/macos/" >&2
    exit 1
fi

tag=b13007
case "$(uname -m)" in
    arm64) arch=arm64; sha=0b1f700ab0f40d4f147078c601a772503c4b70c02e93bff38b697917c6bbb60d ;;
    x86_64)
        if [[ "$(sysctl -n sysctl.proc_translated 2>/dev/null || true)" == 1 ]]; then
            echo "На Apple Silicon откройте Terminal без Rosetta и повторите установку." >&2
            exit 1
        fi
        arch=x64; sha=4134c6a57a80dedef50fb1f8e0dbd38f21253dd30b52dfe20ce272b29b78ff79 ;;
    *) echo "Архитектура Mac не поддерживается." >&2; exit 1 ;;
esac
mkdir -p models runtime
dest="runtime/${tag}-${arch}"
if [[ ! -x "$dest/llama-server" ]] || ! "$dest/llama-server" --version; then
    if [[ -e "$dest" ]]; then
        echo "Удалите или переименуйте неполную установку $dest и повторите." >&2
        exit 1
    fi
    stage="$(mktemp -d "$PWD/runtime/.install.XXXXXXXX")"
    trap 'rm -rf -- "$stage"' EXIT
    archive="llama-$tag-bin-macos-$arch.tar.gz"
    curl --fail --location --proto '=https' --proto-redir '=https' --retry 2 --output "$stage/$archive" \
        "https://github.com/ggml-org/llama.cpp/releases/download/$tag/$archive"
    printf '%s  %s\n' "$sha" "$stage/$archive" | shasum -a 256 -c -
    tar -xf "$stage/$archive" -C "$stage"
    server="$(find "$stage" -type f -name llama-server -print | head -n 1)"
    [[ -n "$server" && -x "$server" ]]
    "$server" --version
    install_dir="$(dirname "$server")"
    if [[ "$install_dir" == "$stage" ]]; then
        rm -- "$stage/$archive"
    fi
    mv -- "$install_dir" "$dest"
fi
printf 'Движок готов. Добавьте свой GGUF и откройте start.command.\n'
