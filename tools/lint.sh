#!/bin/bash
# コミット前のチェック。ステージ済み .cs のフォーマット検査と、影響する .NET
# ソリューションのビルドだけを行う。テストは実行しない（スイートは変更ごとの
# 検証フローで回す）。Unity のコンパイルも行わない（Unity 側のゲートは
# Task 3 のアナライザが通常のテスト実行時に担う）。
#
# 検査は作業ツリーではなくインデックスのスナップショットに対して行う。
# 未ステージ・未追跡の変更はスナップショットに入らないため、部分ステージの
# 状態でも「コミットされる内容そのもの」が検証できる。
# 使い方: tools/lint.sh [staged]（引数なしでも同じ動作）
set -u
cd "$(git rev-parse --show-toplevel)" || exit 1
ROOT=$PWD
export DOTNET_ROLL_FORWARD=LatestMajor
start=$(date +%s)

# 1. ステージ済みパスの収集（NUL 区切り。リネームは旧・新の両パスを取る）
declare -a all_paths=()
declare -a fmt_paths=()
while IFS= read -r -d '' status; do
  case "$status" in
    R* | C*)
      IFS= read -r -d '' old_path || break
      IFS= read -r -d '' new_path || break
      all_paths+=("$old_path" "$new_path")
      case "$status" in
        R*) fmt_paths+=("$new_path") ;;
        C*) fmt_paths+=("$new_path") ;;
      esac
      ;;
    D)
      IFS= read -r -d '' p || break
      all_paths+=("$p")
      ;;
    *)
      IFS= read -r -d '' p || break
      all_paths+=("$p")
      case "$status" in
        A | M | T) fmt_paths+=("$p") ;;
      esac
      ;;
  esac
done < <(git diff --cached --name-status -z)

if [ "${#all_paths[@]}" -eq 0 ]; then
  echo "lint: ステージ済みの変更がないためスキップします"
  exit 0
fi

