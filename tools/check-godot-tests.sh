#!/usr/bin/env bash
# Godot (.NET) ヘッドレス検証スクリプト（sandbox-godot）
# 1) sandbox-godot/SandboxGodot.csproj のビルド（警告ゼロ検証）
# 2) Godot --headless 実行によるフレームループ結合テスト
# 3) JSON 結果再集計・0件実行偽陽性検出・フィルタ一致検証・ランタイムエラー検査
# 4) UK_EVIDENCE 指定時は build/run ログ・results.json・attempt.json を trap 前に保全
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
結果 JSON の再集計・ランタイムエラー・フィルタ一致・0 件実行偽陽性を検証する。

オプション:
  --filter <expr>        実行するテストケース名の部分一致フィルタ（複数指定可）
  --timeout <sec>        Godot ヘッドレス実行のタイムアウト秒数（既定: 60）
  --quit-after <frames>  Godot --quit-after のフレーム上限（既定: 600）
  -h, --help             このヘルプを表示

環境変数:
  GODOT_BIN              使用する Godot (.NET) 実行ファイルパスを明示指定
  GODOT_CACHE_ROOT       バイナリキャッシュ先（既定: /home/user/work/_shared/tools/godot）
  UK_PLAN                事前確定した plan.json のパス
  UK_REQUIREMENT         plan.json 内の requirement id（UK_PLAN 指定時は必須）
  UK_EVIDENCE            証跡（build.log / godot.log / results.json / attempt.json）を保全するベースディレクトリ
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

raw_argv=("$@")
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

if [ -n "${UK_PLAN:-}" ] && [ -z "${UK_REQUIREMENT:-}" ]; then
  echo "${LOG_PREFIX}: UK_PLAN を指定する場合は UK_REQUIREMENT も必須" >&2
  exit 2
fi

if [ -n "${UK_PLAN:-}" ]; then
  python3 - "$UK_PLAN" "$UK_REQUIREMENT" <<'PY' || exit 2
import json, sys
from pathlib import Path

plan_path = Path(sys.argv[1])
req_id = sys.argv[2]
try:
    plan = json.loads(plan_path.read_text(encoding="utf-8"))
except Exception as ex:
    print(f"check-godot-tests: plan.json の読込に失敗: {plan_path}: {ex}", file=sys.stderr)
    sys.exit(2)

if not isinstance(plan, dict) or plan.get("schema") != 1:
    print(f"check-godot-tests: plan.json の schema が不正: {plan_path}", file=sys.stderr)
    sys.exit(2)

reqs = plan.get("requirements")
if not isinstance(reqs, list):
    print("check-godot-tests: plan.json の requirements が配列でない", file=sys.stderr)
    sys.exit(2)

matched = [r for r in reqs if isinstance(r, dict) and r.get("id") == req_id]
if len(matched) != 1:
    print(
        f"check-godot-tests: plan.json 内で requirement id={req_id!r} が一意に見つからない (件数={len(matched)})",
        file=sys.stderr,
    )
    sys.exit(2)

if matched[0].get("kind") != "godot-test":
    print(
        f"check-godot-tests: requirement id={req_id!r} の kind が godot-test でない: {matched[0].get('kind')!r}",
        file=sys.stderr,
    )
    sys.exit(2)
PY
fi

attempt_no="${UK_ATTEMPT:-1}"
if [[ ! "$attempt_no" =~ ^[1-9][0-9]*$ ]]; then
  echo "${LOG_PREFIX}: UK_ATTEMPT には正の整数を指定すること（指定値: $attempt_no）" >&2
  exit 2
fi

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
chmod 700 "$tmpdir"
build_log="${tmpdir}/build.log"
run_log="${tmpdir}/godot.log"
results_json="${tmpdir}/results.json"
child_pid=""
finalized=0
interrupted_code=0
started_at="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"
run_id="godot-test-$(date -u +%Y%m%dT%H%M%SZ)-$$"
argv_json="$(python3 -c 'import json, sys; print(json.dumps(sys.argv[1:]))' "${raw_argv[@]+"${raw_argv[@]}"}")"
tool_version="${GODOT_RESOLVED_VERSION_RAW:-${GODOT_VERSION:-}}"

