#!/bin/bash
# Unity EditMode / PlayMode テストの実行・結果検証スクリプト。
# sandbox プロジェクトに対して Unity Test Runner をバッチモード実行し、
# コンパイルエラー・警告・Unity 終了コード・NUnit XML の必須 leaf・許可 skip を検証する。
# 使い方: tools/check-unity-tests.sh [--platform <EditMode|PlayMode>] [--assembly <name>] [--filter <expr>] [Unity引数...]

if [ -z "${BASH_VERSION:-}" ]; then
  exec bash "$0" "$@"
fi

set -u
cd "$(dirname "$0")/.." || exit 1
source "tools/lib/resolve-unity.sh" || exit 1

usage() {
  cat <<'EOF'
使い方:
  tools/check-unity-tests.sh [オプション] [Unity引数...]

オプション:
  --platform <EditMode|PlayMode>  テストプラットフォーム（既定: EditMode）
  --assembly <アセンブリ名>       -assemblyNames として Unity へ渡す（複数指定可）
  --filter <フィルタ式>           -testFilter として Unity へ渡す（複数指定可）
  -h, --help                      このヘルプを表示して終了する

環境変数:
  UNITY_BIN                       Unity Editor 実行ファイルのパス
  UK_PLAN                         事前確定した plan.json のパス
  UK_REQUIREMENT                  plan.json 内の requirement id
  UK_EVIDENCE                     証跡を保全するベースディレクトリ
EOF
}

raw_argv=("$@")
platform="EditMode"
declare -a assemblies=()
declare -a filters=()
declare -a extra_args=()

while [ "$#" -gt 0 ]; do
  arg_lower="${1,,}"
  arg_key="${arg_lower%%=*}"
  case "$arg_key" in
    -logfile | -testresults | -projectpath | -testplatform | -assemblynames | -testfilter | -testcategory | -runtests | -testfilterfile)
      echo "check-unity-tests: $1 はスクリプト管理項目のため生引数で指定できない" >&2
      exit 2
      ;;
  esac
  case "$1" in
    --platform)
      if [ "$#" -lt 2 ] || [ -z "$2" ] || [[ "$2" == -* ]]; then
        echo "check-unity-tests: --platform には EditMode または PlayMode が必要" >&2
        exit 2
      fi
      platform="$2"
      shift 2
      ;;
    --platform=*)
      val="${1#--platform=}"
      if [ -z "$val" ] || [[ "$val" == -* ]]; then
        echo "check-unity-tests: --platform には EditMode または PlayMode が必要" >&2
        exit 2
      fi
      platform="$val"
      shift
      ;;
    --assembly)
      if [ "$#" -lt 2 ] || [ -z "$2" ] || [[ "$2" == -* ]]; then
        echo "check-unity-tests: --assembly にはアセンブリ名が必要" >&2
        exit 2
      fi
      assemblies+=("$2")
      shift 2
      ;;
    --assembly=*)
      val="${1#--assembly=}"
      if [ -z "$val" ] || [[ "$val" == -* ]]; then
        echo "check-unity-tests: --assembly にはアセンブリ名が必要" >&2
        exit 2
      fi
      assemblies+=("$val")
      shift
      ;;
    --filter)
      if [ "$#" -lt 2 ] || [ -z "$2" ] || [[ "$2" == -* ]]; then
        echo "check-unity-tests: --filter にはフィルタ式が必要" >&2
        exit 2
      fi
      filters+=("$2")
      shift 2
      ;;
    --filter=*)
      val="${1#--filter=}"
      if [ -z "$val" ] || [[ "$val" == -* ]]; then
        echo "check-unity-tests: --filter にはフィルタ式が必要" >&2
        exit 2
      fi
      filters+=("$val")
      shift
      ;;
    -h | --help)
      usage
      exit 0
      ;;
    *)
      extra_args+=("$1")
      shift
      ;;
  esac
done

if [ "$platform" != "EditMode" ] && [ "$platform" != "PlayMode" ]; then
  echo "check-unity-tests: --platform は EditMode または PlayMode のみ指定できる（指定値: $platform）" >&2
  exit 2
fi

if [ -n "${UK_PLAN:-}" ] && [ -z "${UK_REQUIREMENT:-}" ]; then
  echo "check-unity-tests: UK_PLAN を指定する場合は UK_REQUIREMENT も必須" >&2
  exit 2
fi
if [ -z "${UK_PLAN:-}" ] && [ -n "${UK_REQUIREMENT:-}" ] && [ -z "${UK_EVIDENCE:-}" ]; then
  :
