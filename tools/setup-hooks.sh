#!/bin/sh
# clone ごとに一度だけ実行する: pre-commit フック（tools/lint.sh）を有効化する。
set -eu
cd "$(dirname -- "$0")/.." || exit 1
git config core.hooksPath .githooks
if ! command -v dotnet > /dev/null 2>&1; then
  echo "dotnet が PATH にありません。.NET SDK をインストールし、PATH を通してからコミットしてください。"
  exit 1
fi
echo "hooks を有効化しました (core.hooksPath=.githooks)"
