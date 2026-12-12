#!/bin/bash
# Unity EditMode / PlayMode テストの実行・結果検証スクリプト。
# sandbox プロジェクトに対して Unity Test Runner をバッチモード実行し、
# コンパイルエラー・Unity 終了コード・NUnit XML の実行件数および失敗件数を検証する。
# 使い方: tools/check-unity-tests.sh [--platform <EditMode|PlayMode>] [--assembly <name>] [--filter <expr>]
#         [--output-dir <新規ディレクトリ>] [Unity引数...]

# sh 起動時の構文エラー防止のため bash で再実行
if [ -z "${BASH_VERSION:-}" ]; then
  exec bash "$0" "$@"
fi

set -u
invoked_pwd="$(pwd)"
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
  --output-dir <ディレクトリ>     実行証拠の退避先。未使用のパスだけ指定でき、既存先は上書きしない。
                                  指定時は終了の仕方によらず Unity ログ、テスト XML、Unity の標準出力と
                                  標準エラー、伏せ字済みの起動引数、終了情報をここへ残す。
                                  未生成のものは欠けたままにし、終了情報へ missing と記録する
  -h, --help                      このヘルプを表示して終了する

環境変数:
  UNITY_BIN                       Unity Editor 実行ファイルのパス
EOF
}

platform="EditMode"
output_dir=""
output_dir_specified=0
evidence_started_at_utc=""
termination_signal="none"
tmpdir=""
log=""
results=""
unity_pid=""
unity_pid_record=""
status=""
declare -a assemblies=()
declare -a filters=()
declare -a extra_args=()
declare -a unity_command=()
declare -a evidence_secret_values=()

is_sensitive_arg() {
  local key="$1"
  case "$key" in
    -*) ;;
    *) return 1 ;;
  esac
  key="${key%%=*}"
  key="${key#-}"
  key="${key#-}"
  key="${key,,}"
  case "$key" in
    *password* | *passwd* | *secret* | *token* | *serial* | *credential* | *apikey* | *api-key* | \
      *username* | *user-name* | *private-key* | *keystore*)
      return 0
      ;;
  esac
  return 1
}

write_unity_args() {
  local -a sanitized=()
  local index=0
  local arg=""
  while [ "$index" -lt "${#unity_command[@]}" ]; do
    arg="${unity_command[$index]}"
    if is_sensitive_arg "$arg"; then
      if [[ "$arg" == *=* ]]; then
        evidence_secret_values+=("${arg#*=}")
        sanitized+=("${arg%%=*}=[REDACTED]")
      else
        sanitized+=("$arg")
        if [ $((index + 1)) -lt "${#unity_command[@]}" ]; then
          index=$((index + 1))
          evidence_secret_values+=("${unity_command[$index]}")
          sanitized+=("[REDACTED]")
        fi
      fi
    else
      sanitized+=("$arg")
    fi
    index=$((index + 1))
  done
  (
    set -C
    printf '%q\n' "${sanitized[@]}" > "$output_dir/unity-args.txt"
  )
}

copy_evidence_file() {
  # 秘密値を引数に置くとプロセス一覧から見えるため、標準入力で渡す
  if [ "${#evidence_secret_values[@]}" -gt 0 ]; then
    printf '%s\0' "${evidence_secret_values[@]}"
  fi | python3 -c '
import sys

secrets = [value for value in sys.stdin.buffer.read().split(b"\0") if value]
with open(sys.argv[1], "rb") as source:
    data = source.read()
for secret in sorted(secrets, key=len, reverse=True):
    data = data.replace(secret, b"[REDACTED]")
with open(sys.argv[2], "xb") as destination:
    destination.write(data)
' "$1" "$2"
}

evacuate_evidence_file() {
  if [ -z "$1" ] || [ ! -f "$1" ]; then
    printf 'missing'
    return 0
  fi
  if copy_evidence_file "$1" "$output_dir/$2"; then
    printf 'present'
  else
    printf 'save_failed'
  fi
}

