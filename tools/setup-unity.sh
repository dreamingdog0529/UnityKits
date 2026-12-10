#!/usr/bin/env bash
# Unity 開発環境の統合セットアップ・無変更診断・btrfs プールベース更新スクリプト
# 既定実行: Editor 確認 -> ツール確認・復元 -> アナライザ/NuGet 準備 -> 初回インポート焼成
# --no-import: 初回インポート焼成をスキップ
# --update-pool-base: 焼成済みの sandbox/Library と sandbox/Assets/Packages を btrfs プールベースへ安全同期
# --check: 変更を加えずに前提と整合性のみを診断
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
cd "$ROOT"

PROJECT_DIR="sandbox"
LOG_PREFIX="setup-unity"
# _shared/scripts/init-worktree.sh と共有するプールベース配置規約: $WT_POOL_DIR/_base/<project>/<PROJECT_DIR>
readonly WT_POOL_BASE_SUBDIR="_base"
readonly POOL_FREE_MARGIN_KB=524288

readonly ANALYZER_DLLS=(
  "packages/Audio/Unity/Analyzers/UnityKits.Audio.SourceGenerator.dll"
  "packages/Core/Unity/Analyzers/UnityKits.Time.SourceGenerator.dll"
  "packages/MasterSerializer/Unity/Analyzers/UnityKits.MasterSerializer.SourceGenerator.dll"
  "packages/SaveData/Unity/Analyzers/UnityKits.SaveData.SourceGenerator.dll"
)

source "${ROOT}/tools/lib/resolve-unity.sh"

usage() {
  cat <<'EOF'
使い方: bash tools/setup-unity.sh [オプション]

Unity 開発環境（Editor・ツール前提・アナライザ・NuGet パッケージ・初回インポート）を
冪等にセットアップ、または無変更で診断する。

オプション:
  --check             変更を加えず Editor・ツール・Lockfile・アナライザ・Assets/Packages 整合のみ診断
  --no-import         初回インポート焼成（Unity -batchmode -quit）をスキップ
  --update-pool-base  既定セットアップと焼成の完了後に sandbox/Library と sandbox/Assets/Packages を
                      btrfs プールベースへ安全に同期・更新（--check 併用不可、--no-import 併用時は
                      焼成をスキップし既存の焼成済みキャッシュを検証して同期）
  -h, --help          このヘルプを表示

環境変数:
  UNITY_BIN           使用する Unity 実行ファイルパスを明示指定
  WT_POOL_DIR         btrfs ワークツリープールパスを明示指定（既定: ${HOME}/work/wt-pool）

終了コード:
  0  成功 / 診断合格
  1  前提不足・不整合・ワークツリーガード・プール未マウント・実行失敗
  2  引数不正
EOF
}

log_ok() { printf '[OK] %s: %s\n' "$LOG_PREFIX" "$*"; }
log_info() { printf '[INFO] %s: %s\n' "$LOG_PREFIX" "$*"; }
log_warn() { printf '[WARN] %s: %s\n' "$LOG_PREFIX" "$*" >&2; }
log_error() { printf '[ERROR] %s: %s\n' "$LOG_PREFIX" "$*" >&2; }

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

is_linked_worktree() {
  local git_dir=""
  local git_common_dir=""
  local real_git_dir=""
  local real_common_dir=""

  # リンクワークツリーの .git は通常ファイルのため git 不在時でも安全側で検知する
  if [ -f "${ROOT}/.git" ]; then
    return 0
  fi

  if ! command -v git >/dev/null 2>&1; then
    return 1
  fi

  git_dir="$(env -u GIT_DIR -u GIT_WORK_TREE git -C "$ROOT" rev-parse --git-dir 2>/dev/null || true)"
  git_common_dir="$(env -u GIT_DIR -u GIT_WORK_TREE git -C "$ROOT" rev-parse --git-common-dir 2>/dev/null || true)"
  if [ -z "$git_dir" ] || [ -z "$git_common_dir" ]; then
    return 1
  fi
  case "$git_dir" in
    /*) ;;
    *) git_dir="${ROOT}/${git_dir}" ;;
  esac
  case "$git_common_dir" in
    /*) ;;
    *) git_common_dir="${ROOT}/${git_common_dir}" ;;
  esac
  real_git_dir="$(cd "$git_dir" 2>/dev/null && pwd -P || true)"
  real_common_dir="$(cd "$git_common_dir" 2>/dev/null && pwd -P || true)"
  [ -n "$real_git_dir" ] && [ -n "$real_common_dir" ] && [ "$real_git_dir" != "$real_common_dir" ]
}

get_main_repo_dir() {
  local git_common_dir=""
  local real_common_dir=""

  if ! command -v git >/dev/null 2>&1; then
    return 0
  fi
  git_common_dir="$(env -u GIT_DIR -u GIT_WORK_TREE git -C "$ROOT" rev-parse --git-common-dir 2>/dev/null || true)"
  if [ -z "$git_common_dir" ]; then
    return 0
  fi
  case "$git_common_dir" in
    /*) ;;
    *) git_common_dir="${ROOT}/${git_common_dir}" ;;
  esac
  real_common_dir="$(cd "$git_common_dir" 2>/dev/null && pwd -P || true)"
  case "$real_common_dir" in
    */.git) printf '%s\n' "${real_common_dir%/.git}" ;;
    *) printf '%s\n' "$real_common_dir" ;;
  esac
}

