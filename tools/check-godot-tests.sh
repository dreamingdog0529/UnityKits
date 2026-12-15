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
started_at="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"
run_id="godot-test-$(date -u +%Y%m%dT%H%M%SZ)-$$"

evidence_dir=""
if [ -n "${UK_EVIDENCE:-}" ]; then
  mkdir -p "$UK_EVIDENCE" || exit 1
  req_label="${UK_REQUIREMENT:-godot-local}"
  req_label="${req_label//[^A-Za-z0-9._-]/_}"
  evidence_dir="$(mktemp -d "${UK_EVIDENCE%/}/${req_label}-$(date -u +%Y%m%dT%H%M%SZ)-XXXXXX")" || exit 1
  chmod 700 "$evidence_dir"
fi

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
build_status=0
build_start="$(date +%s%3N)"
if ! dotnet build "$CSPROJ_PATH" -c Debug -warnaserror --nologo --disable-build-servers >"$build_log" 2>&1; then
  build_status=$?
  echo "${LOG_PREFIX}: sandbox-godot のビルドに失敗" >&2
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
argv_json="$(python3 -c 'import json, sys; print(json.dumps(sys.argv[1:]))' "${raw_argv[@]+"${raw_argv[@]}"}")"
filters_json="$(python3 -c 'import json, sys; print(json.dumps(sys.argv[1:]))' "${filters[@]+"${filters[@]}"}")"
tool_version="${GODOT_RESOLVED_VERSION_RAW:-${GODOT_VERSION:-}}"

python3 - \
  "$build_log" \
  "$run_log" \
  "$results_json" \
  "$build_status" \
  "$godot_status" \
  "$timed_out" \
  "$build_ms" \
  "$run_ms" \
  "$quit_after" \
  "$timeout_sec" \
  "$started_at" \
  "$run_id" \
  "$tool_version" \
  "$argv_json" \
  "$filters_json" \
  "${UK_PLAN:-}" \
  "${UK_REQUIREMENT:-}" \
  "$evidence_dir" <<'PY'
import hashlib
import json
import re
import shutil
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path

(
    build_log_s,
    run_log_s,
    results_json_s,
    build_status_s,
    godot_status_s,
    timed_out_s,
    build_ms_s,
    run_ms_s,
    quit_after_s,
    timeout_sec_s,
    started_at,
    fallback_run_id,
    tool_version,
    argv_json,
    filters_json,
    plan_s,
    req_id,
    evidence_dir_s,
) = sys.argv[1:19]

build_log = Path(build_log_s)
run_log = Path(run_log_s)
results_json = Path(results_json_s)
build_status = int(build_status_s)
godot_status = int(godot_status_s)
timed_out = int(timed_out_s) != 0
build_ms = int(build_ms_s)
run_ms = int(run_ms_s)
argv_list = json.loads(argv_json)
actual_filters = [str(x) for x in json.loads(filters_json)]


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def git_head_and_tree() -> tuple[str, str]:
    try:
        head = subprocess.check_output(
            ["git", "rev-parse", "HEAD"], stderr=subprocess.DEVNULL, text=True
        ).strip()
        tree = subprocess.check_output(
            ["git", "rev-parse", "HEAD^{tree}"], stderr=subprocess.DEVNULL, text=True
        ).strip()
        return head, tree
    except Exception:
        return "", ""


def is_strict_int(val: object) -> bool:
    return isinstance(val, int) and not isinstance(val, bool)


scope = "local"
plan_sha256 = ""
plan_run = ""
plan_filters: list[str] = []
required_cases: list[str] = []
failures: list[str] = []

if plan_s:
    scope = "plan"
    plan_path = Path(plan_s)
    plan_data = json.loads(plan_path.read_text(encoding="utf-8"))
    plan_sha256 = sha256_file(plan_path)
    plan_run = str(plan_data.get("run") or "")
    matched = [r for r in plan_data.get("requirements", []) if isinstance(r, dict) and r.get("id") == req_id]
    req_data = matched[0]
    if isinstance(req_data.get("filters"), list):
        plan_filters = [str(x) for x in req_data["filters"]]
    if isinstance(req_data.get("requiredCases"), list):
        required_cases = [str(x) for x in req_data["requiredCases"]]
    if plan_filters and sorted(set(plan_filters)) != sorted(set(actual_filters)):
        failures.append(
            f"filter 引数不一致: plan={sorted(set(plan_filters))} actual={sorted(set(actual_filters))}"
        )

