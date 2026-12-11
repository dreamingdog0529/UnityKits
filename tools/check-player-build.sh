#!/bin/bash
# プレイヤービルドのコンパイル確認。全 UPM パッケージを参照する sandbox を
# 開いてプレイヤービルドを行い、実行時アセンブリがプレイヤー向けに通ることと、
# プロジェクトを開く段階でエディタ向けアセンブリが通ることをまとめて確認する。
# エディタ内テストだけではプレイヤー専用のコンパイル失敗を拾えないため、その穴を埋める。
# 使い方: tools/check-player-build.sh（Unity の場所は UNITY_BIN で上書きできる）
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -u
cd "$(dirname "$0")/.." || exit 1
source "tools/lib/resolve-unity.sh" || exit 1

unity_check_lockfile "sandbox" "check-player-build" || exit 1
unity_resolve_bin "sandbox" "check-player-build" || exit 1

log=$(mktemp) || exit 1
trap 'rm -f "$log"' EXIT
"$UNITY_RESOLVED_BIN" -batchmode -nographics -quit -projectPath sandbox -executeMethod UnityKits.Sandbox.Editor.PlayerBuildCheck.Run -logFile "$log"
status=$?

if grep -q "error CS" "$log"; then
  echo "check-player-build: コンパイルエラーがある" >&2
  grep "error CS" "$log" | head -20 >&2
  exit 1
fi
if [ "$status" -ne 0 ]; then
  echo "check-player-build: プレイヤービルドが失敗した（終了コード $status）" >&2
  grep -E "PlayerBuildCheck|BuildFailed|Error building Player" "$log" | head -20 >&2
  exit 1
fi
grep "PlayerBuildCheck" "$log" | tail -1
echo "check-player-build: OK"
exit 0
