#!/usr/bin/env bash
# 4つの Roslyn SourceGenerator を Release ビルドし、既存の .meta を維持したまま
# 各キットの Unity/Analyzers/*.dll へ同期または整合検査 (--check) を行う。
if [ -z "${BASH_VERSION:-}" ]; then exec bash "$0" "$@"; fi
set -euo pipefail

if ! command -v dotnet >/dev/null 2>&1 && [ -x "${HOME:-}/dotnet/dotnet" ]; then
  export PATH="$HOME/dotnet:$PATH"
  export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/dotnet}"
fi

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

CHECK_ONLY=0
case "${1:-}" in
  "")
    ;;
  "--check")
    CHECK_ONLY=1
    ;;
  *)
    echo "sync-analyzers: 不明な引数: $1 (使い方: bash tools/sync-analyzers.sh [--check])" >&2
    exit 2
    ;;
esac

GENERATORS=(
  "packages/Audio/src/UnityKits.Audio.SourceGenerator/UnityKits.Audio.SourceGenerator.csproj:packages/Audio/Unity/Analyzers/UnityKits.Audio.SourceGenerator.dll"
  "packages/MasterSerializer/src/UnityKits.MasterSerializer.SourceGenerator/UnityKits.MasterSerializer.SourceGenerator.csproj:packages/MasterSerializer/Unity/Analyzers/UnityKits.MasterSerializer.SourceGenerator.dll"
  "packages/SaveData/src/UnityKits.SaveData.SourceGenerator/UnityKits.SaveData.SourceGenerator.csproj:packages/SaveData/Unity/Analyzers/UnityKits.SaveData.SourceGenerator.dll"
  "packages/Core/src/UnityKits.Time.SourceGenerator/UnityKits.Time.SourceGenerator.csproj:packages/Core/Unity/Analyzers/UnityKits.Time.SourceGenerator.dll"
)

drift=0
for entry in "${GENERATORS[@]}"; do
  csproj="${entry%%:*}"
  dest="${entry##*:}"
  name="$(basename "$csproj" .csproj)"
  src_dll="$(dirname "$csproj")/bin/Release/netstandard2.0/${name}.dll"

  dotnet build "$csproj" -c Release --no-incremental -p:Deterministic=true -p:ContinuousIntegrationBuild=true -p:IncludeSourceRevisionInInformationalVersion=false -p:DebugType=none -p:DebugSymbols=false -p:PathMap="${ROOT}=/src" --nologo -v:quiet --disable-build-servers

  if [ ! -f "$src_dll" ]; then
    echo "sync-analyzers: ビルド成果物が見つからない: $src_dll" >&2
    exit 1
  fi

  if [ "$CHECK_ONLY" -eq 1 ]; then
    if [ ! -f "$dest" ] || ! cmp -s "$src_dll" "$dest"; then
      echo "sync-analyzers: 差分あり -> $dest (bash tools/sync-analyzers.sh で再同期)" >&2
      drift=1
    else
      echo "sync-analyzers: OK -> $dest"
    fi
  else
    cp "$src_dll" "$dest"
    echo "sync-analyzers: 同期完了 -> $dest"
  fi
done

if [ "$CHECK_ONLY" -eq 1 ] && [ "$drift" -ne 0 ]; then
  exit 1
fi
