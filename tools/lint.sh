#!/bin/bash
# コミット前のチェック。ステージ済み .cs のフォーマット検査、.uss 検査、
# .slnx カバレッジ検証、および影響する .NET ソリューションのビルドを行う。
# 検査はインデックスのスナップショットに対して実行する。
# 使い方: tools/lint.sh [staged]（引数なしでも同じ動作）

# sh 起動時の構文エラー防止のため bash で再実行
if [ -z "${BASH_VERSION:-}" ]; then
  exec bash "$0" "$@"
fi

# 非ログインシェルで dotnet が PATH にない場合の標準配置補完
if ! command -v dotnet >/dev/null 2>&1 && [ -x "${HOME:-}/dotnet/dotnet" ]; then
  export PATH="$HOME/dotnet:$PATH"
  export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/dotnet}"
fi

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
      fmt_paths+=("$new_path")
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

# 2. フォーマット対象の .cs と検査対象の .uss
declare -a cs_files=()
declare -a uss_files=()
for f in "${fmt_paths[@]}"; do
  case "$f" in
    *.cs)
      case "$f" in
        */Library/* | Library/* | */Temp/* | Temp/* | */obj/* | obj/* | */bin/* | bin/* | */.godot/* | .godot/* | */Assets/Packages/* | .claude/*) ;;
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

# 3. インデックスのスナップショットを作り、その中で影響解決と全検査を実行する
snap=$(mktemp -d) || exit 1
log_dir=$(mktemp -d) || { rm -rf "$snap"; exit 1; }
trap 'rm -rf "$snap" "$log_dir"' EXIT
if ! git checkout-index -a -f --prefix="$snap/"; then
  echo "lint: インデックスのスナップショットを作成できませんでした"
  exit 1
fi
if [ -d "$ROOT/.local-feed" ] && [ ! -e "$snap/.local-feed" ]; then
  ln -s "$ROOT/.local-feed" "$snap/.local-feed"
else
  mkdir -p "$snap/.local-feed"
fi
cd "$snap" || exit 1

# 4. 影響するソリューションの判定（スナップショット上の packages/*/*.slnx を動的解決）
declare -a all_solutions=()
for s in packages/*/*.slnx; do
  [ -f "$s" ] && all_solutions+=("$s")
done

declare -A affected=()
mark() {
  [ -f "$1" ] && affected["$1"]=1
}
build_all=0
mark_all() {
  build_all=1
}

declare -A godot_kits=()
if [ -f "sandbox-godot/SandboxGodot.csproj" ]; then
  while IFS= read -r gk; do
    [ -n "$gk" ] && godot_kits["$gk"]=1
  done < <(
    python3 - "sandbox-godot/SandboxGodot.csproj" <<'PY' 2>/dev/null || true
import pathlib, sys, xml.etree.ElementTree as ET
root = ET.parse(pathlib.Path(sys.argv[1])).getroot()
kits = set()
for pr in root.findall(".//ProjectReference"):
    inc = (pr.attrib.get("Include") or "").replace("\\", "/")
    parts = [p for p in inc.split("/") if p not in ("", ".", "..")]
    if len(parts) >= 3 and parts[0] == "packages" and parts[2] in ("src", "Godot"):
        kits.add(parts[1])
for k in sorted(kits):
    print(k)
PY
  )
fi

force_consistency=0
for f in "${all_paths[@]}"; do
  case "$f" in
    .editorconfig | Directory.Build.props | Directory.Build.targets | Directory.Packages.props | nuget.config | global.json | UnityKits.slnx | .config/* | .csharpierrc)
      mark_all
      ;;
    sandbox-godot/* | tools/godot-version.txt)
      mark "sandbox-godot/SandboxGodot.csproj"
      force_consistency=1
      ;;
    tools/check-repo-consistency.py)
      force_consistency=1
      ;;
    packages/*/*)
      kit="${f#packages/}"
      kit="${kit%%/*}"
      if [ -f "packages/$kit/$kit.slnx" ]; then
        mark "packages/$kit/$kit.slnx"
      elif [ "$kit" = "Core" ]; then
        while IFS= read -r c; do
          [ -n "$c" ] && mark "$c"
        done < <(find packages/Core/src packages/Core/Godot packages/Core/tests packages/Core/benchmarks -name '*.csproj' 2>/dev/null | sort)
      fi
      # Debug.Adapters.Tests が横断参照するキットの変更は Debug.slnx も再ビルド
      case "$kit" in
        Core | Graphics | AssetLoading | Firebase.Core)
          mark "packages/Debug/Debug.slnx"
          ;;
      esac
      if [ -n "${godot_kits[$kit]+x}" ]; then
        mark "sandbox-godot/SandboxGodot.csproj"
      fi
      ;;
  esac
done

