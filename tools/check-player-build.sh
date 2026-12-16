#!/bin/bash
# プレイヤービルドのコンパイル確認。全 UPM パッケージを参照する sandbox を
# 開いてプレイヤービルドを行い、BuildReport の専用出力・警告・終了コードを検証する。
# 使い方: tools/check-player-build.sh（Unity の場所は UNITY_BIN で上書きできる）
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -u
cd "$(dirname "$0")/.." || exit 1
source "tools/lib/resolve-unity.sh" || exit 1

if [ -n "${UK_PLAN:-}" ] && [ -z "${UK_REQUIREMENT:-}" ]; then
  echo "check-player-build: UK_PLAN を指定する場合は UK_REQUIREMENT も必須" >&2
  exit 2
fi

attempt_no="${UK_ATTEMPT:-1}"
if [[ ! "$attempt_no" =~ ^[1-9][0-9]*$ ]]; then
  echo "check-player-build: UK_ATTEMPT には正の整数を指定すること（指定値: $attempt_no）" >&2
  exit 2
fi

expected_target="${UK_PLAYER_TARGET:-}"
if [ -n "${UK_PLAN:-}" ]; then
  # R46: plan 実行時は環境変数 UK_PLAYER_TARGET による target 上書きを禁止し、事前検証で停止する
  plan_target=$(python3 - "$UK_PLAN" "$UK_REQUIREMENT" "$expected_target" <<'PY'
import json, sys
from pathlib import Path

plan_path = Path(sys.argv[1])
req_id = sys.argv[2]
env_target = sys.argv[3].strip()
try:
    plan = json.loads(plan_path.read_text(encoding="utf-8"))
except Exception as ex:
    print(f"check-player-build: plan.json の読込に失敗: {plan_path}: {ex}", file=sys.stderr)
    sys.exit(2)

if not isinstance(plan, dict) or plan.get("schema") != 1:
    print(f"check-player-build: plan.json の schema が不正: {plan_path}", file=sys.stderr)
    sys.exit(2)

reqs = plan.get("requirements")
if not isinstance(reqs, list):
    print("check-player-build: plan.json の requirements が配列でない", file=sys.stderr)
    sys.exit(2)

matched = [r for r in reqs if isinstance(r, dict) and r.get("id") == req_id]
if len(matched) != 1:
    print(
        f"check-player-build: plan.json 内で requirement id={req_id!r} が一意に見つからない (件数={len(matched)})",
        file=sys.stderr,
    )
    sys.exit(2)

req = matched[0]
if req.get("kind") != "player-build":
    print(
        f"check-player-build: requirement id={req_id!r} の kind が player-build でない: {req.get('kind')!r}",
        file=sys.stderr,
    )
    sys.exit(2)

target = str(req.get("target") or "").strip()
if not target:
    print(f"check-player-build: requirement id={req_id!r} の target が空", file=sys.stderr)
    sys.exit(2)

if env_target and env_target != target:
    print(
        f"check-player-build: UK_PLAYER_TARGET ({env_target}) が plan の target ({target}) と不一致のため停止",
        file=sys.stderr,
    )
    sys.exit(2)

print(target)
PY
  ) || exit $?
  expected_target="$plan_target"
elif [ -z "$expected_target" ] && [ "$(uname -s)" = "Linux" ]; then
  expected_target="StandaloneLinux64"
fi

unity_check_lockfile "sandbox" "check-player-build" || exit 3
unity_resolve_bin "sandbox" "check-player-build" || exit 3

tmpdir=$(mktemp -d) || exit 1
chmod 700 "$tmpdir"
log="$tmpdir/unity.log"
report="$tmpdir/player-report.json"
unity_pid=""
finalized=0
interrupted_code=0
started_at=$(date -u +"%Y-%m-%dT%H:%M:%SZ")
run_id="player-$(date -u +%Y%m%dT%H%M%SZ)-$$"
argv_json=$(python3 -c 'import json, sys; print(json.dumps(sys.argv[1:]))' "$@")
tool_version="${UNITY_ACTUAL_VERSION}${UNITY_ACTUAL_REVISION:+ ($UNITY_ACTUAL_REVISION)}"

evidence_dir=""
if [ -n "${UK_EVIDENCE:-}" ]; then
  mkdir -p "$UK_EVIDENCE" || exit 1
  req_label="${UK_REQUIREMENT:-player-local}"
  req_label="${req_label//[^A-Za-z0-9._-]/_}"
  evidence_dir=$(mktemp -d "${UK_EVIDENCE%/}/${req_label}-$(date -u +%Y%m%dT%H%M%SZ)-XXXXXX") || exit 1
  chmod 700 "$evidence_dir"

  declare -a init_args=(
    "tools/check-engine-evidence.py"
    "init-attempt"
    "--kind" "player-build"
    "--evidence-dir" "$evidence_dir"
    "--argv-json" "$argv_json"
    "--tool-version" "$tool_version"
    "--run-id" "$run_id"
    "--attempt" "$attempt_no"
    "--started-at" "$started_at"
  )
  if [ -n "$expected_target" ]; then
    init_args+=("--expected-target" "$expected_target")
  fi
  if [ -n "${UK_PLAN:-}" ]; then
    init_args+=("--plan" "$UK_PLAN" "--requirement" "$UK_REQUIREMENT")
  fi
  python3 "${init_args[@]}" || exit $?
fi

cleanup() {
  local exit_st=$?
  if [ -n "$unity_pid" ] && kill -0 "$unity_pid" 2> /dev/null; then
    kill "$unity_pid" 2> /dev/null || true
    wait "$unity_pid" 2> /dev/null || true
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
      --kind player-build \
      --exit-code "$rec_exit" \
      --file "unity.log=$log" \
      --file "player-report.json=$report" 2> /dev/null || true
  fi
  rm -rf "$tmpdir"
}
trap cleanup EXIT
trap 'interrupted_code=130; exit 130' INT
trap 'interrupted_code=143; exit 143' TERM

UK_PLAYER_REPORT_PATH="$report" \
UK_PLAYER_RUN_ID="$run_id" \
UK_PLAYER_EXPECTED_TARGET="$expected_target" \
"$UNITY_RESOLVED_BIN" -batchmode -nographics -quit -projectPath sandbox -executeMethod UnityKits.Sandbox.Editor.PlayerBuildCheck.Run -logFile "$log" &
unity_pid=$!
wait "$unity_pid"
status=$?
unity_pid=""

declare -a verify_args=(
  "tools/check-engine-evidence.py"
  "verify-player-build"
  "--report" "$report"
  "--log" "$log"
  "--expected-run" "$run_id"
  "--exit-code" "$status"
  "--argv-json" "$argv_json"
  "--tool-version" "$tool_version"
  "--attempt" "$attempt_no"
  "--started-at" "$started_at"
)

if [ -n "$expected_target" ]; then
  verify_args+=("--expected-target" "$expected_target")
fi
if [ -n "${UK_PLAN:-}" ]; then
  verify_args+=("--plan" "$UK_PLAN" "--requirement" "$UK_REQUIREMENT")
fi
if [ -n "$evidence_dir" ]; then
  verify_args+=("--evidence-dir" "$evidence_dir")
fi

python3 "${verify_args[@]}"
verify_status=$?
finalized=1
if [ "$verify_status" -ne 0 ]; then
  exit "$verify_status"
fi
exit 0
