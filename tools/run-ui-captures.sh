#!/bin/bash
# UnityKits UI キャプチャ CLI。
# Core の LogViewer、Debug.UI の DebugPanel、UnityKits.UI の UiShowcase を
# 指定した解像度（または全対象・全解像度）で RenderTexture へ描画し、PNG を保存する。
# 保存先規約: <output_dir>/<対象名>/<幅>x<高さ>.png（既定: ../ui-captures）
#
# 描画にはグラフィックスデバイスが要るため -nographics は付けない。その代わり、サーバーの
# デスクトップセッション（DISPLAY=:0 等）と XAUTHORITY を自動検出して利用する。
#
# 公開・検証契約:
# - --verify-baseline 指定時の出力公開は、隔離ステージから出力先へ各 PNG を
#   ファイル単位で原子置換（os.replace）する方式であり、ディレクトリ全体の一括世代交代ではない。
#   途中の入出力失敗時は置換済みファイルが残り得る。
# - --verify / --verify-baseline 実行時に基準画像が欠落している項目は、第 1 段決定論的検査では
#   FAIL とせず初回撮影扱い（vlm_handoff.needs_vlm=true, trigger="initial_capture"）で PASS する。
#   呼び出し側は終了コード 0 のみで基準一致とみなさず、必ず --verify-report の needs_vlm を
#   消費して後段 VLM 検査または初回基準承認を実施すること。
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -u
INVOKED_PWD="$(pwd)"
cd "$(dirname "$0")/.." || exit 1