effective_exit = build_status if build_status != 0 else godot_status
summary: dict[str, object] = {
    "total": 0,
    "passed": 0,
    "failed": 0,
    "elapsedMs": 0.0,
    "buildMs": build_ms,
    "headlessMs": run_ms,
    "caseNames": [],
}

if build_status != 0:
    failures.append(f"sandbox-godot のビルドに失敗 (exit={build_status})")
else:
    if timed_out:
        failures.append(f"Godot ヘッドレス実行がタイムアウト ({timeout_sec_s}s, exit={godot_status})")

    if run_log.exists():
        run_text = run_log.read_text(encoding="utf-8", errors="replace")
        err_lines = [
            f"{idx}:{line}"
            for idx, line in enumerate(run_text.splitlines(), 1)
            if re.search(r"(SCRIPT ERROR:|ObjectDB instances leaked)", line)
        ]
        if err_lines:
            failures.append(f"Godot 実行ログにランタイムエラーまたはリークを検出 ({len(err_lines)} 件)")
            for line in err_lines[:20]:
                print(line, file=sys.stderr)

    if not results_json.exists() or results_json.stat().st_size == 0:
        if godot_status == 0:
            failures.append(
                f"結果 JSON が生成されなかった（--quit-after {quit_after_s} 到達による途中終了の可能性）"
            )
        else:
            failures.append(f"結果 JSON が生成されなかった (exit={godot_status})")
        if run_log.exists():
            tail_lines = run_log.read_text(encoding="utf-8", errors="replace").splitlines()[-40:]
            for line in tail_lines:
                print(line, file=sys.stderr)
    else:
        try:
            data = json.loads(results_json.read_text(encoding="utf-8"))
        except Exception as ex:
            failures.append(f"結果 JSON の解析に失敗: {ex}")
            data = None

        if data is not None:
            if not isinstance(data, dict):
                failures.append("結果 JSON のルートがオブジェクトでない")
            else:
                reported_total = data.get("Total")
                reported_passed = data.get("Passed")
                reported_failed = data.get("Failed")
                elapsed_raw = data.get("ElapsedMs", 0.0)
                cases = data.get("Cases")

                if not (
                    is_strict_int(reported_total)
                    and is_strict_int(reported_passed)
                    and is_strict_int(reported_failed)
                ):
                    failures.append(
                        f"Total/Passed/Failed が整数でない: Total={reported_total!r}, Passed={reported_passed!r}, Failed={reported_failed!r}"
                    )

                if not isinstance(cases, list):
                    failures.append("Cases が配列でない")
                    cases = []

                recalc_passed = 0
                recalc_failed = 0
                seen_names: set[str] = set()
                case_map: dict[str, bool] = {}

                for idx, item in enumerate(cases):
                    if not isinstance(item, dict):
                        failures.append(f"Cases[{idx}] がオブジェクトでない")
                        continue
                    name = item.get("Name")
                    passed_flag = item.get("Passed")
                    if not isinstance(name, str) or not name.strip():
                        failures.append(f"Cases[{idx}].Name が空または文字列でない")
                        continue
                    if not isinstance(passed_flag, bool):
                        failures.append(f"Cases[{idx}].Passed ({name}) が真偽値でない: {passed_flag!r}")
                        continue
                    if name in seen_names:
                        failures.append(f"Cases に重複ケース名がある: {name}")
                        continue
                    seen_names.add(name)
                    case_map[name] = passed_flag
                    if passed_flag:
                        recalc_passed += 1
                    else:
                        recalc_failed += 1
                        err_msg = item.get("Error") or ""
                        print(f"FAIL {name}: {err_msg}", file=sys.stderr)

                recalc_total = recalc_passed + recalc_failed
                try:
                    elapsed_ms = float(elapsed_raw)
                except Exception:
                    elapsed_ms = 0.0

                summary["total"] = recalc_total
                summary["passed"] = recalc_passed
                summary["failed"] = recalc_failed
                summary["elapsedMs"] = round(elapsed_ms, 1)
                summary["caseNames"] = sorted(seen_names)

                if is_strict_int(reported_total) and is_strict_int(reported_passed) and is_strict_int(reported_failed):
                    if reported_total != reported_passed + reported_failed:
                        failures.append(
                            f"集計不整合: Total({reported_total}) != Passed({reported_passed}) + Failed({reported_failed})"
                        )
                    if (reported_total, reported_passed, reported_failed) != (
                        recalc_total,
                        recalc_passed,
                        recalc_failed,
                    ):
                        failures.append(
                            f"Cases 再集計とヘッダ集計の不整合: reported=({reported_total},{reported_passed},{reported_failed}) "
                            f"recalc=({recalc_total},{recalc_passed},{recalc_failed})"
                        )

                if recalc_total == 0:
                    failures.append("実行されたテストが 0 件のため失敗扱いとする（--filter を確認）")

                if recalc_failed > 0:
                    failures.append(
                        f"テスト失敗 (total={recalc_total}, passed={recalc_passed}, failed={recalc_failed})"
                    )

                if actual_filters and seen_names:
                    for name in sorted(seen_names):
                        low_name = name.lower()
                        if not any(f.lower() in low_name for f in actual_filters):
                            failures.append(f"フィルタ不一致のケースが実行された: {name}")
                    for flt in actual_filters:
                        low_f = flt.lower()
                        if not any(low_f in name.lower() for name in seen_names):
                            failures.append(f"指定フィルタに一致するケースが 0 件: {flt}")

                for req_case in required_cases:
                    if req_case not in case_map:
                        failures.append(f"必須ケースが欠落している: {req_case}")
                    elif not case_map[req_case]:
                        failures.append(f"必須ケースが失敗している: {req_case}")

    if godot_status != 0 and not timed_out:
        failures.append(f"Godot 終了コードが非 0 ({godot_status})")

