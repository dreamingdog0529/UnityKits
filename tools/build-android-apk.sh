#!/usr/bin/env bash
# sandbox デモの Android 署名済み APK をビルドし、apksigner で署名を検証する。
# 使い方: tools/build-android-apk.sh [--output <path>] [--output-dir <新規ディレクトリ>]
#         [--signing-properties <path>] [--app-id <id>] [--skip-verify]
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -euo pipefail
invoked_pwd="$(pwd)"

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
repo_root="$(cd -- "$script_dir/.." && pwd)"
sandbox_dir="$repo_root/sandbox"

# shellcheck source=lib/resolve-unity.sh
source "$script_dir/lib/resolve-unity.sh"

default_output="$sandbox_dir/Build/Android/unitykits-demo.apk"
default_signing_props="${SIGNING_PROPERTIES_PATH:-${HOME}/android-dev/unitykits-demo-signing.properties}"

output_path="$default_output"
output_dir=""
output_dir_specified=0
evidence_started_at_utc=""
termination_signal="none"
tmp_dir=""
log_file=""
project_settings_file="$sandbox_dir/ProjectSettings/ProjectSettings.asset"
project_settings_backup=""
unity_pid=""
unity_pid_record=""
rc=""
signing_props="$default_signing_props"
skip_verify=0
app_id="${UNITYKITS_ANDROID_APP_ID:-}"
declare -a unity_command=()
declare -a evidence_secret_values=()

usage() {
    cat <<'EOF'
Usage: tools/build-android-apk.sh [options]

Options:
  --output <path>              Output APK path (default: sandbox/Build/Android/unitykits-demo.apk)
  --output-dir <directory>     Run-evidence directory. It must not exist yet and is never overwritten.
                               When given, the Unity log, Unity stdout and stderr, redacted launch
                               arguments, and exit information are kept there on every exit path.
                               Signing information and the ProjectSettings backup are not included.
                               Anything never produced stays absent and is recorded as missing
  --signing-properties <path>  Keystore properties file outside repo
                               (default: $SIGNING_PROPERTIES_PATH or $HOME/android-dev/unitykits-demo-signing.properties)
  --app-id <id>                Android applicationId override (default: ProjectSettings / AndroidApkBuilder default)
  --skip-verify                Skip apksigner signature verification
  -h, --help                   Show this help

Environment variable overrides (take precedence over properties file):
  UNITYKITS_ANDROID_KEYSTORE_PATH
  UNITYKITS_ANDROID_KEYSTORE_PASS
  UNITYKITS_ANDROID_KEYALIAS_NAME
  UNITYKITS_ANDROID_KEYALIAS_PASS
EOF
}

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
    local unity_stdout_state=""
    local unity_stderr_state=""
    local unity_args_state="missing"
    local unity_started="false"
    # 時限は呼出側が管理するため、TERM を時限切れと断定しない
    local timed_out="false"
    local state=""
    local secret=""

    for secret in "$signing_props" "${UNITYKITS_ANDROID_KEYSTORE_PATH:-}" \
        "${UNITYKITS_ANDROID_KEYSTORE_PASS:-}" "${UNITYKITS_ANDROID_KEYALIAS_NAME:-}" \
        "${UNITYKITS_ANDROID_KEYALIAS_PASS:-}"; do
        if [ -n "$secret" ]; then
            evidence_secret_values+=("$secret")
        fi
    done

    unity_log_state="$(evacuate_evidence_file "$log_file" "unity.log")"
    if [ -n "$tmp_dir" ]; then
        unity_stdout_state="$(evacuate_evidence_file "$tmp_dir/unity-stdout.log" "unity-stdout.log")"
        unity_stderr_state="$(evacuate_evidence_file "$tmp_dir/unity-stderr.log" "unity-stderr.log")"
    else
        unity_stdout_state="missing"
        unity_stderr_state="missing"
    fi
    for state in "$unity_log_state" "$unity_stdout_state" "$unity_stderr_state"; do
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
            printf 'script=%s\n' "build-android-apk.sh"
            printf 'apk_output=%s\n' "$output_path"
            printf 'started_at_utc=%s\n' "$evidence_started_at_utc"
            printf 'finished_at_utc=%s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
            printf 'script_pid=%s\n' "$$"
            printf 'unity_pid=%s\n' "$unity_pid_record"
            printf 'unity_started=%s\n' "$unity_started"
            printf 'unity_exit_code=%s\n' "$rc"
            printf 'script_exit_code=%s\n' "$script_rc"
            printf 'termination_signal=%s\n' "$termination_signal"
            printf 'timed_out=%s\n' "$timed_out"
            printf 'unity_args=%s\n' "$unity_args_state"
            printf 'unity_log=%s\n' "$unity_log_state"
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
    local failed=0
    trap - EXIT
    trap '' INT TERM
    set +e
    if [ -n "$unity_pid" ] && kill -0 "$unity_pid" 2>/dev/null; then
        kill "$unity_pid" 2>/dev/null || true
        wait "$unity_pid" 2>/dev/null
        rc=$?
    fi
    unity_pid=""
    # Unity がビルド中に ProjectSettings.asset を一時シリアライズしても鍵パス等を残留させない
    if [ -n "$project_settings_backup" ] && [ -f "$project_settings_backup" ] \
        && ! cmp -s "$project_settings_file" "$project_settings_backup"; then
        if ! cp "$project_settings_backup" "$project_settings_file"; then
            echo "build-android-apk: ProjectSettings.asset を復元できない" >&2
            failed=1
        fi
    fi
    if [ "$failed" -ne 0 ] && [ "$script_rc" -eq 0 ]; then
        script_rc=1
    fi
    if [ -n "$output_dir" ] && ! save_evidence "$script_rc"; then
        echo "build-android-apk: 実行証拠の退避に失敗した: $output_dir" >&2
        failed=1
    fi
    if [ "$failed" -ne 0 ]; then
        if [ -n "$tmp_dir" ]; then
            echo "build-android-apk: 一時ディレクトリを削除せず残す: $tmp_dir" >&2
        fi
        if [ "$script_rc" -eq 0 ]; then
            script_rc=1
        fi
        exit "$script_rc"
    fi
    if [ -n "$tmp_dir" ]; then
        rm -rf "$tmp_dir"
    fi
    exit "$script_rc"
}