save_evidence() {
  local script_rc="$1"
  local failed=0
  local unity_log_state=""
  local results_xml_state=""
  local unity_stdout_state=""
  local unity_stderr_state=""
  local unity_args_state="missing"
  local unity_started="false"
  # 時限は呼出側が管理するため、TERM を時限切れと断定しない
  local timed_out="false"
  local state=""

  unity_log_state="$(evacuate_evidence_file "$log" "unity.log")"
  results_xml_state="$(evacuate_evidence_file "$results" "results.xml")"
  if [ -n "$tmpdir" ]; then
    unity_stdout_state="$(evacuate_evidence_file "$tmpdir/unity-stdout.log" "unity-stdout.log")"
    unity_stderr_state="$(evacuate_evidence_file "$tmpdir/unity-stderr.log" "unity-stderr.log")"
  else
    unity_stdout_state="missing"
    unity_stderr_state="missing"
  fi
  for state in "$unity_log_state" "$results_xml_state" "$unity_stdout_state" "$unity_stderr_state"; do
    if [ "$state" = "save_failed" ]; then
      failed=1
    fi
  done
  if [ -f "$output_dir/unity-args.txt" ]; then
    unity_args_state="present"
  fi
  if [ -n "$unity_pid_record" ]; then
    unity_started="true"
  fi
  if [ "$termination_signal" = "TERM" ]; then
    timed_out="unknown"
  fi

  if [ "$failed" -ne 0 ] && [ "$script_rc" -eq 0 ]; then
    script_rc=1
  fi

  if ! (
    set -C
    {
      printf 'script=%s\n' "check-unity-tests.sh"
      printf 'platform=%s\n' "$platform"
      printf 'started_at_utc=%s\n' "$evidence_started_at_utc"
      printf 'finished_at_utc=%s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
      printf 'script_pid=%s\n' "$$"
      printf 'unity_pid=%s\n' "$unity_pid_record"
      printf 'unity_started=%s\n' "$unity_started"
      printf 'unity_exit_code=%s\n' "$status"
      printf 'script_exit_code=%s\n' "$script_rc"
      printf 'termination_signal=%s\n' "$termination_signal"
      printf 'timed_out=%s\n' "$timed_out"
      printf 'unity_args=%s\n' "$unity_args_state"
      printf 'unity_log=%s\n' "$unity_log_state"
      printf 'results_xml=%s\n' "$results_xml_state"
      printf 'unity_stdout=%s\n' "$unity_stdout_state"
      printf 'unity_stderr=%s\n' "$unity_stderr_state"
    } > "$output_dir/exit-info.txt"
  ); then
    failed=1
  fi
  return "$failed"
}

cleanup() {
  local script_rc=$?
  trap - EXIT
  trap '' INT TERM
  if [ -n "$unity_pid" ] && kill -0 "$unity_pid" 2> /dev/null; then
    kill "$unity_pid" 2> /dev/null || true
    wait "$unity_pid" 2> /dev/null
    status=$?
  fi
  unity_pid=""
  if [ -n "$output_dir" ] && ! save_evidence "$script_rc"; then
    echo "check-unity-tests: 実行証拠の退避に失敗した: $output_dir" >&2
    if [ -n "$tmpdir" ]; then
      echo "check-unity-tests: 一時ディレクトリを削除せず残す: $tmpdir" >&2
    fi
    if [ "$script_rc" -eq 0 ]; then
      script_rc=1
    fi
    exit "$script_rc"
  fi
  if [ -n "$tmpdir" ]; then
    rm -rf "$tmpdir"
  fi
  exit "$script_rc"
}

while [ "$#" -gt 0 ]; do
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
    --output-dir)
      if [ "$#" -lt 2 ] || [ -z "$2" ] || [[ "$2" == -* ]]; then
        echo "check-unity-tests: --output-dir にはディレクトリパスが必要" >&2
        exit 2
      fi
      if [ "$output_dir_specified" -eq 1 ]; then
        echo "check-unity-tests: --output-dir は 1 回だけ指定できる" >&2
        exit 2
      fi
      output_dir="$2"
      output_dir_specified=1
      shift 2
      ;;
    --output-dir=*)
      val="${1#--output-dir=}"
      if [ -z "$val" ] || [[ "$val" == -* ]]; then
        echo "check-unity-tests: --output-dir にはディレクトリパスが必要" >&2
        exit 2
      fi
      if [ "$output_dir_specified" -eq 1 ]; then
        echo "check-unity-tests: --output-dir は 1 回だけ指定できる" >&2
        exit 2
      fi
      output_dir="$val"
      output_dir_specified=1
      shift
      ;;
    -logFile | -testResults | -projectPath | -testPlatform)
      echo "check-unity-tests: $1 はスクリプト管理項目のため指定できない" >&2
      exit 2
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

if [ "${#assemblies[@]}" -gt 0 ]; then
  joined_assemblies=$(IFS=';'; echo "${assemblies[*]}")
  extra_args+=("-assemblyNames" "$joined_assemblies")
fi
if [ "${#filters[@]}" -gt 0 ]; then
  joined_filters=$(IFS=';'; echo "${filters[*]}")
  extra_args+=("-testFilter" "$joined_filters")
fi