fi

if [ "${#assemblies[@]}" -gt 0 ]; then
  joined_assemblies=$(IFS=';'; echo "${assemblies[*]}")
  extra_args+=("-assemblyNames" "$joined_assemblies")
fi
if [ "${#filters[@]}" -gt 0 ]; then
  joined_filters=$(IFS=';'; echo "${filters[*]}")
  extra_args+=("-testFilter" "$joined_filters")
fi

attempt_no="${UK_ATTEMPT:-1}"
if [[ ! "$attempt_no" =~ ^[1-9][0-9]*$ ]]; then
  echo "check-unity-tests: UK_ATTEMPT には正の整数を指定すること（指定値: $attempt_no）" >&2
  exit 2
fi

unity_check_lockfile "sandbox" "check-unity-tests" || exit 3
unity_resolve_bin "sandbox" "check-unity-tests" || exit 3

tmpdir=$(mktemp -d) || exit 1
chmod 700 "$tmpdir"
log="$tmpdir/unity.log"
results="$tmpdir/results.xml"
unity_pid=""
finalized=0
interrupted_code=0
started_at=$(date -u +"%Y-%m-%dT%H:%M:%SZ")
run_id="unity-test-$(date -u +%Y%m%dT%H%M%SZ)-$$"
argv_json=$(python3 -c 'import json, sys; print(json.dumps(sys.argv[1:]))' "${raw_argv[@]+"${raw_argv[@]}"}")
tool_version="${UNITY_ACTUAL_VERSION}${UNITY_ACTUAL_REVISION:+ ($UNITY_ACTUAL_REVISION)}"

evidence_dir=""
if [ -n "${UK_EVIDENCE:-}" ]; then
  mkdir -p "$UK_EVIDENCE" || exit 1
  req_label="${UK_REQUIREMENT:-local}"
  req_label="${req_label//[^A-Za-z0-9._-]/_}"
  evidence_dir=$(mktemp -d "${UK_EVIDENCE%/}/${req_label}-$(date -u +%Y%m%dT%H%M%SZ)-XXXXXX") || exit 1
  chmod 700 "$evidence_dir"

  declare -a init_args=(
    "tools/check-engine-evidence.py"
    "init-attempt"
    "--kind" "unity-test"
    "--evidence-dir" "$evidence_dir"
    "--platform" "$platform"
    "--argv-json" "$argv_json"
    "--tool-version" "$tool_version"
    "--run-id" "$run_id"
    "--attempt" "$attempt_no"
    "--started-at" "$started_at"
  )
  for asm in "${assemblies[@]+"${assemblies[@]}"}"; do
    init_args+=("--assembly" "$asm")
  done
  for flt in "${filters[@]+"${filters[@]}"}"; do
    init_args+=("--filter" "$flt")
  done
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
      --kind unity-test \
      --exit-code "$rec_exit" \
      --file "unity.log=$log" \
      --file "results.xml=$results" 2> /dev/null || true
  fi
  rm -rf "$tmpdir"
}
trap cleanup EXIT
trap 'interrupted_code=130; exit 130' INT
trap 'interrupted_code=143; exit 143' TERM

"$UNITY_RESOLVED_BIN" -batchmode -nographics -projectPath sandbox -runTests -testPlatform "$platform" -testResults "$results" -logFile "$log" ${extra_args[@]+"${extra_args[@]}"} &
unity_pid=$!
wait "$unity_pid"
status=$?
unity_pid=""

declare -a verify_args=(
  "tools/check-engine-evidence.py"
  "verify-unity-test"
  "--xml" "$results"
  "--log" "$log"
  "--platform" "$platform"
  "--exit-code" "$status"
  "--argv-json" "$argv_json"
  "--tool-version" "$tool_version"
  "--run-id" "$run_id"
  "--attempt" "$attempt_no"
  "--started-at" "$started_at"
)

for asm in "${assemblies[@]+"${assemblies[@]}"}"; do
  verify_args+=("--assembly" "$asm")
done
for flt in "${filters[@]+"${filters[@]}"}"; do
  verify_args+=("--filter" "$flt")
done

if [ -n "${UK_PLAN:-}" ]; then
  verify_args+=("--plan" "$UK_PLAN" "--requirement" "$UK_REQUIREMENT")
elif [ -f "tools/verification-allowed-skips.json" ]; then
  verify_args+=("--allowed-skips" "tools/verification-allowed-skips.json")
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