print_unity_install_guidance() {
  local expected_ver="${UNITY_EXPECTED_VERSION:-}"
  local expected_rev="${UNITY_EXPECTED_REVISION:-}"

  if [ -n "$expected_ver" ] && [ -n "$expected_rev" ]; then
    log_error "Unity Hub CLI 導入例: unityhub -- --headless install --version ${expected_ver} --changeset ${expected_rev}"
    log_error "手動導入手順: Unity Hub GUI または Unity Download Archive から ${expected_ver} (${expected_rev}) を導入し、標準パスまたは UNITY_BIN=/path/to/Unity で指定"
  elif [ -n "$expected_ver" ]; then
    log_error "Unity Hub CLI 導入例: unityhub -- --headless install --version ${expected_ver}"
    log_error "手動導入手順: Unity Hub GUI または Unity Download Archive から ${expected_ver} を導入し、標準パスまたは UNITY_BIN=/path/to/Unity で指定"
  else
    log_error "手動導入手順: ${PROJECT_DIR}/ProjectSettings/ProjectVersion.txt のバージョンを確認し、Unity Hub または UNITY_BIN=/path/to/Unity で指定"
  fi
}

check_unity_editor() {
  if unity_resolve_bin "$PROJECT_DIR" "$LOG_PREFIX"; then
    local rev_note=""
    if [ -n "${UNITY_ACTUAL_REVISION:-}" ]; then
      rev_note=" (${UNITY_ACTUAL_REVISION})"
    fi
    log_ok "Unity Editor: ${UNITY_RESOLVED_BIN} (${UNITY_ACTUAL_VERSION}${rev_note})"
    return 0
  fi
  print_unity_install_guidance
  return 1
}

check_and_prepare_tools() {
  local check_only="$1"
  local on_worktree="$2"
  local failed=0
  local dotnet_ver=""
  local csharpier_ver=""
  local nfu_out=""

  if command -v dotnet >/dev/null 2>&1; then
    dotnet_ver="$(dotnet --version 2>/dev/null || true)"
    log_ok "dotnet: $(command -v dotnet) (${dotnet_ver:-unknown})"
  else
    log_error "dotnet コマンドが見つからない（\$HOME/dotnet または PATH を確認）"
    failed=1
  fi

  if [ "$failed" -eq 0 ]; then
    if csharpier_ver="$(dotnet csharpier --version 2>/dev/null)"; then
      log_ok "csharpier: ${csharpier_ver}"
    elif [ "$check_only" -eq 1 ]; then
      log_error "csharpier ローカルツールが未復元（dotnet tool restore を実行）"
      failed=1
    else
      log_info "csharpier 未復元のため dotnet tool restore を実行"
      if dotnet tool restore --verbosity quiet && csharpier_ver="$(dotnet csharpier --version 2>/dev/null)"; then
        log_ok "csharpier 復元完了: ${csharpier_ver}"
      else
        log_error "dotnet tool restore による csharpier 復元に失敗"
        failed=1
      fi
    fi
  fi

  if command -v nugetforunity >/dev/null 2>&1; then
    # NuGetForUnity.Cli 4.5.0 は --help でも終了コード 1 を返すため出力内容で起動可否を判定する
    nfu_out="$(nugetforunity --help 2>&1 || true)"
    case "$nfu_out" in
      *"Usage:"*)
        log_ok "nugetforunity: $(command -v nugetforunity)"
        ;;
      *)
        if [ "$check_only" -eq 1 ] && [ "$on_worktree" -eq 1 ]; then
          log_warn "nugetforunity は存在するが起動できない（ワークツリー上では直接復元を行わないため警告のみ）"
        else
          log_error "nugetforunity は存在するが起動できない（DOTNET_ROOT と DOTNET_ROLL_FORWARD=LatestMajor を確認）"
          if [ -n "$nfu_out" ]; then
            printf '%s\n' "$nfu_out" >&2
          fi
          failed=1
        fi
        ;;
    esac
  else
    if [ "$check_only" -eq 1 ] && [ "$on_worktree" -eq 1 ]; then
      log_warn "nugetforunity CLI が見つからない（ワークツリー上では直接復元を行わないため警告のみ）"
    else
      log_error "nugetforunity CLI が見つからない（dotnet tool install -g NuGetForUnity.Cli で導入）"
      failed=1
    fi
  fi

  if command -v python3 >/dev/null 2>&1; then
    log_ok "python3: $(command -v python3)"
  else
    log_error "python3 コマンドが見つからない"
    failed=1
  fi

  return "$failed"
}

