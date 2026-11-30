#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"

WORK="$(mktemp -d)"
HOST_PID=""
cleanup() {
  if [ -n "$HOST_PID" ]; then kill "$HOST_PID" 2>/dev/null || true; fi
  rm -rf "$WORK"
}
trap cleanup EXIT

dotnet build ../SignalRouter.Cli -c Release --nologo -v q
dotnet build . -c Release --nologo -v q

dotnet bin/Release/net10.0/SignalRouter.SandboxHost.dll \
  --connection-file "$WORK/signalrouter.json" --store "$WORK/store" &
HOST_PID=$!

for _ in $(seq 1 100); do
  [ -f "$WORK/signalrouter.json" ] && break
  sleep 0.2
done
[ -f "$WORK/signalrouter.json" ] || { echo "host did not write a connection file"; exit 1; }

CLI=(dotnet ../SignalRouter.Cli/bin/Release/net10.0/SignalRouter.Cli.dll
     --connection-file "$WORK/signalrouter.json")

"${CLI[@]}" nodes | grep -q "sample-button"
"${CLI[@]}" nodes | grep -q "sample-slider"
"${CLI[@]}" node sample-slider | grep -q '"valueFormat"'
"${CLI[@]}" node sample-slider | grep -q '"examples"'
"${CLI[@]}" record start
"${CLI[@]}" invoke sample-button
"${CLI[@]}" set sample-slider 4.2 | grep -q '"value":4'
"${CLI[@]}" record stop
"${CLI[@]}" replay | grep -q '"outcome":"Equal"'

echo "roundtrip: OK"
