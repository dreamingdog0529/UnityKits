#!/bin/sh
# clone ごとに一度だけ実行する: Git フック（pre-commit・commit-msg）を有効化する。
set -eu
cd "$(dirname -- "$0")/.." || exit 1
if ! command -v dotnet > /dev/null 2>&1 && [ -x "${HOME:-}/dotnet/dotnet" ]; then
  export PATH="$HOME/dotnet:$PATH"
  export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/dotnet}"
fi
git config core.hooksPath .githooks
if ! command -v dotnet > /dev/null 2>&1; then
  echo "dotnet が PATH にありません。.NET SDK をインストールし、PATH を通してからコミットしてください。"
  exit 1
fi
echo "hooks を有効化しました (core.hooksPath=.githooks)"