check_analyzers_consistency() {
  local failed=0
  local dll=""
  local src_dll="eng/analyzers/Microsoft.Unity.Analyzers.dll"
  local src_meta="eng/analyzers/Microsoft.Unity.Analyzers.dll.meta"
  local dst_dir="${PROJECT_DIR}/Assets/RoslynAnalyzers"
  local dst_dll="${dst_dir}/Microsoft.Unity.Analyzers.dll"
  local dst_meta="${dst_dir}/Microsoft.Unity.Analyzers.dll.meta"

  for dll in "${ANALYZER_DLLS[@]}"; do
    if [ ! -f "$dll" ]; then
      log_error "SourceGenerator DLL が未配置: ${dll}"
      failed=1
    fi
    if [ ! -f "${dll}.meta" ]; then
      log_error "SourceGenerator .dll.meta が未配置: ${dll}.meta"
      failed=1
    fi
  done

  if [ ! -f "$src_dll" ] || [ ! -f "$src_meta" ]; then
    log_error "参照元の Unity アナライザが欠損: eng/analyzers/Microsoft.Unity.Analyzers.dll(.meta)"
    failed=1
  fi

  if [ ! -f "${dst_dir}.meta" ]; then
    log_error "Unity アナライザフォルダ .meta が未配置: ${dst_dir}.meta"
    failed=1
  fi
  if [ ! -f "$dst_dll" ] || [ ! -f "$dst_meta" ]; then
    log_error "Unity アナライザが未配置: ${dst_dir}"
    failed=1
  elif [ -f "$src_dll" ] && [ -f "$src_meta" ]; then
    if ! cmp -s "$src_dll" "$dst_dll" || ! cmp -s "$src_meta" "$dst_meta"; then
      log_error "Unity アナライザが eng/analyzers/ と不一致: ${dst_dir}"
      failed=1
    fi
  fi

  if [ "$failed" -eq 0 ]; then
    log_ok "アナライザ配置整合: SourceGenerator 4 件 + Microsoft.Unity.Analyzers 一致"
  fi
  return "$failed"
}

check_analyzer_meta_editor_disabled() {
  local meta_file="$1"
  awk '
    {
      sub(/\r$/, "")
      if (/^[[:space:]]*#/) next

      if (/^[[:space:]]*('\''?Exclude Editor'\''?|"Exclude Editor"):[[:space:]]*1([[:space:]]|$)/) {
        exclude_editor = 1
      }

      if (/^[[:space:]]*platformData:[[:space:]]*$/) {
        in_platform_data = 1
        match($0, /^[[:space:]]*/)
        pd_indent = RLENGTH
        section = ""
        next
      }

      if (in_platform_data) {
        match($0, /^[[:space:]]*/)
        indent = RLENGTH
        if (indent <= pd_indent && !/^[[:space:]]*-/ && !/^[[:space:]]*$/) {
          in_platform_data = 0
          section = ""
          next
        }

        if (/^[[:space:]]*-[[:space:]]*first:[[:space:]]*$/) {
          section = ""
          next
        }

        if (/^[[:space:]]+Any:([[:space:]]*Any)?[[:space:]]*$/ || /^[[:space:]]+:[[:space:]]*Any[[:space:]]*$/) {
          section = "Any"
          next
        }
        if (/^[[:space:]]+Editor:([[:space:]]*Editor)?[[:space:]]*$/) {
          section = "Editor"
          next
        }

        if (/^[[:space:]]+(second|settings):[[:space:]]*$/) {
          next
        }

        if (indent == pd_indent + 2 && /^[[:space:]]+[A-Za-z0-9_]+:[[:space:]]*$/) {
          section = ""
          next
        }

        if (section == "Any" && /^[[:space:]]+enabled:[[:space:]]*0([[:space:]]|$)/) {
          any_disabled = 1
        } else if (section == "Editor" && /^[[:space:]]+enabled:[[:space:]]*0([[:space:]]|$)/) {
          editor_disabled = 1
        }
      }
    }
    END {
      exit ((exclude_editor || (any_disabled && editor_disabled)) ? 0 : 1)
    }
  ' "$meta_file"
}

check_unity_packages_consistency() {
  local pkg_config="${PROJECT_DIR}/Assets/packages.config"
  local pkg_root="${PROJECT_DIR}/Assets/Packages"
  local failed=0
  local pkg_dir_name=""
  local pkg_count=0
  local dll_file=""
  local meta_file=""

  if ! command -v python3 >/dev/null 2>&1; then
    log_error "python3 不在のため ${pkg_config} と ${pkg_root} の整合検査を実行できない"
    return 1
  fi
  if [ ! -f "$pkg_config" ]; then
    log_error "${pkg_config} が見つからない"
    return 1
  fi
  if [ ! -d "$pkg_root" ]; then
    log_error "${pkg_root} が存在しない"
    return 1
  fi

  local pkg_list=""
  if ! pkg_list="$(python3 - "$pkg_config" <<'PY'
import re
import sys
import xml.etree.ElementTree as ET

VALID_TOKEN = re.compile(r"^[A-Za-z0-9._+-]+$")

tree = ET.parse(sys.argv[1])
root = tree.getroot()
if root.tag != "packages":
    sys.stderr.write(f"unexpected root element: <{root.tag}>\n")
    sys.exit(1)

entries = []
for idx, elem in enumerate(root.findall("package"), start=1):
    pkg_id = (elem.attrib.get("id") or "").strip()
    version = (elem.attrib.get("version") or "").strip()
    if not pkg_id or not version:
        sys.stderr.write(f"package entry #{idx} missing id or version\n")
        sys.exit(1)
    if (
        ".." in pkg_id
        or ".." in version
        or not VALID_TOKEN.match(pkg_id)
        or not VALID_TOKEN.match(version)
    ):
        sys.stderr.write(f"package entry #{idx} has invalid id/version: {pkg_id!r} {version!r}\n")
        sys.exit(1)
    entries.append(f"{pkg_id}.{version}")

if not entries:
    sys.stderr.write("no <package> entries found in packages.config\n")
    sys.exit(1)

for entry in entries:
    print(entry)
PY
)"; then
    log_error "${pkg_config} の XML 検証に失敗"
    return 1
  fi

  while IFS= read -r pkg_dir_name; do
    [ -z "$pkg_dir_name" ] && continue
    pkg_count=$((pkg_count + 1))
    if [ ! -d "${pkg_root}/${pkg_dir_name}" ]; then
      log_error "未展開パッケージ: ${pkg_root}/${pkg_dir_name}"
      failed=1
    elif [ ! -f "${pkg_root}/${pkg_dir_name}.meta" ]; then
      log_error "パッケージフォルダ .meta 欠落: ${pkg_root}/${pkg_dir_name}.meta"
      failed=1
    fi
  done <<< "$pkg_list"

  while IFS= read -r -d '' dll_file; do
    meta_file="${dll_file}.meta"
    if [ ! -f "$meta_file" ]; then
      log_error "DLL の .meta 欠落: ${dll_file}"
      failed=1
    elif [[ "${dll_file,,}" == *"/analyzers/"* ]]; then
      if ! check_analyzer_meta_editor_disabled "$meta_file"; then
        log_error "アナライザ .dll.meta に Editor 無効化設定なし: ${meta_file}"
        failed=1
      fi
    fi
  done < <(find "$pkg_root" -type f -name '*.dll' -print0 2>/dev/null)

  if [ "$failed" -eq 0 ]; then
    log_ok "Assets/Packages 整合: ${pkg_count} パッケージ展開済み・全 .dll.meta およびアナライザ設定正常"
  else
    if is_linked_worktree; then
      log_error "ワークツリー上では tools/restore-unity-packages.sh を直接実行せず、メインリポジトリで setup-unity.sh 実行後に init-worktree.sh の同期（またはメインリポジトリの sandbox/Assets/Packages の .meta ごと補完コピー）を使用"
    else
      log_error "修復方法: メインリポジトリで bash tools/setup-unity.sh を実行して復元および初回インポート焼成を完了"
    fi
  fi

  return "$failed"
}