resolve_invoked_path() {
  local raw="$1"
  case "$raw" in
    /*) printf '%s' "$raw" ;;
    *) printf '%s/%s' "$INVOKED_PWD" "$raw" ;;
  esac
}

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
  --verify
      撮影成功後に tools/check-ui-captures.py で第 1 段（決定論的）検査を実行する。
      基準画像欠落時は FAIL にせず初回撮影扱い（needs_vlm=true, trigger=initial_capture）で
      通過するため、呼び出し側は必ず --verify-report の vlm_handoff.needs_vlm を消費すること。
  --verify-baseline <ディレクトリ>
      --verify 時の基準画像ルートディレクトリを指定する（指定時は --verify を自動有効化、既定: 環境変数 UI_CAPTURE_BASELINE_DIR）。
      隔離ステージで撮影後、各 PNG をファイル単位の原子的置換（os.replace）で出力先へ配置する
      （ディレクトリ全体の一括世代交代ではない）。
  --verify-report <ファイル>
      --verify 時の後段 VLM 検査向け JSON レポート出力先を指定する（指定時は --verify を自動有効化）。
      呼び出し側は各結果の vlm_handoff.needs_vlm を必ず消費し、初回撮影・差分あり項目を後段 VLM 検査へ回すこと。
  --list
      利用可能な対象と既定解像度の一覧を表示して終了する。
  -h, --help
      このヘルプを表示して終了する。

環境変数:
  UNITY_BIN                Unity Editor 実行ファイルのパス
  UI_CAPTURE_DIR           既定の保存先ルートディレクトリ（-o / --output-dir が優先）
  UI_CAPTURE_BASELINE_DIR  --verify 時の既定基準画像ディレクトリ（--verify-baseline が優先）
  DISPLAY                  使用する X ディスプレイ（未設定時は自動検出）
  XAUTHORITY               使用する Xauthority ファイル（未設定時は自動検出）

終了コード:
  0  指定された全対象×全解像度の撮影・検査に成功
  1  いずれかの対象×解像度で撮影・レイアウト検査・描画検証・決定論的検査に失敗
  2  コマンドライン引数または指定値（対象名・解像度形式）が不正
  3  実行環境の前提不足（Unity 実行ファイル・X ディスプレイ・python3 / Pillow 未検出）
  4  Unity コンパイルエラー、または撮影処理の開始前に Unity が異常終了

使用例:
  tools/run-ui-captures.sh
  tools/run-ui-captures.sh -t LogViewer -r 1920x1080
  tools/run-ui-captures.sh -t LogViewer,DebugPanel -r 1920x1080,1080x1920
  tools/run-ui-captures.sh --target UiShowcase --resolution all --verify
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
verify_enabled=0
verify_baseline_dir=""
verify_report_path=""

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
  local -a tokens=()
  IFS=',' read -r -a tokens <<< "$raw"
  local token lower
  for token in "${tokens[@]}"; do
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
  local -a tokens=()
  IFS=',' read -r -a tokens <<< "$raw"
  local token lower
  for token in "${tokens[@]}"; do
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
    --verify)
      verify_enabled=1
      shift
      ;;
    --verify-baseline)
      if [ "$#" -lt 2 ] || [ -z "$2" ]; then
        echo "run-ui-captures: $1 にはディレクトリパスが必要" >&2
        exit 2
      fi
      verify_enabled=1
      verify_baseline_dir="$2"
      shift 2
      ;;
    --verify-baseline=*)
      verify_baseline_dir="${1#--verify-baseline=}"
      if [ -z "$verify_baseline_dir" ]; then
        echo "run-ui-captures: --verify-baseline にはディレクトリパスが必要" >&2
        exit 2
      fi
      verify_enabled=1
      shift
      ;;
    --verify-report)
      if [ "$#" -lt 2 ] || [ -z "$2" ]; then
        echo "run-ui-captures: $1 にはファイルパスが必要" >&2
        exit 2
      fi
      verify_enabled=1
      verify_report_path="$2"
      shift 2
      ;;
    --verify-report=*)
      verify_report_path="${1#--verify-report=}"
      if [ -z "$verify_report_path" ]; then
        echo "run-ui-captures: --verify-report にはファイルパスが必要" >&2
        exit 2
      fi
      verify_enabled=1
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
  if [ -n "${UI_CAPTURE_DIR:-}" ]; then
    output_dir="$(resolve_invoked_path "$UI_CAPTURE_DIR")"
  else
    output_dir="$(cd .. && pwd)/ui-captures"
  fi
else
  output_dir="$(resolve_invoked_path "$output_dir")"
fi
if [ "$verify_enabled" -eq 1 ] && [ -z "$verify_baseline_dir" ] && [ -n "${UI_CAPTURE_BASELINE_DIR:-}" ]; then
  verify_baseline_dir="$UI_CAPTURE_BASELINE_DIR"
fi
if [ -n "$verify_baseline_dir" ]; then
  verify_baseline_dir="$(resolve_invoked_path "$verify_baseline_dir")"
fi
if [ -n "$verify_report_path" ]; then
  verify_report_path="$(resolve_invoked_path "$verify_report_path")"
fi
targets_csv=$(IFS=','; echo "${selected_targets[*]}")
resolutions_csv=$(IFS=','; echo "${selected_resolutions[*]}")

log=""
report=""
stage_dir=""
baseline_manifest=""
trap 'rm -rf "${log:-}" "${report:-}" "${stage_dir:-}" "${baseline_manifest:-}"' EXIT INT TERM

if [ "$verify_enabled" -eq 1 ]; then
  if [ -n "$verify_baseline_dir" ] && [ ! -d "$verify_baseline_dir" ]; then
    echo "run-ui-captures: --verify-baseline が存在しないかディレクトリではない: '$verify_baseline_dir'" >&2
    exit 2
  fi
  if ! command -v python3 > /dev/null 2>&1; then
    echo "run-ui-captures: --verify には python3 が必要だが未検出" >&2
    exit 3
  fi
  if ! python3 -c 'import PIL' > /dev/null 2>&1; then
    echo "run-ui-captures: --verify には Python の Pillow (PIL) が必要だが未導入" >&2
    exit 3
  fi
  if [ ! -f "tools/check-ui-captures.py" ]; then
    echo "run-ui-captures: tools/check-ui-captures.py が見つからない" >&2
    exit 3
  fi

  preflight_cmd=(
    python3 tools/check-ui-captures.py
    --preflight-only
    --capture-dir "$output_dir"
    --target "$targets_csv"
    --resolution "$resolutions_csv"
  )
  if [ -n "$verify_baseline_dir" ]; then
    baseline_manifest=$(mktemp) || {
      echo "run-ui-captures: 基準マニフェスト一時ファイルの作成に失敗" >&2
      exit 3
    }
    preflight_cmd+=(
      --baseline-dir "$verify_baseline_dir"
      --write-baseline-manifest "$baseline_manifest"
    )
  fi
  if [ -n "$verify_report_path" ]; then
    preflight_cmd+=(--json-out "$verify_report_path")
  fi
  "${preflight_cmd[@]}"
  preflight_status=$?
  if [ "$preflight_status" -ne 0 ]; then
    echo "run-ui-captures: 事前検査（実体分離・入力検証）に失敗したため Unity を起動せず終了する（終了コード $preflight_status）" >&2
    exit "$preflight_status"
  fi
fi

UNITY_BIN=${UNITY_BIN:-}
if [ -n "$UNITY_BIN" ] && [[ "$UNITY_BIN" == */* ]]; then
  UNITY_BIN="$(resolve_invoked_path "$UNITY_BIN")"
  export UNITY_BIN
