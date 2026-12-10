#!/bin/bash
# プレイヤービルドのコンパイル確認。全 UPM パッケージを参照する sandbox を
# 開いてプレイヤービルドを行い、実行時アセンブリがプレイヤー向けに通ることと、
# プロジェクトを開く段階でエディタ向けアセンブリが通ることをまとめて確認する。
# エディタ内テストだけではプレイヤー専用のコンパイル失敗を拾えないため、その穴を埋める。
# 使い方: tools/check-player-build.sh（Unity の場所は UNITY_BIN で上書きできる）
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -u
cd "$(dirname "$0")/.." || exit 1

UNITY_BIN=${UNITY_BIN:-}
if [ -z "$UNITY_BIN" ]; then
  if command -v Unity > /dev/null 2>&1; then
    UNITY_BIN=$(command -v Unity)
  else
    UNITY_BIN=$(ls -d "$HOME"/Unity/Hub/Editor/*/Editor/Unity 2> /dev/null | sort -V | tail -1)
  fi
fi
if [ -z "$UNITY_BIN" ] || [ ! -x "$UNITY_BIN" ]; then
  echo "check-player-build: Unity が見つからない。UNITY_BIN で場所を指定する"
  exit 1
fi

log=$(mktemp)
trap 'rm -f "$log"' EXIT
"$UNITY_BIN" -batchmode -nographics -quit -projectPath sandbox -executeMethod UnityKits.PlayerBuildCheck.Run -logFile "$log"
status=$?

if grep -q "error CS" "$log"; then
  echo "check-player-build: コンパイルエラーがある"
  grep "error CS" "$log" | head -20
  exit 1
fi
if [ "$status" -ne 0 ]; then
  echo "check-player-build: プレイヤービルドが失敗した（終了コード $status）"
  grep -E "PlayerBuildCheck|BuildFailed|Error building Player" "$log" | head -20
  exit 1
fi
grep "PlayerBuildCheck" "$log" | tail -1
echo "check-player-build: OK"
exit 0
