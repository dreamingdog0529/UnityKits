#!/bin/bash
# UI キャプチャの一括実行。Logging.UI の LogViewer、Debug.UI の DebugPanel、UnityKits.UI の
# サンプル相当ツリーを複数解像度で RenderTexture へ描画し、PNG を ui-captures 配下へ保存する。
# 実装者が PNG を目視して見た目と崩れを確認するための仕掛けで、Gemini の UI 作業ループからも使う。
# 使い方: tools/run-ui-captures.sh（Unity の場所は UNITY_BIN で、保存先は UI_CAPTURE_DIR で上書きできる）
#
# 描画にはグラフィックスデバイスが要るため -nographics は付けない。その代わり、サーバーの
# デスクトップセッション（DISPLAY=:0）の X を借りる。セッションにログインしていないと起動できない。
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
  echo "run-ui-captures: Unity が見つからない。UNITY_BIN で場所を指定する"
  exit 1
fi

uid=$(id -u)
export XDG_RUNTIME_DIR=${XDG_RUNTIME_DIR:-/run/user/$uid}
if [ -z "${DISPLAY:-}" ]; then
  for candidate in /tmp/.X11-unix/X0 /tmp/.X11-unix/X1; do
    if [ -S "$candidate" ]; then
      export DISPLAY=":${candidate##*X}"
      break
    fi
  done
fi
if [ -z "${XAUTHORITY:-}" ]; then
  for auth in /run/user/$uid/.mutter-Xwaylandauth.*; do
    if [ -f "$auth" ]; then
      export XAUTHORITY="$auth"
      break
    fi
  done
fi
if [ -z "${DISPLAY:-}" ]; then
  echo "run-ui-captures: X ディスプレイが見つからない。サーバーのデスクトップセッションへログインしてから実行する"
  exit 1
fi
echo "run-ui-captures: DISPLAY=$DISPLAY XAUTHORITY=${XAUTHORITY:-（なし）}"

output_dir=${UI_CAPTURE_DIR:-$(cd .. && pwd)/ui-captures}
log=$(mktemp)
trap 'rm -f "$log"' EXIT
"$UNITY_BIN" -batchmode -projectPath UnityKits.Unity -executeMethod UnityKits.UiCaptureRunner.Run -uiCaptureDir "$output_dir" -logFile "$log"
status=$?

if grep -q "error CS" "$log"; then
  echo "run-ui-captures: コンパイルエラーがある"
  grep "error CS" "$log" | head -20
  exit 1
fi
if [ "$status" -ne 0 ]; then
  echo "run-ui-captures: キャプチャが失敗した（終了コード $status）"
  grep -E "\[UiCapture\]|Exception" "$log" | head -20
  exit 1
fi
grep "\[UiCapture\]" "$log" | tail -3
echo "run-ui-captures: 生成された PNG"
find "$output_dir" -name "*.png" -printf "%s\t%p\n" | sort -k2
echo "run-ui-captures: OK"
exit 0