evidence_dir=""
if [ -n "${UK_EVIDENCE:-}" ]; then
  mkdir -p "$UK_EVIDENCE" || exit 1
  req_label="${UK_REQUIREMENT:-godot-local}"
  req_label="${req_label//[^A-Za-z0-9._-]/_}"
  evidence_dir="$(mktemp -d "${UK_EVIDENCE%/}/${req_label}-$(date -u +%Y%m%dT%H%M%SZ)-XXXXXX")" || exit 1
  chmod 700 "$evidence_dir"

  declare -a init_args=(
    "tools/check-engine-evidence.py"
    "init-attempt"
    "--kind" "godot-test"
    "--evidence-dir" "$evidence_dir"
    "--argv-json" "$argv_json"
    "--tool-version" "$tool_version"
    "--run-id" "$run_id"
    "--attempt" "$attempt_no"
    "--started-at" "$started_at"
  )
  for f in "${filters[@]+"${filters[@]}"}"; do
    init_args+=("--filter" "$f")
  done
  if [ -n "${UK_PLAN:-}" ]; then
    init_args+=("--plan" "$UK_PLAN" "--requirement" "$UK_REQUIREMENT")
  fi
  python3 "${init_args[@]}" || exit $?
fi

cleanup() {
  local exit_st=$?
  if [ -n "$child_pid" ] && kill -0 "$child_pid" 2>/dev/null; then
    kill -TERM "$child_pid" 2>/dev/null || true
    wait "$child_pid" 2>/dev/null || true
  fi
  if [ "$finalized" -eq 0 ] && [ -n "$evidence_dir" ]; then
    local rec_exit="${interrupted_code:-0}"
    if [ "$rec_exit" -eq 0 ]; then
      rec_exit="$exit_st"
    fi
    if [ "$rec_exit" -eq 0 ]; then
      rec_exit=1
    fi
    python3 tools/check-engine-evidence.py finalize-interrupted \
      --evidence-dir "$evidence_dir" \
      --kind godot-test \
      --exit-code "$rec_exit" \
      --file "build.log=$build_log" \
      --file "godot.log=$run_log" \
      --file "results.json=$results_json" 2>/dev/null || true
  fi
  rm -rf "$tmpdir"
}
trap cleanup EXIT
trap 'interrupted_code=130; exit 130' INT
trap 'interrupted_code=143; exit 143' TERM

# 1. C# ビルド（警告ゼロ検証; N54: 否定構文で $? が 0 に反転しないよう直接終了値を受け取る）
build_status=0
build_start="$(date +%s%3N)"
dotnet build "$CSPROJ_PATH" -c Debug -warnaserror --nologo --disable-build-servers >"$build_log" 2>&1
build_status=$?
if [ "$build_status" -ne 0 ]; then
  echo "${LOG_PREFIX}: sandbox-godot のビルドに失敗 (exit=${build_status})" >&2
  tail -n 40 "$build_log" >&2
fi
build_end="$(date +%s%3N)"
build_ms=$((build_end - build_start))

# 2. Godot --headless 実行（ビルド成功時のみ）
godot_status=0
run_ms=0
timed_out=0

if [ "$build_status" -eq 0 ]; then
  godot_args=(
    --headless
    --path "$SANDBOX_DIR"
    --quit-after "$quit_after"
    --
    --results "$results_json"
  )
  for f in "${filters[@]+"${filters[@]}"}"; do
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
    timed_out=1
    echo "${LOG_PREFIX}: Godot ヘッドレス実行がタイムアウト（${timeout_sec}s, exit=${godot_status}）" >&2
    tail -n 30 "$run_log" >&2
  fi
fi

# 3. 結果 JSON 再集計・フィルタ一致・ランタイムエラー検証および trap 前の証跡保全
declare -a verify_args=(
  "tools/check-engine-evidence.py"
  "verify-godot-test"
  "--build-log" "$build_log"
  "--run-log" "$run_log"
  "--results-json" "$results_json"
  "--build-status" "$build_status"
  "--godot-status" "$godot_status"
  "--timed-out" "$timed_out"
  "--build-ms" "$build_ms"
  "--run-ms" "$run_ms"
  "--quit-after" "$quit_after"
  "--timeout-sec" "$timeout_sec"
  "--project" "sandbox-godot/SandboxGodot.csproj"
  "--argv-json" "$argv_json"
  "--tool-version" "$tool_version"
  "--run-id" "$run_id"
  "--attempt" "$attempt_no"
  "--started-at" "$started_at"
)

for f in "${filters[@]+"${filters[@]}"}"; do
  verify_args+=("--filter" "$f")
done
if [ -n "${UK_PLAN:-}" ]; then
  verify_args+=("--plan" "$UK_PLAN" "--requirement" "$UK_REQUIREMENT")
fi
if [ -n "$evidence_dir" ]; then
  verify_args+=("--evidence-dir" "$evidence_dir")
fi

python3 "${verify_args[@]}"
verify_status=$?
finalized=1
exit "$verify_status"
