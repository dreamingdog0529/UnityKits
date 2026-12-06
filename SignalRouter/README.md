# UnityKits.SignalRouter

UI 操作のコマンドルーティング・状態スナップショット・記録と再生を担うパッケージ

## 概要

UI 操作を構造化コマンド (`SignalCommand`) として扱うライブラリ。主な入り口は CLI (`signalrouter`) で、コアは Pure C# (`netstandard2.1`) で書かれている。

ホスト (`SignalHost`) へ UI 要素をノード (`ISignalNode`) として登録し、外部（CLI やテスト）から投入されたコマンドをフレーム境界 (`ProcessPending`) で安全に処理する。操作列は決定的な正規化 JSON + SHA-256 ダイジェスト付きで記録でき、別のホスト環境で再生して状態差分を自動検証できる。

## 構成

CLI はプロセス内にホストを持たず、ローカル loopback の HTTP ゲートウェイ (`SignalHttpServer`) 越しに実行中のアプリへ接続する。

```mermaid
flowchart LR
    CLI["CLI (signalrouter)"] -->|HTTP + Bearer| HttpServer["SignalHttpServer"]
    HttpServer --> Host["SignalHost"]
    UnityHost["UnitySignalHost"] --> Host
    Host --> Nodes["ISignalNode"]
    Host --> Store["ISignalRecordingStore"]
```

## パッケージ

バージョンは `0.5.0`。

- `UnityKits.SignalRouter` (`netstandard2.1`) — `SignalHost`、値型 (`SignalValue`)、ノードモデル (`ISignalNode`, `SignalNodeBase`)、制約 (`SignalRange`, `SignalOptions`)、決定的スナップショット (`SignalStateSnapshot`)、記録 (`SignalRecording`, `ISignalRecordingStore`)、比較 (`SignalStateComparer`)、再生 (`SignalReplayer`)
- `UnityKits.SignalRouter.Http` (`netstandard2.1`) — `SignalHttpServer`、`SignalHttpClient`、`SignalConnectionFile`、ワイヤー DTO
- `UnityKits.SignalRouter.Cli` (`net10.0`, `ToolCommandName=signalrouter`) — CLI 本体
- `com.dreamingdog0529.signalrouter` (UPM: `SignalRouter/Unity`) — `UnitySignalHost`、`SignalHostBehaviour`、`UnitySignalHostOptions`

## 移行ノート

### 0.5.0 (0 からの全面再設計・破壊的変更)

旧 `SignalRouterKernel` / `Sessions` / `Tck` / `ControlCatalog` 体系を廃止し、.NET 標準ライブラリの設計慣習（`TimeProvider`, `Task<T>`/`ValueTask<T>`, `CancellationToken`, `IDisposable` 登録ハンドル, `Try*` パターン, `IReadOnlyList<T>`/`IReadOnlyDictionary<K,V>`）に沿って 0 から再設計した。

| 旧名 (0.4.0) | 新名 (0.5.0) |
|---|---|
| `SignalRouterKernel` / `SignalRouterOptions` | `SignalHost` / `SignalHostOptions` |
| `FieldValue` (`Predicates`) | `SignalValue` |
| `SliderSpec` / `SelectSpec` | `SignalRange` / `SignalOptions` |
| `ControlCatalog` / `IControl` / `ControlBase` | `SignalHost` へ直接登録する `ISignalNode` / `SignalNodeBase` および `RegisterButton` 等の拡張メソッド |
| `Advance(AdvanceBudget)` / `UnityAdvanceHost` | `SignalHost.ProcessPending()` / `UnitySignalHost.ProcessFrame()` |
| `IMonotonicClock` / `ManualClock` | `System.TimeProvider` |
| `DurableSessionRecorder` / `ISessionStore` / `SessionReplayer` | `SignalHost.StartRecording/StopRecording` / `ISignalRecordingStore` / `SignalReplayer` |
| `SignalRouterHttpHost` / `HttpHostOptions` / `ConnectionFile` | `SignalHttpServer` / `SignalHttpServerOptions` / `SignalConnectionFile` + `SignalHttpClient` |
| `UnitySignalRouterHost` / `SignalRouterHostBehaviour` | `UnitySignalHost` / `SignalHostBehaviour` |

## 使い方

### ホストの組み立てと操作

```csharp
var store = new FileSignalRecordingStore("recordings");
using var host = new SignalHost(new SignalHostOptions { RecordingStore = store });

var clicks = 0;
using var btn = host.RegisterButton("menu.start", () => clicks++, label: "Start");

var task = host.InvokeAsync("menu.start");
host.ProcessPending();
var result = await task;
```

### 記録と再生

```csharp
host.StartRecording("smoke-1");
await host.InvokeAsync("menu.start");
var recording = host.StopRecording();

var replay = await SignalReplayer.ReplayAsync(store, "smoke-1", () => CreateFreshHost());
```

## CLI (`signalrouter`)

```bash
signalrouter status
signalrouter nodes
signalrouter node <id>
signalrouter snapshot
signalrouter invoke <id>
signalrouter set <id> <value>
signalrouter close <id>
signalrouter send <id> <action> [--arg key=value ...]
signalrouter command <command-id>
signalrouter record start [--id <recording-id>]
signalrouter record stop
signalrouter recordings
signalrouter replay [--id <recording-id>]
```

接続先の解決順は、コマンドライン引数 (`--url`, `--token`, `--connection-file`)、環境変数 (`SIGNALROUTER_URL`, `SIGNALROUTER_TOKEN`, `SIGNALROUTER_CONNECTION_FILE`)、現在のディレクトリの `./signalrouter.json` の順。終了コードは、成功が `0`、実行時・通信エラーが `1`、構文エラーが `2`。
