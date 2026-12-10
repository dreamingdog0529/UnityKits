#!/usr/bin/env bash
# Godot (.NET) ヘッドレス検証スクリプト（sandbox-godot）
# 1) sandbox-godot/SandboxGodot.csproj のビルド（警告ゼロ検証）
# 2) Godot --headless 実行によるフレームループ結合テスト
# 3) JSON 結果解析・0件実行偽陽性検出・ランタイムエラー検査・終了コード返却
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -u

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
cd "$ROOT"

VERSION_FILE="${ROOT}/tools/godot-version.txt"
SANDBOX_DIR="${ROOT}/sandbox-godot"
CSPROJ_PATH="${SANDBOX_DIR}/SandboxGodot.csproj"
LOG_PREFIX="check-godot-tests"

source "${ROOT}/tools/lib/resolve-godot.sh"

usage() {
  cat <<'EOF'
使い方: bash tools/check-godot-tests.sh [オプション]

sandbox-godot の C# ビルド（警告ゼロ）と Godot --headless テストを実行し、
結果 JSON・ランタイムエラー・0 件実行偽陽性を検証する。

オプション:
  --filter <expr>        実行するテストケース名の部分一致フィルタ（複数指定可）
  --timeout <sec>        Godot ヘッドレス実行のタイムアウト秒数（既定: 60）
  --quit-after <frames>  Godot --quit-after のフレーム上限（既定: 600）
  -h, --help             このヘルプを表示

環境変数:
  GODOT_BIN              使用する Godot (.NET) 実行ファイルパスを明示指定
  GODOT_CACHE_ROOT       バイナリキャッシュ先（既定: /home/user/work/_shared/tools/godot）
EOF
}

prepend_path_if_dir() {
  local dir="$1"
  if [ -d "$dir" ]; then
    case ":${PATH:-}:" in
      *":${dir}:"*) ;;
      *) PATH="${dir}${PATH:+:${PATH}}" ;;
    esac
  fi
}

setup_toolchain_env() {
  if [ -n "${HOME:-}" ]; then
    prepend_path_if_dir "${HOME}/.dotnet/tools"
    prepend_path_if_dir "${HOME}/dotnet"
    if [ -d "${HOME}/dotnet" ]; then
      export DOTNET_ROOT="${DOTNET_ROOT:-${HOME}/dotnet}"
    fi
  fi
  export PATH
  export DOTNET_ROLL_FORWARD="${DOTNET_ROLL_FORWARD:-LatestMajor}"
  export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
  export DOTNET_NOLOGO=1
  export MSBUILDDISABLENODEREUSE=1
  export DOTNET_CLI_TELEMETRY_OPTOUT=1
}

filters=()
timeout_sec="60"
quit_after="600"

while [ "$#" -gt 0 ]; do
  case "$1" in
    --filter)
      if [ "$#" -lt 2 ] || [ -z "$2" ] || [[ "$2" == -* ]]; then
        echo "${LOG_PREFIX}: --filter には空でない値を指定すること" >&2
        exit 2
      fi
      filters+=("$2")
      shift 2
      ;;
    --filter=*)
      val="${1#--filter=}"
      if [ -z "$val" ] || [[ "$val" == -* ]]; then
        echo "${LOG_PREFIX}: --filter= には空でない値を指定すること" >&2
        exit 2
      fi
      filters+=("$val")
      shift
      ;;
    --timeout)
      if [ "$#" -lt 2 ] || [[ ! "$2" =~ ^[1-9][0-9]*$ ]]; then
        echo "${LOG_PREFIX}: --timeout には正の整数を指定すること" >&2
        exit 2
      fi
      timeout_sec="$2"
      shift 2
      ;;
    --timeout=*)
      val="${1#--timeout=}"
      if [[ ! "$val" =~ ^[1-9][0-9]*$ ]]; then
        echo "${LOG_PREFIX}: --timeout= には正の整数を指定すること" >&2
        exit 2
      fi
      timeout_sec="$val"
      shift
      ;;
    --quit-after)
      if [ "$#" -lt 2 ] || [[ ! "$2" =~ ^[1-9][0-9]*$ ]]; then
        echo "${LOG_PREFIX}: --quit-after には正の整数を指定すること" >&2
        exit 2
      fi
      quit_after="$2"
      shift 2
      ;;
    --quit-after=*)
      val="${1#--quit-after=}"
      if [[ ! "$val" =~ ^[1-9][0-9]*$ ]]; then
        echo "${LOG_PREFIX}: --quit-after= には正の整数を指定すること" >&2
        exit 2
      fi
      quit_after="$val"
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "${LOG_PREFIX}: 不明なオプション: $1" >&2
      usage >&2
      exit 2
      ;;
  esac
done

setup_toolchain_env

if ! godot_resolve_bin "$VERSION_FILE" "$LOG_PREFIX"; then
  exit 1
fi

