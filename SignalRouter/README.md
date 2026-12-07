# UnityKits.SignalRouter

UI 操作のコマンドルーティング・状態スナップショット・記録と再生を担うパッケージ（Unity `6000.6` / v2＋Fluent 標準形）。

## 概要

UI 操作を構造化コマンド (`SignalCommand`) として扱うライブラリ。主な入り口は CLI (`signalrouter`) で、MCP は対象外。コアは Pure C# (`netstandard2.1`) として `Unity/Runtime/` 直下に配置し、.NET `.csproj` からリンクする。通知表面は素の C# `event Action<...>` に統一し、R3 / VContainer / Debug は `versionDefines` による任意アダプタとして分離している（MessagePipe は導入しない）。

## 構成

```mermaid
flowchart LR
    CLI["CLI (signalrouter)"] -->|HTTP + Bearer| HttpServer["SignalHttpServer"]
    HttpServer --> Host["SignalHost (Pure C#)"]
    UnityHost["UnitySignalHost"] --> Host
    R3["UnityKits.SignalRouter.R3"] -.-> Host
    VContainer["UnityKits.SignalRouter.VContainer"] -.-> UnityHost
    Debug["UnityKits.SignalRouter.Debug"] -.-> Host
    Host --> Nodes["ISignalNode"]
    Host --> Store["ISignalRecordingStore"]
```

## パッケージ構成（`0.6.0`）

- `Unity/Runtime/` (`UnityKits.SignalRouter`, `noEngineReferences: true`) — `SignalHost` / `SignalHostBuilder`、値型 (`SignalValue`)、ノードモデル (`ISignalNode`, `SignalNodeBase`, `SignalNodeScope`)、制約 (`SignalRange`, `SignalOptions`)、決定的スナップショット (`SignalStateSnapshot`)、記録 (`SignalRecording`, `ISignalRecordingStore`)、比較 (`SignalStateComparer`)、再生 (`SignalReplayer`)
- `Unity/Runtime/Http/` (`UnityKits.SignalRouter.Http`, `noEngineReferences: true`) — `SignalHttpServer` / `SignalHttpServerBuilder`、`SignalHttpClient`、`SignalConnectionFile`、ワイヤー DTO
- `Unity/Runtime/Unity/` (`UnityKits.SignalRouter.Unity`) — `UnitySignalHost` / `UnitySignalHostBuilder`、`SignalHostBehaviour`
- `Unity/Runtime/R3/` (`UnityKits.SignalRouter.R3`, define: `UNITYKITS_SIGNALROUTER_R3`) — ゼロ常駐コスト `Observe*` 拡張群
- `Unity/Runtime/VContainer/` (`UnityKits.SignalRouter.VContainer`, define: `UNITYKITS_SIGNALROUTER_VCONTAINER`) — `builder.RegisterSignalRouter(...)`
- `Unity/Runtime/Debug/` (`UnityKits.SignalRouter.Debug`, define: `UNITYKITS_SIGNALROUTER_DEBUG`) — `host.BindDebug(hub, ...)`
- `src/UnityKits.SignalRouter.Cli/` (`net10.0`, `ToolCommandName=signalrouter`) — CLI 本体

## 使い方

### ホストの組み立てとスコープ登録

```csharp
var store = new FileSignalRecordingStore("recordings");
using var host = SignalHost.Create()
    .WithRecordingStore(store)
    .Build();

var clicks = 0;
var playerName = "Alice";

using var scope = host.BeginScope()
    .Button("menu.start", () => clicks++, label: "Start")
    .Input("profile.name", () => playerName, v => playerName = v, label: "Name");

var task = host.Send("profile.name", SignalActions.SetValue)
    .WithArg(SignalActions.ValueArgument, "Bob")
    .ExecuteAsync();
host.ProcessPending();
var result = await task;
```

### Unity ホストと任意アダプタ

```csharp
using var unityHost = UnitySignalHost.Create()
    .WithRecordingStore(store)
    .WithHttpServer(http => http.WithConnectionFile("signalrouter.json"))
    .Build()
    .Start();

// VContainer 任意アダプタ
builder.RegisterSignalRouter(h => h.WithHttpServer());

// R3 任意アダプタ
host.ObserveCommandCompleted().Subscribe(r => { }).AddTo(disposables);
host.ObserveRevision(replayCurrent: true).Subscribe(rev => { }).AddTo(disposables);

// Debug 任意アダプタ
host.BindDebug(debugHub).AddTo(disposables);
```

## CLI (`signalrouter`)

```bash
signalrouter [--pretty] [--no-wait] status
signalrouter nodes [--kind <kind>] [--prefix <prefix>] [--enabled-only]
signalrouter node <id>
signalrouter snapshot
signalrouter invoke <id>
signalrouter set <id> <value>
signalrouter close <id>
signalrouter send <id> <action> [--arg key=value ...]
signalrouter command <command-id>
signalrouter cancel <command-id>
signalrouter wait <node-id> [--value <value>] [--enabled <bool>] [--timeout <ms>]
signalrouter record start [--id <recording-id>]
signalrouter record stop
signalrouter recordings
signalrouter replay [--id <recording-id>]
```

接続先の解決順は、コマンドライン引数 (`--url`, `--token`, `--connection-file`)、環境変数 (`SIGNALROUTER_URL`, `SIGNALROUTER_TOKEN`, `SIGNALROUTER_CONNECTION_FILE`)、現在のディレクトリの `./signalrouter.json` の順。終了コードは、成功が `0`、実行時・通信エラーが `1`、構文エラーが `2`。