UNITY_PID=""
IMPORT_LOG=""
CLEANUP_DONE=0
readonly UNITY_STOP_WAIT_STEPS=10

cleanup_import() {
  trap - EXIT INT TERM
  if [ "$CLEANUP_DONE" -eq 1 ]; then
    return 0
  fi
  CLEANUP_DONE=1

  local pid="$UNITY_PID"
  local log="$IMPORT_LOG"
  UNITY_PID=""
  IMPORT_LOG=""

  if [ -n "$pid" ] && kill -0 "$pid" 2>/dev/null; then
    kill -TERM "$pid" 2>/dev/null || true
    local step=0
    while [ "$step" -lt "$UNITY_STOP_WAIT_STEPS" ] && kill -0 "$pid" 2>/dev/null; do
      sleep 0.5
      step=$((step + 1))
    done
    if kill -0 "$pid" 2>/dev/null; then
      kill -KILL "$pid" 2>/dev/null || true
    fi
    wait "$pid" 2>/dev/null || true
  fi
  if [ -n "$log" ]; then
    rm -f "$log"
  fi
}

run_initial_import() {
  local rc=0

  unity_check_lockfile "$PROJECT_DIR" "$LOG_PREFIX" || return 1

  CLEANUP_DONE=0
  IMPORT_LOG="$(mktemp "${TMPDIR:-/tmp}/unitykits-setup-import.XXXXXX")" || {
    log_error "一時ログファイルの作成に失敗"
    return 1
  }
  trap 'cleanup_import' EXIT
  trap 'cleanup_import; exit 130' INT
  trap 'cleanup_import; exit 143' TERM

  log_info "初回インポート焼成を開始: ${UNITY_RESOLVED_BIN} -batchmode -nographics -quit -projectPath ${PROJECT_DIR}"
  "$UNITY_RESOLVED_BIN" \
    -batchmode \
    -nographics \
    -quit \
    -projectPath "$PROJECT_DIR" \
    -logFile "$IMPORT_LOG" &
  UNITY_PID=$!

  set +e
  wait "$UNITY_PID"
  rc=$?
  set -e
  UNITY_PID=""

  if grep -E -q '(error CS[0-9]{4}:|Scripts have compiler errors|Compilation failed)' "$IMPORT_LOG" 2>/dev/null; then
    log_error "初回インポート焼成中にコンパイルエラーを検出"
    grep -E -n '(error CS[0-9]{4}:|Scripts have compiler errors|Compilation failed)' "$IMPORT_LOG" | head -n 40 >&2 || true
    cleanup_import
    return 1
  fi

  if [ "$rc" -ne 0 ]; then
    log_error "初回インポート焼成が非 0 で終了 (exit=${rc})"
    tail -n 40 "$IMPORT_LOG" >&2 || true
    cleanup_import
    return 1
  fi

  cleanup_import

  if [ ! -d "${PROJECT_DIR}/Library" ]; then
    log_error "初回インポート後も ${PROJECT_DIR}/Library が生成されていない"
    return 1
  fi

  log_ok "初回インポート焼成完了（コンパイルエラーゼロ・${PROJECT_DIR}/Library 生成確認）"
  check_unity_packages_consistency
}

POOL_DIR_RESOLVED=""
POOL_PROJECT_NAME=""
POOL_BASE_PARENT_DIR=""
POOL_BASE_PROJECT_DIR=""
POOL_LOCK_FD=""
POOL_LOCK_DIR=""
POOL_STAGING_DIR=""
POOL_BACKUP_DIR=""
POOL_SWAP_IN_PROGRESS=0
POOL_MOVED_OLD=0
POOL_MOVED_NEW=0
POOL_CLEANUP_DONE=0
CP_SUPPORTS_REFLINK=""