if [ ! -f "$CSPROJ_PATH" ]; then
  echo "${LOG_PREFIX}: プロジェクトが見つからない: ${CSPROJ_PATH}" >&2
  exit 1
fi

tmpdir="$(mktemp -d)" || {
  echo "${LOG_PREFIX}: 一時ディレクトリの作成に失敗" >&2
  exit 1
}
build_log="${tmpdir}/build.log"
run_log="${tmpdir}/godot.log"
results_json="${tmpdir}/results.json"
child_pid=""

cleanup() {
  if [ -n "$child_pid" ] && kill -0 "$child_pid" 2>/dev/null; then
    kill -TERM "$child_pid" 2>/dev/null || true
    wait "$child_pid" 2>/dev/null || true
  fi
  rm -rf "$tmpdir"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

# 1. C# ビルド（警告ゼロ検証）
build_start="$(date +%s%3N)"
if ! dotnet build "$CSPROJ_PATH" -c Debug -warnaserror --nologo --disable-build-servers >"$build_log" 2>&1; then
  echo "${LOG_PREFIX}: sandbox-godot のビルドに失敗" >&2
  tail -n 40 "$build_log" >&2
  exit 1
fi
build_end="$(date +%s%3N)"
build_ms=$((build_end - build_start))

# 2. Godot --headless 実行
godot_args=(
  --headless
  --path "$SANDBOX_DIR"
  --quit-after "$quit_after"
  --
  --results "$results_json"
)
for f in "${filters[@]}"; do
  godot_args+=(--filter "$f")
done

run_start="$(date +%s%3N)"
if command -v timeout >/dev/null 2>&1; then
  env -u DISPLAY -u WAYLAND_DISPLAY timeout -k 10 "$timeout_sec" "$GODOT_RESOLVED_BIN" "${godot_args[@]}" >"$run_log" 2>&1 &
  child_pid=$!
  wait "$child_pid"
  godot_status=$?
  child_pid=""
else
  env -u DISPLAY -u WAYLAND_DISPLAY "$GODOT_RESOLVED_BIN" "${godot_args[@]}" >"$run_log" 2>&1 &
  child_pid=$!
  wait "$child_pid"
  godot_status=$?
  child_pid=""
fi
run_end="$(date +%s%3N)"
run_ms=$((run_end - run_start))

if [ "$godot_status" -eq 124 ] || [ "$godot_status" -eq 137 ]; then
  echo "${LOG_PREFIX}: Godot ヘッドレス実行がタイムアウト（${timeout_sec}s, exit=${godot_status}）" >&2
  tail -n 30 "$run_log" >&2
  exit 1
fi

if [ ! -s "$results_json" ]; then
  if [ "$godot_status" -eq 0 ]; then
    echo "${LOG_PREFIX}: 結果 JSON が生成されなかった（--quit-after ${quit_after} 到達による途中終了の可能性）" >&2
  else
    echo "${LOG_PREFIX}: 結果 JSON が生成されなかった (exit=${godot_status})" >&2
  fi
  tail -n 40 "$run_log" >&2
  exit 1
fi

summary="$(python3 - "$results_json" <<'PY'
import json, sys

path = sys.argv[1]
try:
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
except Exception as e:
    print(f"PARSE_ERROR: {e}", file=sys.stderr)
    sys.exit(1)

total = int(data.get("Total", 0))
passed = int(data.get("Passed", 0))
failed = int(data.get("Failed", 0))
elapsed_ms = float(data.get("ElapsedMs", 0.0))
cases = data.get("Cases", [])

for c in cases:
    if not c.get("Passed", False):
        print(f"FAIL {c.get('Name', '?')}: {c.get('Error', '')}", file=sys.stderr)

print(f"{total} {passed} {failed} {elapsed_ms:.1f}")
PY
)" || exit 1

read -r total passed failed elapsed_ms <<<"$summary"

if [ "$total" -eq 0 ]; then
  echo "${LOG_PREFIX}: 実行されたテストが 0 件のため失敗扱いとする（--filter を確認）" >&2
  exit 1
fi

if grep -Eq '(SCRIPT ERROR:|ObjectDB instances leaked)' "$run_log"; then
  echo "${LOG_PREFIX}: Godot 実行ログにランタイムエラーまたはリークを検出" >&2
  grep -En '(SCRIPT ERROR:|ObjectDB instances leaked)' "$run_log" | head -n 20 >&2
  exit 1
fi

if [ "$godot_status" -ne 0 ] || [ "$failed" -gt 0 ]; then
  echo "${LOG_PREFIX}: テスト失敗 (exit=${godot_status}, total=${total}, passed=${passed}, failed=${failed})" >&2
  if [ "$failed" -eq 0 ]; then
    tail -n 40 "$run_log" >&2
  fi
  exit 1
fi

echo "${LOG_PREFIX}: OK (total=${total}, passed=${passed}, failed=${failed}, build=${build_ms}ms, headless=${run_ms}ms, test=${elapsed_ms}ms)"
exit 0
