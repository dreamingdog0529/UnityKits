#!/usr/bin/env bash
# Godot (.NET) バイナリ解決・バージョン検証の共通ライブラリ
# 呼び出し元スクリプトから source して利用する

godot_validate_single_name() {
  local key="$1"
  local val="$2"
  local log_prefix="$3"
  if [ "$val" = "." ] || [ "$val" = ".." ] || [[ ! "$val" =~ ^[A-Za-z0-9._-]+$ ]]; then
    echo "${log_prefix}: ${key} の形式が不正（単一ファイル/ディレクトリ名のみ許可）: ${val}" >&2
    return 1
  fi
  return 0
}

godot_read_version_config() {
  local version_file="$1"
  local log_prefix="${2:-resolve-godot}"

  GODOT_VERSION=""
  GODOT_DOTNET_SDK_VERSION=""
  GODOT_ASSET_NAME=""
  GODOT_EXTRACT_DIR=""
  GODOT_BINARY_NAME=""
  GODOT_DOWNLOAD_URL=""
  GODOT_SHA256=""
  GODOT_SHA512=""

  if [ ! -f "$version_file" ]; then
    echo "${log_prefix}: Godot バージョン定義が見つからない: ${version_file}" >&2
    return 1
  fi

  local line key val
  while IFS= read -r line || [ -n "$line" ]; do
    line="${line%$'\r'}"
    case "$line" in
      ''|'#'*) continue ;;
    esac
    if [[ "$line" != *=* ]]; then
      echo "${log_prefix}: 不正な設定行を検出: ${line}" >&2
      return 1
    fi
    key="${line%%=*}"
    val="${line#*=}"
    case "$key" in
      GODOT_VERSION) GODOT_VERSION="$val" ;;
      GODOT_DOTNET_SDK_VERSION) GODOT_DOTNET_SDK_VERSION="$val" ;;
      GODOT_ASSET_NAME) GODOT_ASSET_NAME="$val" ;;
      GODOT_EXTRACT_DIR) GODOT_EXTRACT_DIR="$val" ;;
      GODOT_BINARY_NAME) GODOT_BINARY_NAME="$val" ;;
      GODOT_DOWNLOAD_URL) GODOT_DOWNLOAD_URL="$val" ;;
      GODOT_SHA256) GODOT_SHA256="$val" ;;
      GODOT_SHA512) GODOT_SHA512="$val" ;;
      *)
        echo "${log_prefix}: 未知の設定キーを検出: ${key}" >&2
        return 1
        ;;
    esac
  done < "$version_file"

  if [ -z "$GODOT_VERSION" ] || [ -z "$GODOT_DOTNET_SDK_VERSION" ] || [ -z "$GODOT_ASSET_NAME" ] || [ -z "$GODOT_EXTRACT_DIR" ] || [ -z "$GODOT_BINARY_NAME" ] || [ -z "$GODOT_DOWNLOAD_URL" ] || [ -z "$GODOT_SHA256" ]; then
    echo "${log_prefix}: 必須キーが不足している: ${version_file}" >&2
    return 1
  fi

  if [[ ! "$GODOT_VERSION" =~ ^[0-9]+\.[0-9]+(\.[0-9]+)?-[A-Za-z0-9._-]+$ ]]; then
    echo "${log_prefix}: GODOT_VERSION の形式が不正: ${GODOT_VERSION}" >&2
    return 1
  fi

  if [[ ! "$GODOT_DOTNET_SDK_VERSION" =~ ^[0-9]+\.[0-9]+(\.[0-9]+)?(-[A-Za-z0-9._-]+)?$ ]]; then
    echo "${log_prefix}: GODOT_DOTNET_SDK_VERSION の形式が不正: ${GODOT_DOTNET_SDK_VERSION}" >&2
    return 1
  fi

  godot_validate_single_name "GODOT_ASSET_NAME" "$GODOT_ASSET_NAME" "$log_prefix" || return 1
  godot_validate_single_name "GODOT_EXTRACT_DIR" "$GODOT_EXTRACT_DIR" "$log_prefix" || return 1
  godot_validate_single_name "GODOT_BINARY_NAME" "$GODOT_BINARY_NAME" "$log_prefix" || return 1

  if [[ ! "$GODOT_DOWNLOAD_URL" =~ ^https://[^[:space:]]+$ ]]; then
    echo "${log_prefix}: GODOT_DOWNLOAD_URL は https:// のみ許可: ${GODOT_DOWNLOAD_URL}" >&2
    return 1
  fi

  if [[ ! "$GODOT_SHA256" =~ ^[0-9a-fA-F]{64}$ ]]; then
    echo "${log_prefix}: GODOT_SHA256 の形式が不正: ${GODOT_SHA256}" >&2
    return 1
  fi

  if [ -n "$GODOT_SHA512" ] && [[ ! "$GODOT_SHA512" =~ ^[0-9a-fA-F]{128}$ ]]; then
    echo "${log_prefix}: GODOT_SHA512 の形式が不正: ${GODOT_SHA512}" >&2
    return 1
  fi

  return 0
}

godot_default_cache_root() {
  if [ -n "${GODOT_CACHE_ROOT:-}" ]; then
    printf '%s\n' "$GODOT_CACHE_ROOT"
    return 0
  fi
  if [ -d "/home/user/work/_shared" ] && [ -w "/home/user/work/_shared" ]; then
    printf '%s\n' "/home/user/work/_shared/tools/godot"
  else
    printf '%s\n' "${XDG_CACHE_HOME:-${HOME:-/tmp}/.cache}/godot"
  fi
}

godot_expected_cache_bin() {
  local cache_root
  cache_root="$(godot_default_cache_root)"
  printf '%s/%s/%s/%s\n' "$cache_root" "$GODOT_VERSION" "$GODOT_EXTRACT_DIR" "$GODOT_BINARY_NAME"
}

godot_detect_binary_version() {
  local bin_path="$1"
  GODOT_ACTUAL_VERSION_RAW=""
  GODOT_ACTUAL_VERSION_TOKEN=""

  local raw
  if command -v timeout >/dev/null 2>&1; then
    raw="$(env -u DISPLAY -u WAYLAND_DISPLAY timeout -k 5 15 "$bin_path" --version 2>/dev/null | head -n 1 | tr -d '\r' || true)"
  else
    raw="$(env -u DISPLAY -u WAYLAND_DISPLAY "$bin_path" --version 2>/dev/null | head -n 1 | tr -d '\r' || true)"
  fi
  if [ -z "$raw" ]; then
    return 1
  fi
  GODOT_ACTUAL_VERSION_RAW="$raw"
  GODOT_ACTUAL_VERSION_TOKEN="${raw%% *}"
  return 0
}

godot_resolve_bin() {
  local version_file="$1"
  local log_prefix="${2:-resolve-godot}"

  GODOT_RESOLVED_BIN=""
  GODOT_RESOLVED_VERSION_RAW=""

  godot_read_version_config "$version_file" "$log_prefix" || return 1

  local candidate=""
  if [ -n "${GODOT_BIN:-}" ]; then
    candidate="$GODOT_BIN"
  else
    local cached_bin
    cached_bin="$(godot_expected_cache_bin)"
    if [ -x "$cached_bin" ]; then
      candidate="$cached_bin"
    else
      local path_bin=""
      path_bin="$(command -v godot-mono 2>/dev/null || command -v godot4 2>/dev/null || command -v godot 2>/dev/null || true)"
      if [ -n "$path_bin" ]; then
        candidate="$path_bin"
      fi
    fi
  fi

  if [ -z "$candidate" ] || [ ! -x "$candidate" ]; then
    echo "${log_prefix}: Godot (.NET) ${GODOT_VERSION} の実行ファイルが見つからない（想定: $(godot_expected_cache_bin)）。bash tools/setup-godot.sh を実行すること。" >&2
    return 1
  fi

  if ! godot_detect_binary_version "$candidate"; then
    echo "${log_prefix}: Godot バイナリのバージョン取得に失敗: ${candidate}" >&2
    return 1
  fi

  # 4.7.2-stable -> 4.7.2.stable.mono.
  local expected_prefix="${GODOT_VERSION//-/.}.mono."
  case "$GODOT_ACTUAL_VERSION_TOKEN" in
    "${expected_prefix}"*)
      ;;
    *)
      echo "${log_prefix}: Godot バージョンまたは .NET 対応版が不一致（期待プレフィックス: ${expected_prefix}* / 実際: ${GODOT_ACTUAL_VERSION_RAW} / パス: ${candidate}）" >&2
      return 1
      ;;
  esac

  GODOT_RESOLVED_BIN="$candidate"
  GODOT_RESOLVED_VERSION_RAW="$GODOT_ACTUAL_VERSION_RAW"
  return 0
}