resolve_project_name() {
  local real_root=""
  local repo_base=""
  local parent_dir=""
  local project_name=""

  real_root="$(cd "$ROOT" && pwd -P)" || return 1
  repo_base="$(basename "$real_root")"
  if [ "$repo_base" = "repo" ]; then
    parent_dir="$(dirname "$real_root")"
    if [ "$parent_dir" != "/" ] && [ "$parent_dir" != "." ]; then
      project_name="$(basename "$parent_dir")"
    else
      project_name="$repo_base"
    fi
  else
    project_name="$repo_base"
  fi

  if [ -z "$project_name" ] || [ "$project_name" = "." ] || [ "$project_name" = ".." ] || [ "$project_name" = "/" ]; then
    log_error "プロジェクト名の解決に失敗: ${real_root}"
    return 1
  fi

  printf '%s\n' "$project_name"
}

detect_fstype() {
  local target="$1"
  local fstype=""

  if command -v findmnt >/dev/null 2>&1; then
    IFS= read -r fstype < <(findmnt -n -o FSTYPE -T "$target" 2>/dev/null || true) || true
  fi
  if [ -z "$fstype" ] && command -v stat >/dev/null 2>&1; then
    fstype="$(stat -f -c %T -- "$target" 2>/dev/null || true)"
  fi
  if [ -z "$fstype" ] && command -v df >/dev/null 2>&1; then
    fstype="$(LC_ALL=C df -PT -- "$target" 2>/dev/null | awk 'NR==2 {print $2}' || true)"
  fi

  printf '%s\n' "$fstype"
}

validate_pool_base_paths() {
  local check_path=""

  # プール外へのシンボリックリンク追従や通常ファイル衝突による誤書き込みを防ぐ
  for check_path in \
    "${POOL_DIR_RESOLVED}/${WT_POOL_BASE_SUBDIR}" \
    "${POOL_BASE_PARENT_DIR}" \
    "${POOL_BASE_PROJECT_DIR}"; do
    if [ -L "$check_path" ]; then
      log_error "プールベース経路にシンボリックリンクを検出したため中断: ${check_path}"
      return 1
    fi
    if [ -e "$check_path" ] && [ ! -d "$check_path" ]; then
      log_error "プールベース経路にディレクトリ以外のエントリが存在するため中断: ${check_path}"
      return 1
    fi
  done
}

validate_pool_dir() {
  local pool_dir="${WT_POOL_DIR:-${HOME:+${HOME}/work/wt-pool}}"
  local pool_real=""
  local fstype=""
  local project_name=""

  POOL_DIR_RESOLVED=""
  POOL_PROJECT_NAME=""
  POOL_BASE_PARENT_DIR=""
  POOL_BASE_PROJECT_DIR=""

  if [ -z "$pool_dir" ]; then
    log_error "btrfs プールパスを解決できない（WT_POOL_DIR または HOME を設定）"
    return 1
  fi
  if [ ! -d "$pool_dir" ]; then
    log_error "btrfs プールディレクトリが存在しない: ${pool_dir}"
    return 1
  fi
  if [ ! -w "$pool_dir" ]; then
    log_error "btrfs プールディレクトリへ書き込めない: ${pool_dir}"
    return 1
  fi

  pool_real="$(cd -- "$pool_dir" 2>/dev/null && pwd -P || true)"
  if [ -z "$pool_real" ]; then
    log_error "btrfs プールパスの正規化に失敗: ${pool_dir}"
    return 1
  fi

  fstype="$(detect_fstype "$pool_real")"
  if [ "$fstype" != "btrfs" ]; then
    log_error "指定プールは btrfs マウントではない: ${pool_real} (fstype=${fstype:-unknown})"
    log_error "マウント状態を確認するか WT_POOL_DIR で btrfs マウント先を指定"
    return 1
  fi

  project_name="$(resolve_project_name)" || return 1

  POOL_DIR_RESOLVED="$pool_real"
  POOL_PROJECT_NAME="$project_name"
  POOL_BASE_PARENT_DIR="${pool_real}/${WT_POOL_BASE_SUBDIR}/${project_name}"
  POOL_BASE_PROJECT_DIR="${POOL_BASE_PARENT_DIR}/${PROJECT_DIR}"

  validate_pool_base_paths || return 1

  log_ok "btrfs プール確認: ${POOL_DIR_RESOLVED} -> ${POOL_BASE_PROJECT_DIR}"
}

validate_pool_sources_basic() {
  local src_lib="${PROJECT_DIR}/Library"
  local src_pkg="${PROJECT_DIR}/Assets/Packages"
  local src_pkg_meta="${PROJECT_DIR}/Assets/Packages.meta"

  if [ -L "$src_lib" ]; then
    log_error "同期元の ${src_lib} がシンボリックリンクのためベース同期を拒否"
    return 1
  fi
  if [ ! -d "$src_lib" ] || [ -z "$(find "$src_lib" -mindepth 1 -maxdepth 1 -print -quit 2>/dev/null)" ]; then
    log_error "同期元の ${src_lib} が存在しないか空（--no-import なしで焼成を実行）"
    return 1
  fi
  if [ -L "$src_pkg" ]; then
    log_error "同期元の ${src_pkg} がシンボリックリンクのためベース同期を拒否"
    return 1
  fi
  if [ ! -d "$src_pkg" ]; then
    log_error "同期元の ${src_pkg} が存在しない"
    return 1
  fi
  if [ -L "$src_pkg_meta" ]; then
    log_error "同期元の ${src_pkg_meta} がシンボリックリンクのためベース同期を拒否"
    return 1
  fi
}

