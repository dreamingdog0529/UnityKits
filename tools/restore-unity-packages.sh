#!/bin/sh
# sandbox の packages.config に基づいて NuGet パッケージを Assets/Packages/ へ復元する。
# Unity のコンパイルエラーで OnLoadNugetPackageRestorer が走らない状態でも、
# バッチモード実行やプロジェクト起動の前に DLL を正規手順で揃えられる。
# 使い方: sh tools/restore-unity-packages.sh
set -eu
ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)

# 標準 PATH に無い場合のため、よくある配置先を補う
if [ -d "$HOME/dotnet" ]; then
  PATH="$HOME/dotnet:$PATH"
  export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/dotnet}"
fi
if [ -d "$HOME/.dotnet/tools" ]; then
  PATH="$HOME/.dotnet/tools:$PATH"
fi
export PATH
export DOTNET_ROLL_FORWARD=LatestMajor

if ! command -v nugetforunity > /dev/null 2>&1; then
  echo "restore-unity-packages: nugetforunity CLI が見つかりません。" >&2
  echo "  dotnet tool install -g NuGetForUnity.Cli で導入してから再実行してください。" >&2
  exit 1
fi

mkdir -p "$ROOT/.local-feed"
nugetforunity restore "$ROOT/sandbox"