verdict_ok = len(failures) == 0
head_sha, tree_sha = git_head_and_tree()

attempt_meta: dict[str, object] = {
    "schema": 1,
    "kind": "godot-test",
    "scope": scope,
    "head": head_sha,
    "tree": tree_sha,
    "run": plan_run or fallback_run_id,
    "id": req_id or "local",
    "attempt": 1,
    "filters": actual_filters,
    "toolVersion": tool_version,
    "argv": argv_list,
    "exit": effective_exit,
    "planSha256": plan_sha256,
    "startedAt": started_at,
    "finishedAt": datetime.now(timezone.utc).isoformat(),
    "passed": verdict_ok,
    "failures": failures,
    "evidence": [],
    "summary": summary,
}

if evidence_dir_s:
    ev_dir = Path(evidence_dir_s)
    ev_dir.mkdir(parents=True, exist_ok=True)
    evidence_entries: list[dict[str, str]] = []
    for dest_name, src_path in (
        ("build.log", build_log),
        ("godot.log", run_log),
        ("results.json", results_json),
    ):
        if src_path.exists():
            dest_path = ev_dir / dest_name
            shutil.copy2(src_path, dest_path)
            evidence_entries.append({"path": dest_name, "sha256": sha256_file(dest_path)})
    attempt_meta["evidence"] = evidence_entries
    (ev_dir / "attempt.json").write_text(
        json.dumps(attempt_meta, ensure_ascii=False, indent=2) + "\n",
        encoding="utf-8",
    )

if not verdict_ok:
    for msg in failures[:20]:
        print(f"check-godot-tests: FAIL: {msg}", file=sys.stderr)
    sys.exit(1)

print(
    f"check-godot-tests: OK (total={summary['total']}, passed={summary['passed']}, "
    f"failed={summary['failed']}, build={build_ms}ms, headless={run_ms}ms, test={summary['elapsedMs']:.1f}ms)"
)
sys.exit(0)
PY
exit $?