check_pool_free_space() {
  local src_lib="$1"
  local src_pkg="$2"
  local lib_kb=0
  local pkg_kb=0
  local required_kb=0
  local avail_kb=""

  if ! command -v du >/dev/null 2>&1 || ! command -v df >/dev/null 2>&1; then
    return 0
  fi

  lib_kb="$(du -sk -- "$src_lib" 2>/dev/null | awk '{print $1}' || true)"
  pkg_kb="$(du -sk -- "$src_pkg" 2>/dev/null | awk '{print $1}' || true)"
  avail_kb="$(LC_ALL=C df -Pk -- "$POOL_DIR_RESOLVED" 2>/dev/null | awk 'NR==2 {print $4}' || true)"

  if [[ ! "$lib_kb" =~ ^[0-9]+$ ]] || [[ ! "$pkg_kb" =~ ^[0-9]+$ ]] || [[ ! "$avail_kb" =~ ^[0-9]+$ ]]; then
    return 0
  fi

  required_kb=$((lib_kb + pkg_kb + POOL_FREE_MARGIN_KB))
  if [ "$avail_kb" -lt "$required_kb" ]; then
    log_error "btrfs プールの空き容量不足: 利用可能=${avail_kb}KB, 必要目安=${required_kb}KB (同期元=$((lib_kb + pkg_kb))KB + 余裕=${POOL_FREE_MARGIN_KB}KB)"
    return 1
  fi
}

copy_tree_preserve() {
  local src="$1"
  local dst="$2"
  local cp_help=""

  if [ -z "$CP_SUPPORTS_REFLINK" ]; then
    cp_help="$(cp --help 2>&1 || true)"
    case "$cp_help" in
      *"--reflink"*) CP_SUPPORTS_REFLINK=1 ;;
      *) CP_SUPPORTS_REFLINK=0 ;;
    esac
  fi

  if [ "$CP_SUPPORTS_REFLINK" -eq 1 ]; then
    cp --reflink=auto -a -- "$src" "$dst"
  else
    cp -a -- "$src" "$dst"
  fi
}

rollback_pool_swap() {
  local dst_project="$POOL_BASE_PROJECT_DIR"
  local backup_project="${POOL_BACKUP_DIR}/${PROJECT_DIR}"
  local rollback_failed=0

  log_error "プールベースの差し替え中断・失敗のため既存ベースへロールバック"
  if [ "$POOL_MOVED_NEW" -eq 1 ]; then
    if [ -e "$dst_project" ] || [ -L "$dst_project" ]; then
      rm -rf -- "$dst_project" 2>/dev/null || rollback_failed=1
    fi
    POOL_MOVED_NEW=0
  fi
  if [ "$POOL_MOVED_OLD" -eq 1 ]; then
    if [ -e "$backup_project" ] || [ -L "$backup_project" ]; then
      if mv -- "$backup_project" "$dst_project" 2>/dev/null; then
        POOL_MOVED_OLD=0
      else
        rollback_failed=1
      fi
    else
      rollback_failed=1
    fi
  fi

  if [ "$rollback_failed" -ne 0 ]; then
    log_error "ロールバックに失敗したため退避先を保持して終了（手動復旧先: ${POOL_BACKUP_DIR}）"
    POOL_BACKUP_DIR=""
    return 1
  fi
  return 0
}

cleanup_pool_sync() {
  trap '' INT TERM
  trap - EXIT
  if [ "$POOL_CLEANUP_DONE" -eq 1 ]; then
    return 0
  fi
  POOL_CLEANUP_DONE=1

  if [ "$POOL_SWAP_IN_PROGRESS" -eq 1 ]; then
    rollback_pool_swap || true
    POOL_SWAP_IN_PROGRESS=0
  fi

  if [ -n "$POOL_STAGING_DIR" ] && [ -d "$POOL_STAGING_DIR" ]; then
    rm -rf -- "$POOL_STAGING_DIR" || true
  fi
  if [ -n "$POOL_BACKUP_DIR" ] && [ -d "$POOL_BACKUP_DIR" ]; then
    rm -rf -- "$POOL_BACKUP_DIR" || true
  fi
  POOL_STAGING_DIR=""
  POOL_BACKUP_DIR=""

  if [ -n "$POOL_LOCK_FD" ]; then
    exec {POOL_LOCK_FD}>&- 2>/dev/null || true
    POOL_LOCK_FD=""
  fi
  if [ -n "$POOL_LOCK_DIR" ] && [ -d "$POOL_LOCK_DIR" ]; then
    rmdir -- "$POOL_LOCK_DIR" 2>/dev/null || true
    POOL_LOCK_DIR=""
  fi
}

acquire_pool_base_lock() {
  local lock_parent="$POOL_BASE_PARENT_DIR"
  local lock_file="${lock_parent}/.setup-unity-pool-base.lock"
  local lock_dir="${lock_parent}/.setup-unity-pool-base.lock.d"

  mkdir -p -- "$lock_parent"

  # flock 用ロックファイルは inode 入れ替わりレース防止のため解放時に削除しない
  if command -v flock >/dev/null 2>&1; then
    if [ -L "$lock_file" ]; then
      log_error "ロックファイルがシンボリックリンクのため中断: ${lock_file}"
      return 1
    fi
    exec {POOL_LOCK_FD}>>"$lock_file"
    if ! flock -n "$POOL_LOCK_FD"; then
      log_error "別の --update-pool-base が実行中のため中断: ${lock_file}"
      exec {POOL_LOCK_FD}>&- 2>/dev/null || true
      POOL_LOCK_FD=""
      return 1
    fi
  else
    if ! mkdir -- "$lock_dir" 2>/dev/null; then
      log_error "別の --update-pool-base が実行中のため中断（異常終了後の残留時は ${lock_dir} を確認）"
      return 1
    fi
    POOL_LOCK_DIR="$lock_dir"
  fi
}