while [ $# -gt 0 ]; do
    case "$1" in
        --output)
            [ $# -ge 2 ] || { echo "build-android-apk: --output にはパスが必要" >&2; exit 2; }
            output_path="$2"
            shift 2
            ;;
        --output-dir)
            if [ $# -lt 2 ] || [ -z "$2" ] || [[ "$2" == -* ]]; then
                echo "build-android-apk: --output-dir にはディレクトリパスが必要" >&2
                exit 2
            fi
            if [ "$output_dir_specified" -eq 1 ]; then
                echo "build-android-apk: --output-dir は 1 回だけ指定できる" >&2
                exit 2
            fi
            output_dir="$2"
            output_dir_specified=1
            shift 2
            ;;
        --output-dir=*)
            val="${1#--output-dir=}"
            if [ -z "$val" ] || [[ "$val" == -* ]]; then
                echo "build-android-apk: --output-dir にはディレクトリパスが必要" >&2
                exit 2
            fi
            if [ "$output_dir_specified" -eq 1 ]; then
                echo "build-android-apk: --output-dir は 1 回だけ指定できる" >&2
                exit 2
            fi
            output_dir="$val"
            output_dir_specified=1
            shift
            ;;
        --signing-properties)
            [ $# -ge 2 ] || { echo "build-android-apk: --signing-properties にはパスが必要" >&2; exit 2; }
            signing_props="$2"
            shift 2
            ;;
        --app-id)
            [ $# -ge 2 ] || { echo "build-android-apk: --app-id には値が必要" >&2; exit 2; }
            app_id="$2"
            shift 2
            ;;
        --skip-verify)
            skip_verify=1
            shift
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            echo "build-android-apk: 不明なオプション: $1" >&2
            usage >&2
            exit 2
            ;;
    esac
done

