#!/bin/bash
# UnityKits UI キャプチャ CLI。
# Core の LogViewer、Debug.UI の DebugPanel、UnityKits.UI の UiShowcase を
# 指定した解像度（または全対象・全解像度）で RenderTexture へ描画し、PNG を保存する。
# 保存先規約: <output_dir>/<対象名>/<幅>x<高さ>.png（既定: ../ui-captures）
#
# 描画にはグラフィックスデバイスが要るため -nographics は付けない。その代わり、サーバーの
# デスクトップセッション（DISPLAY=:0 等）と XAUTHORITY を自動検出して利用する。
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -u
cd "$(dirname "$0")/.." || exit 1

DEFAULT_TARGETS=("LogViewer" "DebugPanel" "UiShowcase")
DEFAULT_RESOLUTIONS=("1920x1080" "1280x720" "1080x1920" "2560x1080")

usage() {
  cat <<'EOF'
使い方:
  tools/run-ui-captures.sh [オプション]

説明:
  対象画面と解像度を指定して UI キャプチャを実行する。
  オプションを省略した場合は全対象（3画面）×全既定解像度（4種）を撮影する。
  保存先規約: <output_dir>/<対象名>/<幅>x<高さ>.png

オプション:
  -t, --target <対象[,対象...]>
      撮影対象を指定する（カンマ区切り・複数回指定可）。
      指定可能: LogViewer, DebugPanel, UiShowcase, all（既定: all）
  -r, --resolution <幅x高さ[,幅x高さ...]>
      撮影解像度を指定する（カンマ区切り・複数回指定可）。
      既定プリセット: 1920x1080, 1280x720, 1080x1920, 2560x1080, all（既定: all）
      任意の正の整数 <幅>x<高さ> も指定可能。
  -o, --output-dir <ディレクトリ>
      PNG の保存先ルートディレクトリを指定する（既定: 環境変数 UI_CAPTURE_DIR または ../ui-captures）。
      --list
      利用可能な対象と既定解像度の一覧を表示して終了する。
  -h, --help
      このヘルプを表示して終了する。

環境変数:
  UNITY_BIN       Unity Editor 実行ファイルのパス
  UI_CAPTURE_DIR  既定の保存先ルートディレクトリ（-o / --output-dir が優先）
  DISPLAY         使用する X ディスプレイ（未設定時は自動検出）
  XAUTHORITY      使用する Xauthority ファイル（未設定時は自動検出）

終了コード:
  0  指定された全対象×全解像度の撮影・検査に成功
  1  いずれかの対象×解像度で撮影・レイアウト検査・描画検証に失敗
  2  コマンドライン引数または指定値（対象名・解像度形式）が不正
  3  実行環境の前提不足（Unity 実行ファイルまたは X ディスプレイ未検出）
  4  Unity コンパイルエラー、または撮影処理の開始前に Unity が異常終了

使用例:
  tools/run-ui-captures.sh
  tools/run-ui-captures.sh -t LogViewer -r 1920x1080
  tools/run-ui-captures.sh -t LogViewer,DebugPanel -r 1920x1080,1080x1920
  tools/run-ui-captures.sh --target UiShowcase --resolution all
EOF
}

list_presets() {
  echo "対象 (targets):"
  for t in "${DEFAULT_TARGETS[@]}"; do
    echo "  $t"
  done
  echo "既定解像度 (resolutions):"
  for r in "${DEFAULT_RESOLUTIONS[@]}"; do
    echo "  $r"
  done
}

declare -a selected_targets=()
declare -A seen_targets=()
declare -a selected_resolutions=()
declare -A seen_resolutions=()
output_dir=""

append_unique_target() {
  local name="$1"
  if [ -z "${seen_targets[$name]:-}" ]; then
    seen_targets["$name"]=1
    selected_targets+=("$name")
  fi
}

parse_target_arg() {
  local raw="$1"
  if [ -z "$raw" ]; then
    echo "run-ui-captures: --target に空の値が指定された" >&2
    exit 2
  fi
  local IFS=','
  local token lower
  for token in $raw; do
    token="${token#"${token%%[![:space:]]*}"}"
    token="${token%"${token##*[![:space:]]}"}"
    [ -z "$token" ] && continue
    lower=$(printf '%s' "$token" | tr '[:upper:]' '[:lower:]')
    case "$lower" in
      all)
        local t
        for t in "${DEFAULT_TARGETS[@]}"; do
          append_unique_target "$t"
        done
        ;;
      logviewer)
        append_unique_target "LogViewer"
        ;;
      debugpanel)
        append_unique_target "DebugPanel"
        ;;
      uishowcase)
        append_unique_target "UiShowcase"
        ;;
      *)
        echo "run-ui-captures: 未知の対象が指定された: '$token'（指定可能: LogViewer, DebugPanel, UiShowcase, all）" >&2
        exit 2
        ;;
    esac
  done
}