write_pool_base_meta() {
  local meta_path="$1"
  local head_rev=""
  local updated_at=""

  if command -v git >/dev/null 2>&1; then
    head_rev="$(env -u GIT_DIR -u GIT_WORK_TREE git -C "$ROOT" rev-parse --short=12 HEAD 2>/dev/null || true)"
  fi
  updated_at="$(date -u '+%Y-%m-%dT%H:%M:%SZ' 2>/dev/null || true)"

  cat > "$meta_path" <<EOF
unity_version=${UNITY_ACTUAL_VERSION:-unknown}
unity_revision=${UNITY_ACTUAL_REVISION:-}
git_commit=${head_rev:-unknown}
updated_at_utc=${updated_at:-unknown}
EOF
}

sync_pool_base() {
  local src_lib="${PROJECT_DIR}/Library"
  local src_pkg="${PROJECT_DIR}/Assets/Packages"
  local src_pkg_meta="${PROJECT_DIR}/Assets/Packages.meta"
  local dst_project="$POOL_BASE_PROJECT_DIR"
  local dst_lib="${dst_project}/Library"
  local dst_pkg="${dst_project}/Assets/Packages"
  local start_sec=0
  local elapsed_sec=0
  local swap_failed=0
  local df_summary=""

  unity_check_lockfile "$PROJECT_DIR" "$LOG_PREFIX" || return 1
  validate_pool_sources_basic || return 1
  check_analyzers_consistency || return 1
  check_unity_packages_consistency || return 1
  check_pool_free_space "$src_lib" "$src_pkg" || return 1

  POOL_CLEANUP_DONE=0
  POOL_STAGING_DIR=""
  POOL_BACKUP_DIR=""
  POOL_LOCK_FD=""
  POOL_LOCK_DIR=""
  POOL_SWAP_IN_PROGRESS=0
  POOL_MOVED_OLD=0
  POOL_MOVED_NEW=0

  trap 'cleanup_pool_sync' EXIT
  trap 'cleanup_pool_sync; exit 130' INT
  trap 'cleanup_pool_sync; exit 143' TERM

  acquire_pool_base_lock || {
    cleanup_pool_sync
    return 1
  }

  # ロック取得後にプール経路を再検証して TOCTOU を防ぐ
  validate_pool_base_paths || {
    cleanup_pool_sync
    return 1
  }

  # 同一 btrfs ファイルシステム上の親ディレクトリにステージングと退避先を作成し、プロジェクト単位で差し替える
  POOL_STAGING_DIR="$(mktemp -d "${POOL_BASE_PARENT_DIR}/.staging-${PROJECT_DIR}.XXXXXX")" || {
    log_error "ステージングディレクトリの作成に失敗: ${POOL_BASE_PARENT_DIR}"
    cleanup_pool_sync
    return 1
  }
  chmod 0755 "$POOL_STAGING_DIR"

  POOL_BACKUP_DIR="$(mktemp -d "${POOL_BASE_PARENT_DIR}/.backup-${PROJECT_DIR}.XXXXXX")" || {
    log_error "退避ディレクトリの作成に失敗: ${POOL_BASE_PARENT_DIR}"
    cleanup_pool_sync
    return 1
  }

  start_sec="$SECONDS"
  log_info "プールベース同期を開始: ${src_lib}, ${src_pkg} -> ${dst_project}"

  copy_tree_preserve "$src_lib" "${POOL_STAGING_DIR}/Library"
  mkdir -p -- "${POOL_STAGING_DIR}/Assets"
  copy_tree_preserve "$src_pkg" "${POOL_STAGING_DIR}/Assets/Packages"
  if [ -f "$src_pkg_meta" ]; then
    copy_tree_preserve "$src_pkg_meta" "${POOL_STAGING_DIR}/Assets/Packages.meta"
  fi
  write_pool_base_meta "${POOL_STAGING_DIR}/.pool-base-meta"

  if [ ! -d "${POOL_STAGING_DIR}/Library" ] || [ -z "$(find "${POOL_STAGING_DIR}/Library" -mindepth 1 -maxdepth 1 -print -quit 2>/dev/null)" ]; then
    log_error "ステージングした Library の検証に失敗"
    cleanup_pool_sync
    return 1
  fi
  if [ ! -d "${POOL_STAGING_DIR}/Assets/Packages" ]; then
    log_error "ステージングした Assets/Packages の検証に失敗"
    cleanup_pool_sync
    return 1
  fi

  # 既存プロジェクトベースを退避後に新ベースへ差し替え、途中失敗・シグナル中断時は既存ベースへ復元する
  POOL_SWAP_IN_PROGRESS=1
  set +e
  if [ -e "$dst_project" ] || [ -L "$dst_project" ]; then
    mv -- "$dst_project" "${POOL_BACKUP_DIR}/${PROJECT_DIR}" && POOL_MOVED_OLD=1 || swap_failed=1
  fi
  if [ "$swap_failed" -eq 0 ]; then
    mv -- "$POOL_STAGING_DIR" "$dst_project" && POOL_MOVED_NEW=1 || swap_failed=1
  fi
  set -e

  if [ "$swap_failed" -ne 0 ]; then
    cleanup_pool_sync
    return 1
  fi

  POOL_SWAP_IN_PROGRESS=0
  POOL_STAGING_DIR=""

  if command -v sync >/dev/null 2>&1; then
    sync -f "$dst_project" 2>/dev/null || true
  fi

  cleanup_pool_sync

  elapsed_sec=$((SECONDS - start_sec))
  log_ok "プールベース更新完了 (${elapsed_sec}s): ${dst_lib} / ${dst_pkg}"
  if command -v df >/dev/null 2>&1; then
    df_summary="$(LC_ALL=C df -Ph -- "$POOL_DIR_RESOLVED" 2>/dev/null | awk 'NR==2 {printf "used=%s avail=%s use%%=%s", $3, $4, $5}' || true)"
    if [ -n "$df_summary" ]; then
      log_info "プール容量状態 (${POOL_DIR_RESOLVED}): ${df_summary}"
    fi
  fi
}