fi
source "tools/lib/resolve-unity.sh" || exit 3
unity_check_lockfile "sandbox" "run-ui-captures" || exit 3
unity_resolve_bin "sandbox" "run-ui-captures" || exit 3
UNITY_BIN="$UNITY_RESOLVED_BIN"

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

capture_run_dir="$output_dir"
if [ -n "$verify_baseline_dir" ]; then
  stage_dir=$(mktemp -d) || {
    echo "run-ui-captures: 隔離ステージディレクトリの作成に失敗" >&2
    exit 3
  }
  capture_run_dir="$stage_dir"
fi

echo "run-ui-captures: targets=$targets_csv resolutions=$resolutions_csv output=$output_dir"
echo "run-ui-captures: DISPLAY=$DISPLAY XAUTHORITY=${XAUTHORITY:-（なし）}"

log=$(mktemp) || { echo "run-ui-captures: 一時ログファイルの作成に失敗" >&2; exit 3; }
report=$(mktemp) || { echo "run-ui-captures: 一時レポートファイルの作成に失敗" >&2; exit 3; }

"$UNITY_BIN" -batchmode -projectPath sandbox \
  -executeMethod UnityKits.Sandbox.Editor.UiCaptureRunner.Run \
  -uiCaptureDir "$capture_run_dir" \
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

while IFS=$'\t' read -r r_status r_target r_res r_stage r_detail || [ -n "${r_status:-}" ]; do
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
    png_path="$capture_run_dir/$t/$r.png"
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

if [ -n "$verify_baseline_dir" ] && [ -n "$stage_dir" ]; then
  publish_cmd=(
    python3 tools/check-ui-captures.py
    --publish-from "$stage_dir"
    --capture-dir "$output_dir"
    --baseline-dir "$verify_baseline_dir"
    --baseline-manifest "$baseline_manifest"
    --target "$targets_csv"
    --resolution "$resolutions_csv"
  )
  if [ -n "$verify_report_path" ]; then
    publish_cmd+=(--json-out "$verify_report_path")
  fi
  "${publish_cmd[@]}"
  publish_status=$?
  if [ "$publish_status" -ne 0 ]; then
    echo "run-ui-captures: 隔離出力のファイル単位原子的置換または基準不変性検証に失敗した（終了コード $publish_status）" >&2
    if [ "$publish_status" -eq 2 ] || [ "$publish_status" -eq 3 ]; then
      exit "$publish_status"
    fi
    exit 1
  fi
  succeeded_paths=()
  for t in "${selected_targets[@]}"; do
    for r in "${selected_resolutions[@]}"; do
      succeeded_paths+=("$output_dir/$t/$r.png")
    done
  done
fi

echo "run-ui-captures: 生成された PNG (${#succeeded_paths[@]} 件)"
for p in "${succeeded_paths[@]}"; do
  size=$(stat -c '%s' "$p" 2>/dev/null || wc -c < "$p")
  printf "%s\t%s\n" "$size" "$p"
done

if [ "$verify_enabled" -eq 1 ]; then
  verify_cmd=(
    python3 tools/check-ui-captures.py
    --capture-dir "$output_dir"
    --target "$targets_csv"
    --resolution "$resolutions_csv"
  )
  if [ -n "$verify_baseline_dir" ]; then
    verify_cmd+=(--baseline-dir "$verify_baseline_dir")
  fi
  if [ -n "$baseline_manifest" ]; then
    verify_cmd+=(--baseline-manifest "$baseline_manifest")
  fi
  if [ -n "$verify_report_path" ]; then
    verify_cmd+=(--json-out "$verify_report_path")
  fi
  echo "run-ui-captures: 決定論的検査を実行中..."
  "${verify_cmd[@]}"
  verify_status=$?
  if [ "$verify_status" -ne 0 ]; then
    echo "run-ui-captures: 決定論的検査に失敗した（終了コード $verify_status）" >&2
    if [ "$verify_status" -eq 2 ] || [ "$verify_status" -eq 3 ]; then
      exit "$verify_status"
    fi
    exit 1
  fi
fi

echo "run-ui-captures: OK (${#succeeded_paths[@]} 件成功)"
exit 0