append_unique_resolution() {
  local res="$1"
  if [ -z "${seen_resolutions[$res]:-}" ]; then
    seen_resolutions["$res"]=1
    selected_resolutions+=("$res")
  fi
}

parse_resolution_arg() {
  local raw="$1"
  if [ -z "$raw" ]; then
    echo "run-ui-captures: --resolution に空の値が指定された" >&2
    exit 2
  fi
  local IFS=','
  local token lower
  for token in $raw; do
    token="${token#"${token%%[![:space:]]*}"}"
    token="${token%"${token##*[![:space:]]}"}"
    [ -z "$token" ] && continue
    lower=$(printf '%s' "$token" | tr '[:upper:]' '[:lower:]')
    if [ "$lower" = "all" ]; then
      local r
      for r in "${DEFAULT_RESOLUTIONS[@]}"; do
        append_unique_resolution "$r"
      done
    elif [[ "$lower" =~ ^[1-9][0-9]*x[1-9][0-9]*$ ]]; then
      append_unique_resolution "$lower"
    else
      echo "run-ui-captures: 解像度の形式が不正: '$token'（例: 1920x1080, 1280x720, 1080x1920, 2560x1080, all）" >&2
      exit 2
    fi
  done
}

while [ "$#" -gt 0 ]; do
  case "$1" in
    -t | --target)
      if [ "$#" -lt 2 ]; then
        echo "run-ui-captures: $1 には値が必要" >&2
        exit 2
      fi
      parse_target_arg "$2"
      shift 2
      ;;
    --target=*)
      parse_target_arg "${1#--target=}"
      shift
      ;;
    -r | --resolution)
      if [ "$#" -lt 2 ]; then
        echo "run-ui-captures: $1 には値が必要" >&2
        exit 2
      fi
      parse_resolution_arg "$2"
      shift 2
      ;;
    --resolution=*)
      parse_resolution_arg "${1#--resolution=}"
      shift
      ;;
    -o | --output-dir)
      if [ "$#" -lt 2 ] || [ -z "$2" ]; then
        echo "run-ui-captures: $1 にはディレクトリパスが必要" >&2
        exit 2
      fi
      output_dir="$2"
      shift 2
      ;;
    --output-dir=*)
      output_dir="${1#--output-dir=}"
      if [ -z "$output_dir" ]; then
        echo "run-ui-captures: --output-dir にはディレクトリパスが必要" >&2
        exit 2
      fi
      shift
      ;;
    --list)
      list_presets
      exit 0
      ;;
    -h | --help)
      usage
      exit 0
      ;;
    *)
      echo "run-ui-captures: 不明な引数: '$1'（--help で使い方を確認する）" >&2
      exit 2
      ;;
  esac
done

if [ "${#selected_targets[@]}" -eq 0 ]; then
  selected_targets=("${DEFAULT_TARGETS[@]}")
fi
if [ "${#selected_resolutions[@]}" -eq 0 ]; then
  selected_resolutions=("${DEFAULT_RESOLUTIONS[@]}")
fi
if [ -z "$output_dir" ]; then
  output_dir="${UI_CAPTURE_DIR:-$(cd .. && pwd)/ui-captures}"
fi