# 2. フォーマット対象の .cs（.csharpierignore と同じ集合を除外する）と検査対象の .uss
declare -a cs_files=()
declare -a uss_files=()
for f in "${fmt_paths[@]}"; do
  case "$f" in
    *.cs)
      case "$f" in
        */Library/* | Library/* | */Temp/* | Temp/* | */obj/* | obj/* | */bin/* | bin/* | */Assets/Packages/*) ;;
        *) cs_files+=("$f") ;;
      esac
      ;;
    *.uss)
      case "$f" in
        */Library/* | Library/* | */Temp/* | Temp/* | */obj/* | obj/* | */bin/* | bin/* | */Assets/Packages/*) ;;
        *) uss_files+=("$f") ;;
      esac
      ;;
  esac
done

# 3. 影響するソリューションの判定（全ステージ済みパスから。削除・非 .cs の
#    ビルド入力・リネーム元も対象。ルートのビルド入力は全ソリューションに影響）
declare -A affected=()
mark() { affected["$1"]=1; }
for f in "${all_paths[@]}"; do
  case "$f" in
    .editorconfig | Directory.Build.props | Directory.Build.targets | .config/* | .csharpierrc)
      mark SignalRouter/SignalRouter.slnx
      mark SaveData/SaveData.slnx
      mark MasterSerializer/MasterSerializer.slnx
      mark Foundation/Foundation.slnx
      mark Time/Time.slnx
      mark Audio/Audio.slnx
      mark Lifecycle/Lifecycle.slnx
      mark Pooling/Pooling.slnx
      mark Debug/Debug.slnx
      mark LitMotionExtensions/LitMotionExtensions.slnx
      mark Logging/Logging.slnx
      mark Input/Input.slnx
      mark Graphics/Graphics.slnx
      mark AssetLoading/AssetLoading.slnx
      mark Navigation/Navigation.slnx
      mark Firebase.Crashlytics/Firebase.Crashlytics.slnx
      mark Firebase.Core/Firebase.Core.slnx
      ;;
    SignalRouter/Unity/*)
      # Unity adapter changes still trigger a SignalRouter solution build
      mark SignalRouter/SignalRouter.slnx
      ;;
    Foundation/Unity/*)
      mark Foundation/Foundation.slnx
      ;;
    Time/Unity/*)
      mark Time/Time.slnx
      ;;
    Audio/Unity/*)
      mark Audio/Audio.slnx
      ;;
    Lifecycle/Unity/*)
      mark Lifecycle/Lifecycle.slnx
      ;;
    Pooling/Unity/*)
      mark Pooling/Pooling.slnx
      ;;
    Debug/Unity/*)
      mark Debug/Debug.slnx
      ;;
    LitMotionExtensions/Unity/*)
      mark LitMotionExtensions/LitMotionExtensions.slnx
      ;;
    Logging/Unity/*)
      mark Logging/Logging.slnx
      mark Input/Input.slnx
      mark Graphics/Graphics.slnx
      ;;
    SaveData/Unity/* | SaveData/Unity.Editor/*)
      mark SaveData/SaveData.slnx
      ;;
    MasterSerializer/Unity/*)
      mark MasterSerializer/MasterSerializer.slnx
      ;;
    AssetLoading/Unity/*)
      mark AssetLoading/AssetLoading.slnx
      mark Navigation/Navigation.slnx
      ;;
    Firebase.Crashlytics/Unity/*)
      mark Firebase.Crashlytics/Firebase.Crashlytics.slnx
      ;;
    Firebase.Core/Unity/*)
      mark Firebase.Core/Firebase.Core.slnx
      mark Debug/Debug.slnx
      ;;
    */Unity/* | */Unity.Editor/*) ;;
    SignalRouter/*) mark SignalRouter/SignalRouter.slnx ;;
    SaveData/*) mark SaveData/SaveData.slnx ;;
    MasterSerializer/*) mark MasterSerializer/MasterSerializer.slnx ;;
    Foundation/*) mark Foundation/Foundation.slnx ;;
    Time/*) mark Time/Time.slnx ;;
    Audio/*) mark Audio/Audio.slnx ;;
    Lifecycle/*) mark Lifecycle/Lifecycle.slnx ;;
    Pooling/*) mark Pooling/Pooling.slnx ;;
    Debug/*) mark Debug/Debug.slnx ;;
    LitMotionExtensions/*) mark LitMotionExtensions/LitMotionExtensions.slnx ;;
    Logging/*) mark Logging/Logging.slnx ;;
    Input/*) mark Input/Input.slnx ;;
    Graphics/*) mark Graphics/Graphics.slnx ;;
    AssetLoading/*) mark AssetLoading/AssetLoading.slnx ;;
    Navigation/*) mark Navigation/Navigation.slnx ;;
    Firebase.Crashlytics/*) mark Firebase.Crashlytics/Firebase.Crashlytics.slnx ;;
    Firebase.Core/*) mark Firebase.Core/Firebase.Core.slnx ;;
  esac
done

if [ "${#cs_files[@]}" -eq 0 ] && [ "${#uss_files[@]}" -eq 0 ] && [ "${#affected[@]}" -eq 0 ]; then
  echo "lint: 対象の .cs / .uss 変更もビルド入力の変更もないためスキップします"
  exit 0
fi

# 4. カバレッジガード: ステージ済み .cs の所属プロジェクトが、そのライブラリの
#    ソリューションに含まれていることを確認する（含まれていないファイルは
#    ビルドに到達せず、検査をすり抜ける）
declare -A sln_cache=()
sln_projects() {
  local sln=$1
  if [ -z "${sln_cache[$sln]:-}" ]; then
    sln_cache[$sln]=$(dotnet sln "$sln" list 2>/dev/null | grep -i '\.csproj$' | sed 's|\\|/|g' || true)
  fi
  printf '%s\n' "${sln_cache[$sln]}"
}
lib_of() {
  case "$1" in
    SignalRouter/*) echo "SignalRouter/SignalRouter.slnx" ;;
    SaveData/*) echo "SaveData/SaveData.slnx" ;;
    MasterSerializer/*) echo "MasterSerializer/MasterSerializer.slnx" ;;
    Foundation/*) echo "Foundation/Foundation.slnx" ;;
    Time/*) echo "Time/Time.slnx" ;;
    Audio/*) echo "Audio/Audio.slnx" ;;
    Lifecycle/*) echo "Lifecycle/Lifecycle.slnx" ;;
    Pooling/*) echo "Pooling/Pooling.slnx" ;;
    Debug/*) echo "Debug/Debug.slnx" ;;
    LitMotionExtensions/*) echo "LitMotionExtensions/LitMotionExtensions.slnx" ;;
    Logging/*) echo "Logging/Logging.slnx" ;;
    Input/*) echo "Input/Input.slnx" ;;
    Graphics/*) echo "Graphics/Graphics.slnx" ;;
    AssetLoading/*) echo "AssetLoading/AssetLoading.slnx" ;;
    Navigation/*) echo "Navigation/Navigation.slnx" ;;
    Firebase.Crashlytics/*) echo "Firebase.Crashlytics/Firebase.Crashlytics.slnx" ;;
    Firebase.Core/*) echo "Firebase.Core/Firebase.Core.slnx" ;;
  esac
}
coverage_fail=""
check_coverage() {
  local f=$1 sln=$2 dir proj listed
  [ -n "$sln" ] || return 0
  dir=$(dirname "$f")
  proj=""
  while [ "$dir" != "." ] && [ "$dir" != "/" ]; do
    for c in "$ROOT/$dir"/*.csproj; do
      [ -e "$c" ] && { proj="${c#"$ROOT"/}"; break 2; }
    done
    dir=$(dirname "$dir")
  done
  [ -n "$proj" ] || return 0
  listed=$(sln_projects "$sln")
  local rel="${proj#$(dirname "$sln")/}"
  if ! printf '%s\n' "$listed" | grep -Fxq "$rel"; then
    coverage_fail="$coverage_fail
  $f（所属プロジェクト $proj が $sln に含まれていません）"
  fi
}
for f in "${cs_files[@]}"; do
  case "$f" in
    */Unity/* | */Unity.Editor/*)
      # Unity side sources are not built by the .NET solutions
      ;;
    *) check_coverage "$f" "$(lib_of "$f")" ;;
  esac
done
if [ -n "$coverage_fail" ]; then
  echo "lint: 次のファイルはビルド対象のソリューションに到達しません:"
  echo "$coverage_fail"
  echo "      プロジェクトをソリューションへ追加してからコミットしてください。"
  exit 1
fi

# 5. インデックスのスナップショットを作り、その中で検査する
snap=$(mktemp -d)
trap 'rm -rf "$snap"' EXIT
if ! git checkout-index -a -f --prefix="$snap/"; then
  echo "lint: インデックスのスナップショットを作成できませんでした"
  exit 1
fi
# .local-feed は gitignore 対象のため、実物へのリンクを張る（restore 用）
if [ -d "$ROOT/.local-feed" ] && [ ! -e "$snap/.local-feed" ]; then
  ln -s "$ROOT/.local-feed" "$snap/.local-feed"
fi
if [ -d "$ROOT/MasterSerializer/.local-feed" ] && [ ! -e "$snap/MasterSerializer/.local-feed" ]; then
  ln -s "$ROOT/MasterSerializer/.local-feed" "$snap/MasterSerializer/.local-feed"
fi
cd "$snap" || exit 1

# 6. フォーマット検査（ツール未復元なら一度だけ復元して再試行する）
if [ "${#cs_files[@]}" -gt 0 ]; then
  fmt_out=$(mktemp)
  if ! dotnet csharpier check "${cs_files[@]}" > "$fmt_out" 2>&1; then
    if grep -qi "not found" "$fmt_out"; then
      dotnet tool restore > /dev/null 2>&1
      if ! dotnet csharpier check "${cs_files[@]}" > "$fmt_out" 2>&1; then
        cat "$fmt_out"
        rm -f "$fmt_out"
        exit 1
      fi
    else
      cat "$fmt_out"
      rm -f "$fmt_out"
      exit 1
    fi
  fi
  rm -f "$fmt_out"
fi

# 6.5. USS ルール検査（タイプセレクタ禁止・色/文字サイズは CSS 変数のみ）
if [ "${#uss_files[@]}" -gt 0 ] && [ -f "tools/check-uss.py" ]; then
  if ! python3 tools/check-uss.py "${uss_files[@]}"; then
    exit 1
  fi
fi

# 7. 影響するソリューションのビルド（スナップショット内）
nbuilt=0
for sln in "${!affected[@]}"; do
  build_out=$(mktemp)
  if ! dotnet build "$sln" --nologo -v q > "$build_out" 2>&1; then
    echo "lint: ビルドに失敗しました: $sln"
    tail -30 "$build_out"
    rm -f "$build_out"
    exit 1
  fi
  rm -f "$build_out"
  nbuilt=$((nbuilt + 1))
done

# 8. サマリ
elapsed=$(( $(date +%s) - start ))
echo "lint: OK（.cs ${#cs_files[@]} 件、.uss ${#uss_files[@]} 件検査、ソリューション ${nbuilt} 件ビルド、${elapsed} 秒）"
exit 0