if [ "$output_dir_specified" -eq 1 ]; then
    case "$output_dir" in
        /*) ;;
        *) output_dir="$invoked_pwd/$output_dir" ;;
    esac
    if ! mkdir -p -- "$(dirname -- "$output_dir")"; then
        echo "build-android-apk: --output-dir の親ディレクトリを作成できない: $output_dir" >&2
        exit 2
    fi
    if ! mkdir -- "$output_dir" 2>/dev/null; then
        echo "build-android-apk: --output-dir を新規作成できない。既存先は上書きしない: $output_dir" >&2
        exit 2
    fi
    evidence_started_at_utc="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
fi

trap cleanup EXIT
trap 'termination_signal="INT"; exit 130' INT
trap 'termination_signal="TERM"; exit 143' TERM

check_secret_file_perms() {
    local target_file="$1"
    local label="$2"
    local perms
    if ! perms="$(stat -L -c '%a' "$target_file" 2>/dev/null)" || [ -z "$perms" ]; then
        echo "build-android-apk: ${label} のパーミッションを取得できない: $target_file" >&2
        exit 1
    fi
    if [ "$perms" != "600" ] && [ "$perms" != "400" ]; then
        echo "build-android-apk: ${label} のパーミッションは 600 または 400 に限定すること (現在: $perms): $target_file" >&2
        exit 1
    fi
}

load_signing_properties() {
    local props_file="$1"
    if [ ! -f "$props_file" ]; then
        return 1
    fi

    check_secret_file_perms "$props_file" "署名設定ファイル"

    local props_dir
    props_dir="$(cd -- "$(dirname -- "$props_file")" && pwd)"

    while IFS= read -r raw_line || [ -n "$raw_line" ]; do
        local line="${raw_line%$'\r'}"
        case "$line" in
            ''|\#*) continue ;;
        esac
        local key="${line%%=*}"
        local val="${line#*=}"
        case "$key" in
            storeFile)
                if [ -z "${UNITYKITS_ANDROID_KEYSTORE_PATH:-}" ]; then
                    case "$val" in
                        /*) UNITYKITS_ANDROID_KEYSTORE_PATH="$val" ;;
                        *) UNITYKITS_ANDROID_KEYSTORE_PATH="$props_dir/$val" ;;
                    esac
                fi
                ;;
            storePassword)
                UNITYKITS_ANDROID_KEYSTORE_PASS="${UNITYKITS_ANDROID_KEYSTORE_PASS:-$val}"
                ;;
            keyAlias)
                UNITYKITS_ANDROID_KEYALIAS_NAME="${UNITYKITS_ANDROID_KEYALIAS_NAME:-$val}"
                ;;
            keyPassword)
                UNITYKITS_ANDROID_KEYALIAS_PASS="${UNITYKITS_ANDROID_KEYALIAS_PASS:-$val}"
                ;;
        esac
    done < "$props_file"
}

if [ -z "${UNITYKITS_ANDROID_KEYSTORE_PATH:-}" ] \
    || [ -z "${UNITYKITS_ANDROID_KEYSTORE_PASS:-}" ] \
    || [ -z "${UNITYKITS_ANDROID_KEYALIAS_NAME:-}" ] \
    || [ -z "${UNITYKITS_ANDROID_KEYALIAS_PASS:-}" ]; then
    if ! load_signing_properties "$signing_props"; then
        echo "build-android-apk: 署名用環境変数が未設定かつ署名設定ファイルが存在しない: $signing_props" >&2
        exit 1
    fi
fi

if [ -z "${UNITYKITS_ANDROID_KEYSTORE_PATH:-}" ] \
    || [ -z "${UNITYKITS_ANDROID_KEYSTORE_PASS:-}" ] \
    || [ -z "${UNITYKITS_ANDROID_KEYALIAS_NAME:-}" ] \
    || [ -z "${UNITYKITS_ANDROID_KEYALIAS_PASS:-}" ]; then
    echo "build-android-apk: 署名設定が不足している (storeFile / storePassword / keyAlias / keyPassword が必要)" >&2
    exit 1
fi

if [ ! -f "$UNITYKITS_ANDROID_KEYSTORE_PATH" ]; then
    echo "build-android-apk: keystore ファイルが存在しない: $UNITYKITS_ANDROID_KEYSTORE_PATH" >&2
    exit 1
fi
check_secret_file_perms "$UNITYKITS_ANDROID_KEYSTORE_PATH" "keystore ファイル"

case "$output_path" in
    /*) ;;
    *) output_path="$repo_root/$output_path" ;;
esac

unity_check_lockfile "$sandbox_dir" "build-android-apk"
unity_resolve_bin "$sandbox_dir" "build-android-apk"
unity_bin="$UNITY_RESOLVED_BIN"

tmp_dir="$(mktemp -d)"
log_file="$tmp_dir/unity-android-build.log"
project_settings_backup="$tmp_dir/ProjectSettings.asset.bak"
cp "$project_settings_file" "$project_settings_backup"

mkdir -p "$(dirname -- "$output_path")"

export UNITYKITS_APK_OUTPUT_PATH="$output_path"
if [ -n "$app_id" ]; then
    export UNITYKITS_ANDROID_APP_ID="$app_id"
fi
export UNITYKITS_ANDROID_KEYSTORE_PATH
export UNITYKITS_ANDROID_KEYSTORE_PASS
export UNITYKITS_ANDROID_KEYALIAS_NAME
export UNITYKITS_ANDROID_KEYALIAS_PASS

echo "build-android-apk: Unity=$unity_bin"
echo "build-android-apk: Project=$sandbox_dir"
echo "build-android-apk: Output=$output_path"

unity_command=(
    "$unity_bin"
    -batchmode
    -nographics
    -quit
    -projectPath "$sandbox_dir"
    -buildTarget android
    -executeMethod UnityKits.Sandbox.Editor.AndroidApkBuilder.Build
    -logFile "$log_file"
)

if [ -n "$output_dir" ]; then
    if ! write_unity_args; then
        echo "build-android-apk: 起動引数を退避できない: $output_dir/unity-args.txt" >&2
        exit 1
    fi
    "${unity_command[@]}" > "$tmp_dir/unity-stdout.log" 2> "$tmp_dir/unity-stderr.log" &
else
    "${unity_command[@]}" &
fi
unity_pid=$!
unity_pid_record="$unity_pid"
set +e
wait "$unity_pid"
rc=$?
set -e
unity_pid=""

if grep -qE "error CS[0-9]+" "$log_file"; then
    echo "build-android-apk: C# コンパイルエラーを検出:" >&2
    grep -nE "error CS[0-9]+" "$log_file" | head -n 40 >&2
    exit 1
fi

if [ "$rc" -ne 0 ]; then
    echo "build-android-apk: Android APK ビルドが失敗 (exit code $rc)" >&2
    tail -n 60 "$log_file" >&2
    exit "$rc"
fi

if [ ! -f "$output_path" ]; then
    echo "build-android-apk: Unity は 0 で終了したが APK が生成されていない: $output_path" >&2
    exit 1
fi

apk_size="$(stat -c '%s' "$output_path")"
echo "build-android-apk: APK 生成完了: $output_path (${apk_size} bytes)"

resolve_apksigner() {
    if command -v apksigner >/dev/null 2>&1; then
        command -v apksigner
        return 0
    fi

    local unity_editor_dir
    unity_editor_dir="$(dirname -- "$unity_bin")"
    local candidates=(
        "${ANDROID_HOME:-}/build-tools"
        "${ANDROID_SDK_ROOT:-}/build-tools"
        "$unity_editor_dir/Data/PlaybackEngines/AndroidPlayer/SDK/build-tools"
        "${HOME}/android-dev/sdk/build-tools"
    )
    local bt_dir found
    for bt_dir in "${candidates[@]}"; do
        if [ -n "$bt_dir" ] && [ -d "$bt_dir" ]; then
            found="$(find "$bt_dir" -maxdepth 2 -type f -name apksigner 2>/dev/null | sort -V | tail -n 1 || true)"
            if [ -n "$found" ]; then
                printf '%s\n' "$found"
                return 0
            fi
        fi
    done

    return 1
}

resolve_java_bin_dir() {
    if command -v java >/dev/null 2>&1; then
        dirname -- "$(command -v java)"
        return 0
    fi

    local unity_editor_dir
    unity_editor_dir="$(dirname -- "$unity_bin")"
    local candidates=(
        "${JAVA_HOME:-}/bin"
        "$unity_editor_dir/Data/PlaybackEngines/AndroidPlayer/OpenJDK/bin"
        "${HOME}/android-dev/jdk/bin"
    )
    local jdk_dir
    for jdk_dir in "${candidates[@]}"; do
        if [ -n "$jdk_dir" ] && [ -x "$jdk_dir/java" ]; then
            printf '%s\n' "$jdk_dir"
            return 0
        fi
    done

    return 1
}

if [ "$skip_verify" -eq 0 ]; then
    apksigner_bin="$(resolve_apksigner || true)"
    if [ -z "$apksigner_bin" ]; then
        echo "build-android-apk: 署名検証用の apksigner が見つからない" >&2
        exit 1
    fi
    java_bin_dir="$(resolve_java_bin_dir || true)"
    echo "build-android-apk: 署名検証を実行: $apksigner_bin"
    if [ -n "$java_bin_dir" ]; then
        PATH="$java_bin_dir:$PATH" "$apksigner_bin" verify --print-certs "$output_path"
    else
        "$apksigner_bin" verify --print-certs "$output_path"
    fi
fi

echo "build-android-apk: OK ($output_path)"