UNITY_BIN=${UNITY_BIN:-}
if [ -z "$UNITY_BIN" ]; then
  if command -v Unity > /dev/null 2>&1; then
    UNITY_BIN=$(command -v Unity)
  else
    UNITY_BIN=$(ls -d "$HOME"/Unity/Hub/Editor/*/Editor/Unity 2> /dev/null | sort -V | tail -1)
  fi
fi
if [ -z "$UNITY_BIN" ] || [ ! -x "$UNITY_BIN" ]; then
  echo "run-ui-captures: Unity が見つからない。UNITY_BIN で場所を指定する" >&2
  exit 3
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
  echo "run-ui-captures: X ディスプレイが見つからない。サーバーのデスクトップセッションへログインしてから実行する" >&2
  exit 3
fi

targets_csv=$(IFS=','; echo "${selected_targets[*]}")
resolutions_csv=$(IFS=','; echo "${selected_resolutions[*]}")
echo "run-ui-captures: targets=$targets_csv resolutions=$resolutions_csv output=$output_dir"
echo "run-ui-captures: DISPLAY=$DISPLAY XAUTHORITY=${XAUTHORITY:-（なし）}"

log=$(mktemp)
report=$(mktemp)
trap 'rm -f "$log" "$report"' EXIT

"$UNITY_BIN" -batchmode -projectPath sandbox \
  -executeMethod UnityKits.UiCaptureRunner.Run \
  -uiCaptureDir "$output_dir" \
  -uiCaptureTargets "$targets_csv" \
  -uiCaptureResolutions "$resolutions_csv" \
  -uiCaptureReport "$report" \
  -logFile "$log"
status=$?

if grep -q "error CS" "$log"; then
  echo "run-ui-captures: コンパイルエラーがある（終了コード 4）" >&2
  grep "error CS" "$log" | head -20 >&2
  exit 4
fi

declare -A report_status=()
declare -A report_stage=()
declare -A report_detail=()
declare -a global_errors=()
report_lines=0

while IFS=$'\t' read -r r_status r_target r_res r_stage r_detail; do
  [ -z "${r_status:-}" ] && continue
  report_lines=$((report_lines + 1))
  if [ "$r_status" = "ERROR" ]; then
    global_errors+=("[$r_stage] $r_detail")
  else
    key="${r_target}|${r_res}"
    report_status["$key"]="$r_status"
    report_stage["$key"]="$r_stage"
    report_detail["$key"]="$r_detail"
  fi
done < "$report"

if [ "$report_lines" -eq 0 ] && [ "$status" -ne 0 ]; then
  echo "run-ui-captures: Unity が撮影処理を開始する前に終了した（Unity 終了コード $status）" >&2
  echo "run-ui-captures: 未完了の対象・解像度:" >&2
  for t in "${selected_targets[@]}"; do
    for r in "${selected_resolutions[@]}"; do
      echo "  - $t ($r) [abort]: Unity 終了コード $status" >&2
    done
  done
  grep -E "\[UiCapture\]|Exception|Error:" "$log" | head -20 >&2
  exit 4
fi

declare -a succeeded_paths=()
declare -a failed_entries=()

for t in "${selected_targets[@]}"; do
  for r in "${selected_resolutions[@]}"; do
    key="${t}|${r}"
    png_path="$output_dir/$t/$r.png"
    st="${report_status[$key]:-}"
    if [ "$st" = "OK" ]; then
      if [ -s "$png_path" ]; then
        succeeded_paths+=("$png_path")
      else
        failed_entries+=("$t ($r) [verify]: PNG ファイルが存在しないか空 ($png_path)")
      fi
    elif [ "$st" = "FAIL" ]; then
      failed_entries+=("$t ($r) [${report_stage[$key]:-unknown}]: ${report_detail[$key]:-詳細不明}")
    else
      failed_entries+=("$t ($r) [incomplete]: 撮影が完了する前に Unity が終了した (Unity 終了コード $status)")
    fi
  done
done

if [ "${#global_errors[@]}" -gt 0 ] || [ "${#failed_entries[@]}" -gt 0 ] || [ "$status" -ne 0 ]; then
  if [ "${#global_errors[@]}" -gt 0 ]; then
    echo "run-ui-captures: 実行エラー:" >&2
    for err in "${global_errors[@]}"; do
      echo "  - $err" >&2
    done
  fi
  if [ "${#failed_entries[@]}" -gt 0 ]; then
    echo "run-ui-captures: 失敗した対象・解像度 (${#failed_entries[@]} 件):" >&2
    for entry in "${failed_entries[@]}"; do
      echo "  - $entry" >&2
    done
  fi
  if [ "${#succeeded_paths[@]}" -gt 0 ]; then
    echo "run-ui-captures: 成功した対象・解像度 (${#succeeded_paths[@]} 件):" >&2
    for p in "${succeeded_paths[@]}"; do
      echo "  - $p" >&2
    done
  fi
  if grep -qE "\[UiCapture\].*FAIL|Exception" "$log"; then
    echo "run-ui-captures: Unity ログ抜粋:" >&2
    grep -E "\[UiCapture\].*FAIL|Exception" "$log" | head -20 >&2
  fi
  if [ "$status" -eq 2 ]; then
    exit 2
  fi
  exit 1
fi

echo "run-ui-captures: 生成された PNG (${#succeeded_paths[@]} 件)"
for p in "${succeeded_paths[@]}"; do
  size=$(stat -c '%s' "$p" 2>/dev/null || wc -c < "$p")
  printf "%s\t%s\n" "$size" "$p"
done
echo "run-ui-captures: OK (${#succeeded_paths[@]} 件成功)"
exit 0
