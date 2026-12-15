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

unity_check_lockfile "sandbox" "check-player-build" || exit 3
unity_resolve_bin "sandbox" "check-player-build" || exit 3

tmpdir=$(mktemp -d) || exit 1
chmod 700 "$tmpdir"
log="$tmpdir/unity.log"
report="$tmpdir/player-report.json"
started_at=$(date -u +"%Y-%m-%dT%H:%M:%SZ")
run_id="player-$(date -u +%Y%m%dT%H%M%SZ)-$$"

expected_target="${UK_PLAYER_TARGET:-}"
if [ -z "$expected_target" ] && [ "$(uname -s)" = "Linux" ]; then
  expected_target="StandaloneLinux64"
fi

evidence_dir=""
if [ -n "${UK_EVIDENCE:-}" ]; then
  mkdir -p "$UK_EVIDENCE" || exit 1
  req_label="${UK_REQUIREMENT:-player-local}"
  req_label="${req_label//[^A-Za-z0-9._-]/_}"
  evidence_dir=$(mktemp -d "${UK_EVIDENCE%/}/${req_label}-$(date -u +%Y%m%dT%H%M%SZ)-XXXXXX") || exit 1
  chmod 700 "$evidence_dir"
fi

cleanup() {
  rm -rf "$tmpdir"
}
trap cleanup EXIT

UK_PLAYER_REPORT_PATH="$report" \
UK_PLAYER_RUN_ID="$run_id" \
UK_PLAYER_EXPECTED_TARGET="$expected_target" \
"$UNITY_RESOLVED_BIN" -batchmode -nographics -quit -projectPath sandbox -executeMethod UnityKits.Sandbox.Editor.PlayerBuildCheck.Run -logFile "$log"
status=$?

argv_json=$(python3 -c 'import json, sys; print(json.dumps(sys.argv[1:]))' "$@")
tool_version="${UNITY_ACTUAL_VERSION}${UNITY_ACTUAL_REVISION:+ ($UNITY_ACTUAL_REVISION)}"

declare -a verify_args=(
  "tools/check-engine-evidence.py"
  "verify-player-build"
  "--report" "$report"
  "--log" "$log"
  "--expected-run" "$run_id"
  "--exit-code" "$status"
  "--argv-json" "$argv_json"
  "--tool-version" "$tool_version"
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
if [ "$verify_status" -ne 0 ]; then
  exit "$verify_status"
fi
exit 0