main() {
  local check_only=0
  local no_import=0
  local update_pool_base=0
  local on_worktree=0

  while [ $# -gt 0 ]; do
    case "$1" in
      --check)
        check_only=1
        shift
        ;;
      --no-import)
        no_import=1
        shift
        ;;
      --update-pool-base)
        update_pool_base=1
        shift
        ;;
      -h|--help)
        usage
        exit 0
        ;;
      *)
        log_error "不明なオプション: $1"
        usage >&2
        exit 2
        ;;
    esac
  done

  if [ "$check_only" -eq 1 ] && { [ "$no_import" -eq 1 ] || [ "$update_pool_base" -eq 1 ]; }; then
    log_error "--check は --no-import や --update-pool-base と同時に指定できない"
    usage >&2
    exit 2
  fi

  setup_toolchain_env

  if is_linked_worktree; then
    on_worktree=1
  fi

  # ワークツリー上の直接復元およびベース更新は .meta 欠落や未確定キャッシュ混入を防ぐためブロックする
  if [ "$check_only" -eq 0 ] && [ "$on_worktree" -eq 1 ]; then
    local main_repo=""
    main_repo="$(get_main_repo_dir)"
    log_error "リンクワークツリー上ではセットアップ・直接復元・プールベース更新を実行できない（.meta 欠落および未確定ベース防止）"
    if [ -n "$main_repo" ]; then
      log_error "手順 1: メインリポジトリ (${main_repo}) で bash tools/setup-unity.sh（または --update-pool-base）を実行して .meta と Library を確定"
    else
      log_error "手順 1: メインリポジトリで bash tools/setup-unity.sh（または --update-pool-base）を実行して .meta と Library を確定"
    fi
    log_error "手順 2: ワークツリーへは init-worktree.sh のメインリポジトリ同期（またはメインリポジトリの sandbox/Assets/Packages の .meta ごと補完コピー）を使用"
    log_error "無変更の診断のみ行う場合は bash tools/setup-unity.sh --check を実行"
    exit 1
  fi

  if [ "$check_only" -eq 1 ]; then
    local check_failed=0
    log_info "無変更診断モード (--check) を開始"

    unity_check_lockfile "$PROJECT_DIR" "$LOG_PREFIX" || check_failed=1
    check_unity_editor || check_failed=1
    check_and_prepare_tools 1 "$on_worktree" || check_failed=1
    check_analyzers_consistency || check_failed=1
    check_unity_packages_consistency || check_failed=1

    if [ -d "${PROJECT_DIR}/Library" ]; then
      log_ok "${PROJECT_DIR}/Library 存在確認"
    else
      log_info "${PROJECT_DIR}/Library 未生成（初回インポートまたは Library 同期が未実施）"
    fi

    if [ "$check_failed" -ne 0 ]; then
      log_error "無変更診断で不整合を検出"
      exit 1
    fi
    log_ok "無変更診断の全項目を通過"
    exit 0
  fi

  log_info "Unity 環境セットアップを開始"
  if [ "$update_pool_base" -eq 1 ]; then
    validate_pool_dir
    if [ "$no_import" -eq 1 ]; then
      validate_pool_sources_basic
      log_warn "Unity バージョンやパッケージ更新時は --no-import なしで再焼成してからベース更新すること"
    fi
  fi
  unity_check_lockfile "$PROJECT_DIR" "$LOG_PREFIX"
  check_unity_editor
  check_and_prepare_tools 0 "$on_worktree"

  log_info "SourceGenerator アナライザ同期: tools/sync-analyzers.sh"
  bash "${ROOT}/tools/sync-analyzers.sh"

  log_info "Unity アナライザ配置: tools/install-unity-analyzers.sh"
  sh "${ROOT}/tools/install-unity-analyzers.sh" "$PROJECT_DIR"

  log_info "NuGet パッケージ復元: tools/restore-unity-packages.sh"
  sh "${ROOT}/tools/restore-unity-packages.sh"

  if [ "$no_import" -eq 1 ]; then
    log_info "初回インポート焼成をスキップ (--no-import)"
    log_warn "新規パッケージ追加時は Unity で初回インポートを実行して .meta を確定すること"
  else
    run_initial_import
  fi

  if [ "$update_pool_base" -eq 1 ]; then
    sync_pool_base
  fi

  log_ok "Unity 環境セットアップ完了"
}

main "$@"
