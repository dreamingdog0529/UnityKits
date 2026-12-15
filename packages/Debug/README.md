# UnityKits.Debug

UnityKits モノレポの統合観測・遠隔制御レイヤー（UPM パッケージ `com.dreamingdog0529.debug` 0.6.0）

状態スナップショット（`ISignalSection`）と遠隔操作ノード（`ISignalNode`）を単一ホスト **`SignalHost`** に一本化し、**Signals**・**DebugHttpServer**・**CLI（`unitykits-debug`）** の 3 面と **DebugPanelView（UI Toolkit）** を提供する。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.debug": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Debug/Unity"
```

## 構成

| コンポーネント | 役割 | ターゲット |
| --- | --- | --- |
| `UnityKits.Debug` (`UnityKits.Debug.Signals`) | 単一ホスト `SignalHost`、セクション・ノード登録、コマンド実行・キュー、状態待機、記録・リプレイ・差分比較 | `netstandard2.1` |
| `UnityKits.Debug.Http` (`UnityKits.Debug.Http`) | ループバック限定 HTTP/JSON サーバー `DebugHttpServer`、クライアント `DebugHttpClient`、接続ファイル `DebugConnectionFile` | `netstandard2.1` / `net10.0` |
| `UnityKits.Debug.Cli` (`unitykits-debug`) | `DebugHttpServer` を操作する .NET ツール CLI | `net10.0` |
| `UnityKits.Debug.R3` | `SignalHost` 向けの R3 `Observable<T>` 拡張 | `netstandard2.1` |
| `UnityKits.Debug.Unity` | フレーム駆動ホスト `UnityDebugHost`、`DebugHostBehaviour` | Unity Runtime |
| `UnityKits.Debug.UI` | UI Toolkit オーバーレイ `DebugPanelView`・`DebugPanelModel` | Unity Runtime |
| `UnityKits.Debug.VContainer` | `RegisterDebug` DI 拡張 | Unity Runtime |
| `UnityKits.Debug.Core` | `UnityKits.Core` の Time・Lifecycle・Pooling・Logging 向けアダプタ | Unity Runtime |

## クイックスタート

### 1. SignalHost にセクションとノードを登録する

```csharp
using UnityKits.Debug.Signals;

using var host = SignalHost.Create().Build();

var paused = false;
var scale = 1.0;

using var scope = host.Scope()
    .AddSection("game", () => new { paused, scale })
    .AddButton("game.reset", () => { paused = false; scale = 1.0; }, "Reset")
    .AddToggle("game.paused", () => paused, v => paused = v, "Paused")
    .AddSlider("game.scale", 0, 4, () => scale, v => scale = v, step: 0.5, label: "Scale")
    .Build();

await host.SetValueAsync("game.scale", 0.5);
var snapshot = host.CaptureSnapshot();
```

### 2. HTTP サーバーを起動する

```csharp
using UnityKits.Debug.Http;

using var server = DebugHttpServer
    .Create(host)
    .WithAutoDispatch()
    .WithConnectionFile(".unitykits-debug.json")
    .Build()
    .Start();
```

Unity では `UnityDebugHost.Create().WithHttpServer().Build().Start()` と `DebugHostBehaviour`（または VContainer の `builder.RegisterDebug(...)`）でメインスレッド駆動のポンプを行う。

### 3. CLI (`unitykits-debug`) で操作する

```bash
unitykits-debug --connection-file .unitykits-debug.json status
unitykits-debug --connection-file .unitykits-debug.json snapshot
unitykits-debug --connection-file .unitykits-debug.json sections
unitykits-debug --connection-file .unitykits-debug.json section game
unitykits-debug --connection-file .unitykits-debug.json nodes --prefix game.
unitykits-debug --connection-file .unitykits-debug.json invoke game.reset
unitykits-debug --connection-file .unitykits-debug.json set game.paused true
unitykits-debug --connection-file .unitykits-debug.json wait game.paused --value true --timeout 3000
unitykits-debug --connection-file .unitykits-debug.json record start --id smoke
unitykits-debug --connection-file .unitykits-debug.json record stop
unitykits-debug --connection-file .unitykits-debug.json replay --id smoke
```

接続先は「`--url` + `--token` → `--connection-file` → `UNITYKITS_DEBUG_URL` + `UNITYKITS_DEBUG_TOKEN` → `UNITYKITS_DEBUG_CONNECTION_FILE` → 既定の `unitykits-debug.json`」の順で同一出所から解決する（片側のみの指定や異出所からの補完はエラー）。接続ファイルはユーザー専用の安全なディレクトリに作成し、ローカル接続専用として扱う。

遠隔サーバーへ接続する場合は平文 HTTP を使用できない。サーバー側で `WithAllowNonLoopback(true)`・明示 HTTPS・固定ポート・64 桁 hex の Bearer トークン・`WithAuthFailureLimit(...)` をすべて設定し、CLI 側で `--allow-remote` と HTTPS の `--url` / `--token` を明示する。

## HTTP API (`/v1/*`)

すべてのエンドポイントは `Authorization: Bearer <token>` を必須とし、`Origin` 拒否・`Host` 検証・`Cache-Control: no-store`・ボディサイズ上限・キュー上限・リクエストタイムアウトを強制する。平文 HTTP はループバック限定で、非ループバックでは明示 HTTPS・64 桁 hex トークン・認証失敗回数制限（超過時は `429 Too Many Requests`）が必須となる。

| メソッド | パス | 用途 |
| --- | --- | --- |
| `GET` | `/v1/health` | 稼働状態・リビジョン・件数・記録状態 |
| `GET` | `/v1/snapshot[?section=<name>]` | セクション・ノード統合スナップショット |
| `GET` | `/v1/sections` | セクション一覧 |
| `GET` | `/v1/sections/<name>` | 単一セクション取得 |
| `GET` | `/v1/nodes[?kind=&prefix=&enabledOnly=]` | ノード一覧とフィルタ |
| `GET` | `/v1/nodes/<id>` | 単一ノード取得 |
| `POST` | `/v1/commands` | コマンド投入・実行（`wait: true/false`） |
| `GET` | `/v1/commands/<id>` | コマンド実行結果取得 |
| `POST` | `/v1/commands/<id>/cancel` | 待機コマンドのキャンセル |
| `POST` | `/v1/wait` | ノード値・有効状態の条件待機 |
| `GET` | `/v1/recordings` | 記録 ID 一覧 |
| `POST` | `/v1/recordings/start` | 記録開始 |
| `POST` | `/v1/recordings/stop` | 記録停止・保存 |
| `POST` | `/v1/replay` | 記録のリプレイと最終スナップショット比較 |

## 依存関係

- `System.Text.Json` 8.0.6（.NET 側は `Directory.Packages.props` で一元管理、Unity sandbox 側は `sandbox/Assets/packages.config` の 8.0.5）
- `Microsoft.Extensions.Logging.Abstractions`
- `R3`（`UnityKits.Debug.R3`）
- `VContainer`（`UnityKits.Debug.VContainer`）
