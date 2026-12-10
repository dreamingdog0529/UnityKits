# Unity バイナリ解決、バージョン・リビジョン一致確認、UnityLockfile 検査の共通ライブラリ
# source 専用のため set オプションは呼び出し側へ委ねる
#
# 入力環境変数:
#   UNITY_BIN (任意): 明示指定する Unity 実行ファイルパス
# 出力変数:
#   UNITY_EXPECTED_VERSION: ProjectVersion.txt の m_EditorVersion
#   UNITY_EXPECTED_REVISION: ProjectVersion.txt のリビジョン文字列（未記載時は空）
#   UNITY_ACTUAL_VERSION: 解決対象バイナリのバージョン
#   UNITY_ACTUAL_REVISION: 解決対象バイナリのリビジョン文字列（未取得時は空）
#   UNITY_RESOLVED_BIN: 検証を通過した Unity 実行ファイルパス

unity_read_project_version() {
  local project_dir="${1:-sandbox}"
  local log_prefix="${2:-resolve-unity}"
  local version_file="${project_dir}/ProjectSettings/ProjectVersion.txt"
  local line=""
  local val=""
  local first_line=1

  UNITY_EXPECTED_VERSION=""
  UNITY_EXPECTED_REVISION=""

  if [ ! -f "$version_file" ] || [ ! -r "$version_file" ]; then
    echo "${log_prefix}: ${version_file} が見つからない" >&2
    return 1
  fi

  while IFS= read -r line || [ -n "$line" ]; do
    line="${line%$'\r'}"
    if [ "$first_line" -eq 1 ]; then
      line="${line#$'\xef\xbb\xbf'}"
      first_line=0
    fi
    if [[ "$line" =~ ^m_EditorVersion:[[:space:]]*(.*)$ ]]; then
      val="${BASH_REMATCH[1]}"
      val="${val%"${val##*[![:space:]]}"}"
      UNITY_EXPECTED_VERSION="$val"
    elif [[ "$line" =~ ^m_EditorVersionWithRevision:[[:space:]]*.*\(([0-9A-Za-z]+)\) ]]; then
      UNITY_EXPECTED_REVISION="${BASH_REMATCH[1]}"
    fi
  done < "$version_file"

  if [ -z "$UNITY_EXPECTED_VERSION" ]; then
    echo "${log_prefix}: ${version_file} から m_EditorVersion を取得できない" >&2
    return 1
  fi

  # パス結合時のパストラバーサル防止のためバージョン書式を検証する
  if [[ ! "$UNITY_EXPECTED_VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+[A-Za-z0-9._-]*$ ]]; then
    echo "${log_prefix}: ${version_file} の m_EditorVersion 書式が不正: ${UNITY_EXPECTED_VERSION}" >&2
    return 1
  fi

  return 0
}

unity_detect_binary_info() {
  local unity_bin="${1:-}"
  local log_prefix="${2:-resolve-unity}"
  local version_out=""
  local line=""
  local first_line=""
  local resolved_bin=""
  local editor_dir=""
  local editor_root=""
  local hub_meta=""
  local modules_json=""

  UNITY_ACTUAL_VERSION=""
  UNITY_ACTUAL_REVISION=""

  if [ -z "$unity_bin" ]; then
    echo "${log_prefix}: Unity 実行ファイルパスが未指定" >&2
    return 1
  fi

  if ! version_out=$("$unity_bin" -version 2>&1); then
    echo "${log_prefix}: Unity バージョンの取得に失敗した: ${unity_bin}" >&2
    if [ -n "$version_out" ]; then
      printf '%s\n' "$version_out" >&2
    fi
    return 1
  fi

  while IFS= read -r line || [ -n "$line" ]; do
    line="${line%$'\r'}"
    line="${line#"${line%%[![:space:]]*}"}"
    line="${line%"${line##*[![:space:]]}"}"
    if [ -n "$line" ]; then
      first_line="$line"
      break
    fi
  done <<< "$version_out"

  if [[ "$first_line" =~ ^([^[:space:]\(]+)([[:space:]]*\(([0-9A-Za-z]+)\))? ]]; then
    UNITY_ACTUAL_VERSION="${BASH_REMATCH[1]}"
    UNITY_ACTUAL_REVISION="${BASH_REMATCH[3]:-}"
  fi

  if [ -z "$UNITY_ACTUAL_VERSION" ]; then
    echo "${log_prefix}: Unity バージョンを解析できない: ${unity_bin}" >&2
    return 1
  fi

  # Unity -version はリビジョンを出力しないため Hub 管理メタデータから補完する
  if [ -z "$UNITY_ACTUAL_REVISION" ]; then
    resolved_bin=$(readlink -f -- "$unity_bin" 2> /dev/null || printf '%s\n' "$unity_bin")
    editor_dir="${resolved_bin%/*}"
    editor_root="${editor_dir%/*}"
    hub_meta="${editor_root}/metadata.hub.json"
    modules_json="${editor_root}/modules.json"

    if [ -f "$hub_meta" ]; then
      UNITY_ACTUAL_REVISION=$(awk '
        {
          gsub(/\r/, "")
          if (match($0, /"revisionHash"[[:space:]]*:[[:space:]]*"[^"]+"/)) {
            s = substr($0, RSTART, RLENGTH)
            sub(/^"revisionHash"[[:space:]]*:[[:space:]]*"/, "", s)
            sub(/"$/, "", s)
            if (s ~ /^[0-9a-fA-F]+$/ && length(s) == 12) {
              print s
              exit
            }
          }
        }
      ' "$hub_meta")
    fi

    if [ -z "$UNITY_ACTUAL_REVISION" ] && [ -f "$modules_json" ]; then
      UNITY_ACTUAL_REVISION=$(awk '
        {
          gsub(/\r/, "")
          line = $0
          while (match(line, /\/download_unity\/[0-9a-fA-F]+\//)) {
            s = substr(line, RSTART, RLENGTH)
            sub(/^\/download_unity\//, "", s)
            sub(/\/$/, "", s)
            if (length(s) == 12) {
              print s
              exit
            }
            line = substr(line, RSTART + RLENGTH)
          }
        }
      ' "$modules_json")
    fi
  fi

  return 0
}

unity_resolve_bin() {
  local project_dir="${1:-sandbox}"
  local log_prefix="${2:-resolve-unity}"
  local candidate="${UNITY_BIN:-}"

  UNITY_RESOLVED_BIN=""
  unity_read_project_version "$project_dir" "$log_prefix" || return 1

  # 最新版フォールバックは意図しないバージョン混在の原因になるため不採用
  if [ -z "$candidate" ]; then
    if [ -n "${HOME:-}" ] \
      && [ -f "${HOME}/Unity/Hub/Editor/${UNITY_EXPECTED_VERSION}/Editor/Unity" ] \
      && [ -x "${HOME}/Unity/Hub/Editor/${UNITY_EXPECTED_VERSION}/Editor/Unity" ]; then
      candidate="${HOME}/Unity/Hub/Editor/${UNITY_EXPECTED_VERSION}/Editor/Unity"
    elif command -v Unity > /dev/null 2>&1; then
      candidate=$(command -v Unity)
    fi
  fi

  if [ -z "$candidate" ] || [ ! -f "$candidate" ] || [ ! -x "$candidate" ]; then
    if [ -n "$candidate" ]; then
      echo "${log_prefix}: 指定された Unity が実行できない: ${candidate}" >&2
    else
      echo "${log_prefix}: Unity ${UNITY_EXPECTED_VERSION} が見つからない。UNITY_BIN で場所を指定する" >&2
    fi
    return 1
  fi

  unity_detect_binary_info "$candidate" "$log_prefix" || return 1

  if [ "$UNITY_ACTUAL_VERSION" != "$UNITY_EXPECTED_VERSION" ]; then
    echo "${log_prefix}: Unity バージョンが一致しない (期待: ${UNITY_EXPECTED_VERSION}, 実際: ${UNITY_ACTUAL_VERSION}, パス: ${candidate})" >&2
    return 1
  fi

  # Hub 非管理の独自導入ではリビジョンメタデータが存在しないため取得できた場合のみ照合する
  if [ -n "$UNITY_EXPECTED_REVISION" ] \
    && [ -n "$UNITY_ACTUAL_REVISION" ] \
    && [ "${UNITY_ACTUAL_REVISION,,}" != "${UNITY_EXPECTED_REVISION,,}" ]; then
    echo "${log_prefix}: Unity リビジョンが一致しない (期待: ${UNITY_EXPECTED_REVISION}, 実際: ${UNITY_ACTUAL_REVISION}, パス: ${candidate})" >&2
    return 1
  fi

  UNITY_RESOLVED_BIN="$candidate"
  return 0
}

unity_check_lockfile() {
  local project_dir="${1:-sandbox}"
  local log_prefix="${2:-resolve-unity}"
  local lockfile="${project_dir}/Temp/UnityLockfile"

  if [ -e "$lockfile" ] || [ -L "$lockfile" ]; then
    echo "${log_prefix}: ${lockfile} が存在するため中止する（他の Unity プロセスが実行中、または異常終了後の残留）" >&2
    return 1
  fi

  return 0
}
