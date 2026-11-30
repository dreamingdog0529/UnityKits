#!/bin/sh
# コミット前のチェック。ステージ済み .cs のフォーマット検査と、影響する .NET
# ソリューションのビルドだけを行う。テストは実行しない（スイートは変更ごとの
# 検証フローで回す）。Unity のコンパイルも行わない（Unity 側のゲートは
# Task 3 のアナライザが通常のテスト実行時に担う）。
# 使い方: tools/lint.sh [staged]（引数なしでも同じ動作）
set -u
cd "$(git rev-parse --show-toplevel)" || exit 1
export DOTNET_ROLL_FORWARD=LatestMajor
start=$(date +%s)

# 1. ステージ済みファイルの収集
staged=$(git diff --cached --name-only --diff-filter=ACMR)

# 2. .cs だけに絞り、.csharpierignore と同じ集合を除外する
cs_files=""
for f in $staged; do
  case "$f" in
    *.cs)
      case "$f" in
        */Library/* | Library/* | */Temp/* | Temp/* | */obj/* | obj/* | */bin/* | bin/* | */Assets/Packages/*) ;;
        *) cs_files="$cs_files $f" ;;
      esac
      ;;
  esac
done
if [ -z "$cs_files" ]; then
  echo "lint: ステージ済みの .cs 変更がないためスキップします"
  exit 0
fi

# 3. 部分ステージのガード（ステージ内容と作業ツリーが食い違うファイルは検査できない）
unstaged=$(git diff --name-only)
partial=""
for f in $cs_files; do
  for u in $unstaged; do
    if [ "$f" = "$u" ]; then partial="$partial $f"; fi
  done
done
if [ -n "$partial" ]; then
  echo "lint: 次のファイルは部分的にステージされています（未ステージの変更が残っています）。"
  echo "      全てステージするか、変更を取り消してからコミットしてください。"
  for f in $partial; do echo "  $f"; done
  exit 1
fi

# 4. フォーマット検査（ツール未復元なら一度だけ復元して再試行する）
fmt_out=$(mktemp)
if ! dotnet csharpier check $cs_files > "$fmt_out" 2>&1; then
  if grep -qi "not found" "$fmt_out"; then
    dotnet tool restore > /dev/null 2>&1
    if ! dotnet csharpier check $cs_files > "$fmt_out" 2>&1; then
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

# 5. 影響する .NET ソリューションのビルド（Unity プロジェクト配下は対象外）
solutions=""
for f in $cs_files; do
  case "$f" in
    */src/*.Unity/*) ;;
    SignalRouter/*) solutions="$solutions SignalRouter/SignalRouter.slnx" ;;
    PlayerData/*) solutions="$solutions PlayerData/PlayerData.slnx" ;;
    MasterSheet/*) solutions="$solutions MasterSheet/MasterSheet.sln" ;;
    EaseChain/*) solutions="$solutions EaseChain/EaseChain.slnx" ;;
  esac
done
built=""
for sln in $solutions; do
  case " $built " in
    *" $sln "*) ;;
    *)
      built="$built $sln"
      build_out=$(mktemp)
      if ! dotnet build "$sln" --nologo -v q > "$build_out" 2>&1; then
        echo "lint: ビルドに失敗しました: $sln"
        tail -30 "$build_out"
        rm -f "$build_out"
        exit 1
      fi
      rm -f "$build_out"
      ;;
  esac
done

# 6. サマリ
count=$(echo $cs_files | wc -w)
nbuilt=$(echo $built | wc -w)
elapsed=$(( $(date +%s) - start ))
echo "lint: OK（.cs ${count} 件検査、ソリューション ${nbuilt} 件ビルド、${elapsed} 秒）"
exit 0