if [ "$output_dir_specified" -eq 1 ]; then
  case "$output_dir" in
    /*) ;;
    *) output_dir="$invoked_pwd/$output_dir" ;;
  esac
  if ! mkdir -p -- "$(dirname -- "$output_dir")"; then
    echo "check-unity-tests: --output-dir の親ディレクトリを作成できない: $output_dir" >&2
    exit 2
  fi
  if ! mkdir -- "$output_dir" 2> /dev/null; then
    echo "check-unity-tests: --output-dir を新規作成できない。既存先は上書きしない: $output_dir" >&2
    exit 2
  fi
  evidence_started_at_utc="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
fi

trap cleanup EXIT
trap 'termination_signal="INT"; exit 130' INT
trap 'termination_signal="TERM"; exit 143' TERM

unity_check_lockfile "sandbox" "check-unity-tests" || exit 1
unity_resolve_bin "sandbox" "check-unity-tests" || exit 1

tmpdir=$(mktemp -d) || exit 1
log="$tmpdir/unity.log"
results="$tmpdir/results.xml"

unity_command=(
  "$UNITY_RESOLVED_BIN" -batchmode -nographics -projectPath sandbox -runTests
  -testPlatform "$platform" -testResults "$results" -logFile "$log"
)
if [ "${#extra_args[@]}" -gt 0 ]; then
  unity_command+=("${extra_args[@]}")
fi

if [ -n "$output_dir" ]; then
  if ! write_unity_args; then
    echo "check-unity-tests: 起動引数を退避できない: $output_dir/unity-args.txt" >&2
    exit 1
  fi
  "${unity_command[@]}" > "$tmpdir/unity-stdout.log" 2> "$tmpdir/unity-stderr.log" &
else
  "${unity_command[@]}" &
fi
unity_pid=$!
unity_pid_record="$unity_pid"
wait "$unity_pid"
status=$?
unity_pid=""

if grep -qE '(: error CS[0-9]{4}:|Compilation failed|Scripts have compiler errors)' "$log"; then
  echo "check-unity-tests: コンパイルエラーがある" >&2
  grep -E '(: error CS[0-9]{4}:|Compilation failed|Scripts have compiler errors)' "$log" | head -20 >&2
  exit 1
fi

if [ ! -s "$results" ]; then
  echo "check-unity-tests: テスト結果 XML が生成されなかった（Unity 終了コード $status）" >&2
  grep -E "Exception|Error:|Aborting" "$log" | head -20 >&2
  exit 1
fi

summary=$(python3 - "$results" <<'PY'
import sys
import xml.etree.ElementTree as ET

root = ET.parse(sys.argv[1]).getroot()
result = root.attrib.get("result", "")
total = int(root.attrib.get("total", 0))
passed = int(root.attrib.get("passed", 0))
failed = int(root.attrib.get("failed", 0))
inconclusive = int(root.attrib.get("inconclusive", 0))
skipped = int(root.attrib.get("skipped", 0))
print(f"{result} {total} {passed} {failed} {inconclusive} {skipped}")
if failed > 0 or inconclusive > 0 or result != "Passed":
    for elem in root.iter():
        if elem.tag in ("test-case", "test-suite") and elem.attrib.get("result") in ("Failed", "Inconclusive"):
            name = elem.attrib.get("fullname") or elem.attrib.get("name") or "(unknown)"
            msg_elem = elem.find("./failure/message")
            msg = f" - {msg_elem.text.strip()}" if msg_elem is not None and msg_elem.text else ""
            if elem.tag == "test-case" or msg:
                print(f"{elem.attrib.get('result').upper()}: {name}{msg}", file=sys.stderr)
PY
)
parse_status=$?
if [ "$parse_status" -ne 0 ]; then
  echo "check-unity-tests: テスト結果 XML の解析に失敗した" >&2
  exit 1
fi

read -r run_result total passed failed inconclusive skipped <<< "$summary"

if [ "$total" -eq 0 ]; then
  echo "check-unity-tests: 実行されたテストが 0 件のため失敗扱いとする（--assembly / --filter を確認）" >&2
  exit 1
fi

if [ "$status" -ne 0 ] || [ "$failed" -gt 0 ] || [ "$inconclusive" -gt 0 ] || [ "$run_result" != "Passed" ]; then
  echo "check-unity-tests: $platform テストが失敗した（Unity 終了コード $status, result=$run_result, total=$total, passed=$passed, failed=$failed, inconclusive=$inconclusive, skipped=$skipped）" >&2
  exit 1
fi

echo "check-unity-tests: OK (platform=$platform, total=$total, passed=$passed, failed=$failed, inconclusive=$inconclusive, skipped=$skipped)"
exit 0
