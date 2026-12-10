#!/usr/bin/env bash
# Godot (.NET) 検証環境の統合セットアップおよび無変更診断スクリプト
# 既定実行: ツール前提確認 -> Godot (.NET) 取得・検証・展開 -> sandbox-godot ビルド確認
# --no-build: sandbox-godot の初回ビルド確認をスキップ
# --check: 変更・ダウンロードを加えずに前提と整合性のみを診断
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
cd "$ROOT"

VERSION_FILE="${ROOT}/tools/godot-version.txt"
SANDBOX_DIR="${ROOT}/sandbox-godot"
CSPROJ_PATH="${SANDBOX_DIR}/SandboxGodot.csproj"
LOG_PREFIX="setup-godot"

CLEANUP_PATHS=()

cleanup_temp() {
  local p
  for p in "${CLEANUP_PATHS[@]}"; do
    if [ -n "$p" ] && [ -e "$p" ]; then
      rm -rf "$p"
    fi
  done
}
trap cleanup_temp EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

source "${ROOT}/tools/lib/resolve-godot.sh"

usage() {
  cat <<'EOF'
使い方: bash tools/setup-godot.sh [オプション]

Godot (.NET) 検証環境（ピン留めバイナリ取得・SHA256/SHA512 検証・キャッシュ展開・
.NET SDK 前提・sandbox-godot 整合）を冪等にセットアップ、または無変更で診断する。

オプション:
  --check       変更・ダウンロードを加えず前提・バイナリ・バージョン・構成のみ診断
  --no-build    初回 dotnet build (sandbox-godot) の確認をスキップ
  -h, --help    このヘルプを表示

環境変数:
  GODOT_BIN         使用する Godot (.NET) 実行ファイルパスを明示指定
  GODOT_CACHE_ROOT  バイナリキャッシュ先（既定: /home/user/work/_shared/tools/godot）

終了コード:
  0  成功 / 診断合格
  1  前提不足・不整合・取得または検証失敗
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

check_host_platform() {
  local os_name arch_name
  os_name="$(uname -s)"
  arch_name="$(uname -m)"
  if [ "$os_name" != "Linux" ] || [ "$arch_name" != "x86_64" ]; then
    log_error "未対応プラットフォーム: ${os_name} ${arch_name}（Linux x86_64 のみ対応）"
    return 1
  fi
  return 0
}

check_tools() {
  local mode="$1"
  local failed=0

  if command -v dotnet >/dev/null 2>&1; then
    local dotnet_ver
    dotnet_ver="$(dotnet --version 2>/dev/null | head -n 1 | tr -d '\r' || true)"
    if [ -n "$dotnet_ver" ]; then
      log_ok "dotnet: $(command -v dotnet) (${dotnet_ver})"
    else
      log_error "dotnet のバージョン取得に失敗"
      failed=1
    fi
  else
    log_error "dotnet SDK が見つからない"
    failed=1
  fi

  if command -v python3 >/dev/null 2>&1; then
    log_ok "python3: $(command -v python3)"
  else
    log_error "python3 が見つからない"
    failed=1
  fi

  if [ "$mode" = "setup" ]; then
    local cmd
    for cmd in curl unzip sha256sum; do
      if ! command -v "$cmd" >/dev/null 2>&1; then
        log_error "セットアップに必須のコマンドが見つからない: ${cmd}"
        failed=1
      fi
    done
    if [ -n "${GODOT_SHA512:-}" ] && ! command -v sha512sum >/dev/null 2>&1; then
      log_error "SHA512 検証に必須のコマンドが見つからない: sha512sum"
      failed=1
    fi
  fi

  return "$failed"
}

verify_archive_hashes() {
  local zip_path="$1"
  local actual_sha256 actual_sha512

  actual_sha256="$(sha256sum "$zip_path" | awk '{print $1}')"
  if [ "${actual_sha256,,}" != "${GODOT_SHA256,,}" ]; then
    log_error "SHA256 不一致: ${zip_path}（期待: ${GODOT_SHA256} / 実際: ${actual_sha256}）"
    return 1
  fi

  if [ -n "${GODOT_SHA512:-}" ]; then
    actual_sha512="$(sha512sum "$zip_path" | awk '{print $1}')"
    if [ "${actual_sha512,,}" != "${GODOT_SHA512,,}" ]; then
      log_error "SHA512 不一致: ${zip_path}（期待: ${GODOT_SHA512} / 実際: ${actual_sha512}）"
      return 1
    fi
  fi

  return 0
}

ensure_godot_binary_locked() {
  local version_dir="$1"
  local zip_path="${version_dir}/${GODOT_ASSET_NAME}"
  local extract_dir="${version_dir}/${GODOT_EXTRACT_DIR}"
  local bin_path="${extract_dir}/${GODOT_BINARY_NAME}"

  if [ -x "$bin_path" ] && godot_resolve_bin "$VERSION_FILE" "$LOG_PREFIX" 2>/dev/null; then
    log_ok "Godot (.NET) キャッシュ済み: ${GODOT_RESOLVED_BIN} (${GODOT_RESOLVED_VERSION_RAW})"
    return 0
  fi

  if [ -f "$zip_path" ]; then
    if ! verify_archive_hashes "$zip_path"; then
      log_warn "既存アーカイブのハッシュ不一致のため再取得する: ${zip_path}"
      rm -f "$zip_path"
    fi
  fi

  if [ ! -f "$zip_path" ]; then
    local tmp_zip="${zip_path}.tmp.$$"
    CLEANUP_PATHS+=("$tmp_zip")
    log_info "Godot (.NET) ${GODOT_VERSION} を取得中: ${GODOT_DOWNLOAD_URL}"
    if ! curl -fsSL --proto '=https' --tlsv1.2 --connect-timeout 15 --max-time 300 --retry 3 --retry-delay 2 -o "$tmp_zip" "$GODOT_DOWNLOAD_URL"; then
      log_error "ダウンロードに失敗: ${GODOT_DOWNLOAD_URL}"
      return 1
    fi
    if ! verify_archive_hashes "$tmp_zip"; then
      return 1
    fi
    mv -f "$tmp_zip" "$zip_path"
    log_ok "アーカイブ取得およびハッシュ検証完了: ${zip_path}"
  else
    log_ok "既存アーカイブのハッシュ検証完了: ${zip_path}"
  fi

  local tmp_extract="${version_dir}/.extract.$$"
  CLEANUP_PATHS+=("$tmp_extract")
  rm -rf "$tmp_extract"
  mkdir -p "$tmp_extract"
  if ! unzip -q -o "$zip_path" -d "$tmp_extract"; then
    log_error "アーカイブ展開に失敗: ${zip_path}"
    return 1
  fi

  if [ ! -f "${tmp_extract}/${GODOT_EXTRACT_DIR}/${GODOT_BINARY_NAME}" ]; then
    log_error "展開結果に想定バイナリが存在しない: ${GODOT_EXTRACT_DIR}/${GODOT_BINARY_NAME}"
    return 1
  fi

  chmod +x "${tmp_extract}/${GODOT_EXTRACT_DIR}/${GODOT_BINARY_NAME}"
  rm -rf "$extract_dir"
  mv "${tmp_extract}/${GODOT_EXTRACT_DIR}" "$extract_dir"
  rm -rf "$tmp_extract"

  godot_resolve_bin "$VERSION_FILE" "$LOG_PREFIX" || return 1
  log_ok "Godot (.NET) 展開完了: ${GODOT_RESOLVED_BIN} (${GODOT_RESOLVED_VERSION_RAW})"
  return 0
}

ensure_godot_binary() {
  if [ -n "${GODOT_BIN:-}" ]; then
    if godot_resolve_bin "$VERSION_FILE" "$LOG_PREFIX"; then
      log_ok "Godot (.NET): ${GODOT_RESOLVED_BIN} (${GODOT_RESOLVED_VERSION_RAW})"
      return 0
    fi
    return 1
  fi

  local cache_root version_dir lock_file
  cache_root="$(godot_default_cache_root)"
  version_dir="${cache_root}/${GODOT_VERSION}"
  mkdir -p "$version_dir"
  lock_file="${version_dir}/.setup.lock"

  if command -v flock >/dev/null 2>&1; then
    local lock_fd
    exec {lock_fd}>"$lock_file"
    flock "$lock_fd"
    local rc=0
    ensure_godot_binary_locked "$version_dir" || rc=$?
    exec {lock_fd}>&-
    return "$rc"
  fi

  ensure_godot_binary_locked "$version_dir"
}

check_sandbox_structure() {
  local failed=0
  local required_files=(
    "${SANDBOX_DIR}/project.godot"
    "${CSPROJ_PATH}"
    "${SANDBOX_DIR}/Directory.Packages.props"
    "${SANDBOX_DIR}/Directory.Build.props"
  )
  local f
  for f in "${required_files[@]}"; do
    if [ ! -f "$f" ]; then
      log_error "必須ファイルが存在しない: ${f#${ROOT}/}"
      failed=1
    fi
  done

  if [ "$failed" -eq 0 ] && [ -n "${GODOT_DOTNET_SDK_VERSION:-}" ]; then
    if ! grep -Fq "<Project Sdk=\"Godot.NET.Sdk/${GODOT_DOTNET_SDK_VERSION}\">" "$CSPROJ_PATH"; then
      log_error "SandboxGodot.csproj の Godot.NET.Sdk バージョンが ${GODOT_DOTNET_SDK_VERSION} と不一致"
      failed=1
    fi
  fi

  if [ "$failed" -eq 0 ]; then
    log_ok "sandbox-godot 構成整合: project.godot / SandboxGodot.csproj (Godot.NET.Sdk/${GODOT_DOTNET_SDK_VERSION}) / Directory.Packages.props / Directory.Build.props"
  fi
  return "$failed"
}

run_sandbox_build_check() {
  log_info "sandbox-godot ビルド検証を実行: dotnet build sandbox-godot/SandboxGodot.csproj -c Debug -warnaserror"
  if ! dotnet build "$CSPROJ_PATH" -c Debug -warnaserror --nologo -v q --disable-build-servers; then
    log_error "sandbox-godot のビルドに失敗"
    return 1
  fi
  log_ok "sandbox-godot ビルド検証完了（警告ゼロ）"
  return 0
}

main() {
  local mode="setup"
  local no_build=0

  while [ "$#" -gt 0 ]; do
    case "$1" in
      --check)
        mode="check"
        ;;
      --no-build)
        no_build=1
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
    shift
  done

  if [ "$mode" = "check" ] && [ "$no_build" -eq 1 ]; then
    log_error "--check と --no-build は同時指定不可"
    usage >&2
    exit 2
  fi

  setup_toolchain_env

  if ! check_host_platform; then
    exit 1
  fi

  if [ "$mode" = "check" ]; then
    log_info "無変更診断モード (--check) を開始"
    local check_failed=0

    if godot_read_version_config "$VERSION_FILE" "$LOG_PREFIX"; then
      log_ok "バージョン定義: ${GODOT_VERSION} (Godot.NET.Sdk/${GODOT_DOTNET_SDK_VERSION})"
    else
      check_failed=1
    fi

    if ! check_tools "check"; then
      check_failed=1
    fi

    if [ -n "${GODOT_VERSION:-}" ]; then
      if godot_resolve_bin "$VERSION_FILE" "$LOG_PREFIX"; then
        log_ok "Godot (.NET): ${GODOT_RESOLVED_BIN} (${GODOT_RESOLVED_VERSION_RAW})"
      else
        check_failed=1
      fi
    fi

    if ! check_sandbox_structure; then
      check_failed=1
    fi

    if [ "$check_failed" -ne 0 ]; then
      log_error "無変更診断で不整合を検出"
      exit 1
    fi
    log_ok "無変更診断の全項目を通過"
    exit 0
  fi

  log_info "Godot (.NET) 統合セットアップを開始"
  godot_read_version_config "$VERSION_FILE" "$LOG_PREFIX"
  check_tools "setup"
  ensure_godot_binary
  check_sandbox_structure

  if [ "$no_build" -eq 1 ]; then
    log_warn "--no-build 指定のため sandbox-godot ビルド検証をスキップ"
  else
    run_sandbox_build_check
  fi

  log_ok "Godot (.NET) 統合セットアップが完了"
}

main "$@"
