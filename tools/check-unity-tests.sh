#!/bin/bash
# Unity EditMode テストの実行・結果検証スクリプト。
# sandbox プロジェクトに対して Unity Test Runner (EditMode) をバッチモード実行し、
# コンパイルエラー・Unity 終了コード・NUnit XML の実行件数および失敗件数を検証する。
# 使い方: tools/check-unity-tests.sh [--assembly <name>] [--filter <expr>] [Unity引数...]

# sh 起動時の構文エラー防止のため bash で再実行
if [ -z "${BASH_VERSION:-}" ]; then
  exec bash "$0" "$@"
fi

set -u
cd "$(dirname "$0")/.." || exit 1

usage() {
  cat <<'EOF'
使い方:
  tools/check-unity-tests.sh [オプション] [Unity引数...]

オプション:
  --assembly <アセンブリ名>   -assemblyNames として Unity へ渡す（複数指定可）
  --filter <フィルタ式>       -testFilter として Unity へ渡す（複数指定可）
  -h, --help                  このヘルプを表示して終了する

環境変数:
  UNITY_BIN                   Unity Editor 実行ファイルのパス
EOF
}

declare -a assemblies=()
declare -a filters=()
declare -a extra_args=()
while [ "$#" -gt 0 ]; do
  case "$1" in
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

if [ "${#assemblies[@]}" -gt 0 ]; then
  joined_assemblies=$(IFS=';'; echo "${assemblies[*]}")
  extra_args+=("-assemblyNames" "$joined_assemblies")
fi
if [ "${#filters[@]}" -gt 0 ]; then
  joined_filters=$(IFS=';'; echo "${filters[*]}")
  extra_args+=("-testFilter" "$joined_filters")
fi

UNITY_BIN=${UNITY_BIN:-}
if [ -z "$UNITY_BIN" ]; then
  project_version=""
  if [ -f "sandbox/ProjectSettings/ProjectVersion.txt" ]; then
    project_version=$(awk -F': ' '/^m_EditorVersion:/ { gsub(/\r/, "", $2); print $2; exit }' sandbox/ProjectSettings/ProjectVersion.txt)
  fi
  if [ -n "${HOME:-}" ] && [ -n "$project_version" ] && [ -x "$HOME/Unity/Hub/Editor/$project_version/Editor/Unity" ]; then
    UNITY_BIN="$HOME/Unity/Hub/Editor/$project_version/Editor/Unity"
  elif command -v Unity > /dev/null 2>&1; then
    UNITY_BIN=$(command -v Unity)
  elif [ -n "${HOME:-}" ]; then
    UNITY_BIN=$(ls -d "$HOME"/Unity/Hub/Editor/*/Editor/Unity 2> /dev/null | sort -V | tail -1)
  fi
fi
if [ -z "$UNITY_BIN" ] || [ ! -x "$UNITY_BIN" ]; then
  echo "check-unity-tests: Unity が見つからない。UNITY_BIN で場所を指定する" >&2
  exit 1
fi

if [ -e "sandbox/Temp/UnityLockfile" ]; then
  echo "check-unity-tests: sandbox/Temp/UnityLockfile が存在するため中止する（他の Unity プロセスが実行中）" >&2
  exit 1
fi

tmpdir=$(mktemp -d) || exit 1
log="$tmpdir/unity.log"
results="$tmpdir/results.xml"
unity_pid=""

cleanup() {
  if [ -n "$unity_pid" ] && kill -0 "$unity_pid" 2> /dev/null; then
    kill "$unity_pid" 2> /dev/null || true
    wait "$unity_pid" 2> /dev/null || true
  fi
  rm -rf "$tmpdir"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

"$UNITY_BIN" -batchmode -nographics -projectPath sandbox -runTests -testPlatform EditMode -testResults "$results" -logFile "$log" ${extra_args[@]+"${extra_args[@]}"} &
unity_pid=$!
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
  echo "check-unity-tests: EditMode テストが失敗した（Unity 終了コード $status, result=$run_result, total=$total, passed=$passed, failed=$failed, inconclusive=$inconclusive, skipped=$skipped）" >&2
  exit 1
fi

echo "check-unity-tests: OK (total=$total, passed=$passed, failed=$failed, inconclusive=$inconclusive, skipped=$skipped)"
exit 0
