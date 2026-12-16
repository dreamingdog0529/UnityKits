#!/usr/bin/env bash
# sandbox デモの Android 署名済み APK をビルドし、apksigner で署名を検証する。
# 使い方: tools/build-android-apk.sh [--output <path>] [--signing-properties <path>] [--app-id <id>] [--skip-verify]
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -euo pipefail

script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
repo_root="$(cd -- "$script_dir/.." && pwd)"
sandbox_dir="$repo_root/sandbox"

# shellcheck source=lib/resolve-unity.sh
source "$script_dir/lib/resolve-unity.sh"

default_output="$sandbox_dir/Build/Android/unitykits-demo.apk"
default_signing_props="${SIGNING_PROPERTIES_PATH:-${HOME}/android-dev/unitykits-demo-signing.properties}"

output_path="$default_output"
signing_props="$default_signing_props"
skip_verify=0
app_id="${UNITYKITS_ANDROID_APP_ID:-}"

usage() {
    cat <<'EOF'
Usage: tools/build-android-apk.sh [options]

Options:
  --output <path>              Output APK path (default: sandbox/Build/Android/unitykits-demo.apk)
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
  UNITYKITS_ANDROID_VERSION_NAME
  UNITYKITS_ANDROID_VERSION_CODE
EOF
}

while [ $# -gt 0 ]; do
    case "$1" in
        --output)
            [ $# -ge 2 ] || { echo "build-android-apk: --output にはパスが必要" >&2; exit 2; }
            output_path="$2"
            shift 2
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
project_settings_file="$sandbox_dir/ProjectSettings/ProjectSettings.asset"
project_settings_backup="$tmp_dir/ProjectSettings.asset.bak"
cp "$project_settings_file" "$project_settings_backup"

cleanup() {
    # Unity がビルド中に ProjectSettings.asset を一時シリアライズしても鍵パス等を残留させない
    if [ -f "$project_settings_backup" ] && ! cmp -s "$project_settings_file" "$project_settings_backup"; then
        cp "$project_settings_backup" "$project_settings_file"
    fi
    rm -rf "$tmp_dir"
}
trap cleanup EXIT

if [ -n "${UNITYKITS_ANDROID_VERSION_NAME:-}" ] && [ -n "${UNITYKITS_ANDROID_VERSION_CODE:-}" ]; then
    :
elif [ -n "${UNITYKITS_ANDROID_VERSION_NAME:-}" ] || [ -n "${UNITYKITS_ANDROID_VERSION_CODE:-}" ]; then
    echo "build-android-apk: UNITYKITS_ANDROID_VERSION_NAME と UNITYKITS_ANDROID_VERSION_CODE は両方指定するか両方未指定にすること" >&2
    exit 1
else
    version_exports="$(python3 "$script_dir/resolve-sandbox-version.py" \
        --repo "$repo_root" \
        --project-settings "$project_settings_file" \
        --format shell)"
    eval "$version_exports"
fi
export UNITYKITS_ANDROID_VERSION_NAME
export UNITYKITS_ANDROID_VERSION_CODE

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
echo "build-android-apk: Version=${UNITYKITS_ANDROID_VERSION_NAME} (code=${UNITYKITS_ANDROID_VERSION_CODE})"

set +e
"$unity_bin" \
    -batchmode \
    -nographics \
    -quit \
    -projectPath "$sandbox_dir" \
    -buildTarget android \
    -executeMethod UnityKits.Sandbox.Editor.AndroidApkBuilder.Build \
    -logFile "$log_file"
rc=$?
set -e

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

resolve_android_build_tool() {
    local tool_name="$1"
    if command -v "$tool_name" >/dev/null 2>&1; then
        command -v "$tool_name"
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
            found="$(find "$bt_dir" -maxdepth 2 -type f -name "$tool_name" 2>/dev/null | sort -V | tail -n 1 || true)"
            if [ -n "$found" ]; then
                printf '%s\n' "$found"
                return 0
            fi
        fi
    done

    return 1
}

resolve_apksigner() {
    resolve_android_build_tool apksigner
}

resolve_aapt2() {
    resolve_android_build_tool aapt2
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

aapt2_bin="$(resolve_aapt2 || true)"
if [ -z "$aapt2_bin" ]; then
    echo "build-android-apk: バージョン検証用の aapt2 が見つからない" >&2
    exit 1
fi
echo "build-android-apk: APK バージョン検証を実行: $aapt2_bin"
badging_file="$tmp_dir/aapt2-badging.txt"
"$aapt2_bin" dump badging "$output_path" > "$badging_file"
python3 - "$badging_file" "$UNITYKITS_ANDROID_VERSION_NAME" "$UNITYKITS_ANDROID_VERSION_CODE" <<'PY'
import pathlib
import re
import sys

badging_path, expected_name, expected_code = sys.argv[1:4]
text = pathlib.Path(badging_path).read_text(encoding="utf-8", errors="replace")
package_line = next((line for line in text.splitlines() if line.startswith("package:")), "")
if not package_line:
    print("build-android-apk: aapt2 dump badging の出力に package 行が見つからない", file=sys.stderr)
    sys.exit(1)

code_match = re.search(r"\bversionCode='([^']*)'", package_line)
name_match = re.search(r"\bversionName='([^']*)'", package_line)
actual_code = code_match.group(1) if code_match else ""
actual_name = name_match.group(1) if name_match else ""

if actual_name != expected_name or actual_code != expected_code:
    print(
        f"build-android-apk: APK 埋め込みバージョンが不一致: "
        f"expected=versionName={expected_name} versionCode={expected_code} "
        f"actual=versionName={actual_name} versionCode={actual_code}",
        file=sys.stderr,
    )
    sys.exit(1)

print(f"build-android-apk: APK バージョン一致確認: versionName={actual_name} versionCode={actual_code}")
PY

echo "build-android-apk: OK ($output_path)"
