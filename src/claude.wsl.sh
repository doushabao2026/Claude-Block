#!/bin/sh
# Claude-Block - WSL-side wrapper.
#
# Installed ahead of /usr/local/bin in PATH, in two places:
#   /usr/local/sbin/claude   (root shells and bare `wsl <cmd>`)
#   ~/.local/bin/claude      (first entry in an interactive PATH)
#
# The npm symlink at /usr/local/bin/claude is never touched, so
# `npm i -g @anthropic-ai/claude-code` cannot silently un-gate this.

FLAG=/var/lib/claude-cn-gate/on
REAL=/usr/local/bin/claude

if [ -e "$FLAG" ]; then
    printf '\033[33m[中国模式] Claude 已被禁用。\033[0m\n' >&2
    printf '要使用时请把身份切到「美国」（Claude-Block → 切到美国）。\n' >&2
    exit 1
fi

if [ ! -x "$REAL" ]; then
    printf 'claude: real binary not found at %s\n' "$REAL" >&2
    exit 127
fi

exec "$REAL" "$@"