# ルート統合ビルドが必要な場合は個別ソリューションの重複ビルドを省略
if [ "$build_all" -eq 1 ]; then
  affected=()
  if [ -f "UnityKits.slnx" ]; then
    affected["UnityKits.slnx"]=1
  else
    for s in "${all_solutions[@]}"; do
      affected["$s"]=1
    done
  fi
  mark "sandbox-godot/SandboxGodot.csproj"
fi

if [ "${#cs_files[@]}" -eq 0 ] && [ "${#uss_files[@]}" -eq 0 ] && [ "${#affected[@]}" -eq 0 ] && [ "$force_consistency" -eq 0 ]; then
  echo "lint: 対象の .cs / .uss 変更もビルド入力の変更もないためスキップします"
  exit 0
fi

# 5. カバレッジガード: スナップショット上で所属プロジェクトが個別 .slnx と UnityKits.slnx に含まれることを確認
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
    packages/*/*)
      local kit="${1#packages/}"
      kit="${kit%%/*}"
      if [ -f "packages/$kit/$kit.slnx" ]; then
        echo "packages/$kit/$kit.slnx"
      fi
      ;;
  esac
}
coverage_fail=""
check_coverage() {
  local f=$1 sln=$2 dir proj listed rel
  dir=$(dirname "$f")
  proj=""
  while [ "$dir" != "." ] && [ "$dir" != "/" ]; do
    for c in "$snap/$dir"/*.csproj; do
      [ -e "$c" ] && { proj="${c#"$snap"/}"; break 2; }
    done
    dir=$(dirname "$dir")
  done
  [ -n "$proj" ] || return 0
  if [ -n "$sln" ]; then
    listed=$(sln_projects "$sln")
    rel="${proj#$(dirname "$sln")/}"
    if ! printf '%s\n' "$listed" | grep -Fxq "$rel"; then
      coverage_fail="$coverage_fail
  $f（所属プロジェクト $proj が $sln に含まれていません）"
    fi
  fi
  if [ -f "UnityKits.slnx" ]; then
    listed=$(sln_projects "UnityKits.slnx")
    if ! printf '%s\n' "$listed" | grep -Fxq "$proj"; then
      coverage_fail="$coverage_fail
  $f（所属プロジェクト $proj が UnityKits.slnx に含まれていません）"
    fi
  fi
}
for f in "${cs_files[@]}"; do
  case "$f" in
    */Unity/* | */Unity.Editor/* | sandbox/* | sandbox-godot/*) ;;
    *) check_coverage "$f" "$(lib_of "$f")" ;;
  esac
done
if [ -n "$coverage_fail" ]; then
  echo "lint: 次のファイルはビルド対象のソリューションに到達しません:"
  echo "$coverage_fail"
  echo "      プロジェクトをソリューションへ追加してからコミットしてください。"
  exit 1
fi

# 6. フォーマット検査（ツール未復元なら一度だけ復元して再試行する）
if [ "${#cs_files[@]}" -gt 0 ]; then
  fmt_out="$log_dir/fmt.log"
  if ! dotnet csharpier check "${cs_files[@]}" > "$fmt_out" 2>&1; then
    if grep -qi "not found" "$fmt_out"; then
      dotnet tool restore > /dev/null 2>&1
      if ! dotnet csharpier check "${cs_files[@]}" > "$fmt_out" 2>&1; then
        cat "$fmt_out"
        exit 1
      fi
    else
      cat "$fmt_out"
      exit 1
    fi
  fi
fi

# 6.5. USS ルール検査（タイプセレクタ禁止・色/文字サイズは CSS 変数のみ）
if [ "${#uss_files[@]}" -gt 0 ] && [ -f "tools/check-uss.py" ]; then
  if ! python3 tools/check-uss.py "${uss_files[@]}"; then
    exit 1
  fi
fi

# 6.8. リポジトリ整合性検査（slnx 網羅性・版数一致・TFM・CPM 構成）
if [ -f "tools/check-repo-consistency.py" ]; then
  if ! python3 tools/check-repo-consistency.py; then
    exit 1
  fi
fi

# 7. 影響するソリューションのビルド（スナップショット内）
nbuilt=0
for sln in "${!affected[@]}"; do
  build_out="$log_dir/build.log"
  if ! dotnet build "$sln" --nologo -v q --disable-build-servers > "$build_out" 2>&1; then
    echo "lint: ビルドに失敗しました: $sln"
    tail -30 "$build_out"
    exit 1
  fi
  nbuilt=$((nbuilt + 1))
done

# 8. サマリ
elapsed=$(( $(date +%s) - start ))
echo "lint: OK（.cs ${#cs_files[@]} 件、.uss ${#uss_files[@]} 件検査、ソリューション ${nbuilt} 件ビルド、${elapsed} 秒）"
exit 0
