#!/bin/sh
# Microsoft.Unity.Analyzers (eng/analyzers/ のピン留め済み DLL) を各 Unity プロジェクトの
# Assets/RoslynAnalyzers/ へ配置する。冪等。引数で1プロジェクトだけにもできる。
# usage: tools/install-unity-analyzers.sh [プロジェクトの相対パス]
set -eu
ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
SRC="$ROOT/eng/analyzers"
PROJECTS="
DebugContracts/src/DebugContracts.Unity
EaseChain/src/EaseChain.Unity
Graphics/src/Graphics.Unity
MasterSheet/src/MasterSheet.Unity
Movement/src/Movement.Unity
PlayerData/src/PlayerData.Unity
RefinedUGUI/src/RefinedUGUI.Unity
SceneScope/src/SceneScope.Unity
SignalRouter/src/SignalRouter.Unity
Time/src/Time.Unity
"
if [ $# -ge 1 ]; then PROJECTS="$1"; fi
for proj in $PROJECTS; do
  dest="$ROOT/$proj/Assets/RoslynAnalyzers"
  mkdir -p "$dest"
  if [ ! -f "$ROOT/$proj/Assets/RoslynAnalyzers.meta" ]; then
    guid=$(python3 -c "import uuid; print(uuid.uuid4().hex)")
    printf "fileFormatVersion: 2\nguid: %s\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n  userData:\n  assetBundleName:\n  assetBundleVariant:\n" "$guid" > "$ROOT/$proj/Assets/RoslynAnalyzers.meta"
  fi
  cp "$SRC/Microsoft.Unity.Analyzers.dll" "$dest/Microsoft.Unity.Analyzers.dll"
  cp "$SRC/Microsoft.Unity.Analyzers.dll.meta" "$dest/Microsoft.Unity.Analyzers.dll.meta"
  echo "installed: $proj"
done
