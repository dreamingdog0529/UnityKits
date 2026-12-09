# UnityKits.Debug

デバッグ状態の収集・操作コントロールの登録・シグナル操作と録画リプレイ・統合 HTTP / CLI 遠隔制御を担う観測・遠隔制御パッケージ（v0.6.0）。

## 概要

機能ごとの状態セクションと操作コントロールを扱う `DebugHub`、UI・ゲーム操作の決定的なコマンド実行と録画・リプレイを扱う `SignalHost`、両者を単一ループバック HTTP サーバ（`/v1/health`・`/v1/debug/*`・`/v1/signals/*`）で提供する `DebugHttpServer`、Unity メインスレッド駆動ホスト `UnityDebugHost` / `DebugHostBehaviour`、および UI Toolkit パネル `DebugPanelModel` / `DebugPanelView` を単一のランタイムアセンブリに統合している。任意依存となる `UnityKits.Core`・R3・VContainer 連携のみを `versionDefines` による任意アダプタとして分離し、外部操作用の .NET グローバルツール `unitykits-debug`（`UnityKits.Debug.Cli`）を同梱する。

## 構成

- `Unity/Runtime/` (`UnityKits.Debug`) — `DebugHub`・`Signals` (`SignalHost`)・`Http` (`DebugHttpServer` / `DebugHttpClient` / `DebugConnectionFile`)・`Unity` (`UnityDebugHost` / `DebugHostBehaviour`)・`UI` (`DebugPanelModel` / `DebugPanelView`)
- `Unity/Runtime/Core/` (`UnityKits.Debug.Core`) — 任意アダプタ（`com.dreamingdog0529.core` 導入時に `UNITYKITS_DEBUG_CORE` で自動有効化）
- `Unity/Runtime/R3/` (`UnityKits.Debug.R3`) — 任意アダプタ（`com.cysharp.r3` 導入時に `UNITYKITS_DEBUG_R3` で自動有効化）
- `Unity/Runtime/VContainer/` (`UnityKits.Debug.VContainer`) — 任意アダプタ（`jp.hadashikick.vcontainer` 導入時に `UNITYKITS_DEBUG_VCONTAINER` で自動有効化）
- `src/UnityKits.Debug.Cli/` (`unitykits-debug`) — 統合 HTTP サーバを操作する .NET CLI ツール

## 入れ方

UPM で入れる。バージョンは `0.6.0`（Unity `6000.6`）。

```json
"com.dreamingdog0529.debug": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Debug/Unity"
```

NuGetForUnity での依存パッケージ:

- `UnityKits.Debug`: `System.Text.Json` 8.0.5 以上、`Microsoft.Extensions.Logging.Abstractions` 8.0.0 以上、`Microsoft.Bcl.TimeProvider` 8.0.0 以上

## 使い方

### Fluent スコープでセクションとコントロールを登録する

```csharp
using UnityKits.Debug;

var hub = new DebugHub();
var speed = 5.0;
var godMode = false;

using var registration = hub.Scope()
    .AddSection("player", () => new { speed, godMode })
    .AddButton("player.reset", () => speed = 5.0, label: "Reset")
    .AddToggle("player.god", () => godMode, v => godMode = v, label: "God Mode")
    .AddSlider("player.speed", 0, 20, () => speed, v => speed = v, step: 0.5, label: "Speed")
    .Build();

var json = hub.CaptureJson(indented: true);
var result = hub.SetValue("player.speed", 12.5);
```

### Unity 統合ホストと HTTP 遠隔制御（`UnityKits.Debug.Unity` / `UnityKits.Debug.Http`）

```csharp
using UnityKits.Debug.Unity;

using var host = UnityDebugHost.Create()
    .WithHttpServer(http => http.WithConnectionFile("./unitykits-debug.json"))
    .Build()
    .Start();

// host.Hub（DebugHub）と host.Signals（SignalHost）を単一 HTTP サーバで同時公開
// MonoBehaviour の Update / LateUpdate から host.ProcessFrame() を呼ぶ（または DebugHostBehaviour に Bind）
```

HTTP エンドポイント（Bearer 認証必須、`Origin` 拒否、`Host` 検証付き）:

- `GET /v1/health`
- `GET /v1/debug/snapshot[?section=<name>]`, `GET /v1/debug/sections`, `GET /v1/debug/sections/<name>`, `GET /v1/debug/controls`, `POST /v1/debug/controls/<id>/invoke`, `POST /v1/debug/controls/<id>/value`
- `GET /v1/signals/nodes`, `GET /v1/signals/nodes/<id>`, `GET /v1/signals/snapshot`, `POST /v1/signals/commands`, `GET /v1/signals/commands/<id>`, `POST /v1/signals/commands/<id>/cancel`, `POST /v1/signals/wait`, `GET /v1/signals/recordings`, `POST /v1/signals/recordings/start`, `POST /v1/signals/recordings/stop`, `POST /v1/signals/replay`

### CLI（`unitykits-debug`）

環境変数 `UNITYKITS_DEBUG_URL`・`UNITYKITS_DEBUG_TOKEN`・`UNITYKITS_DEBUG_CONNECTION_FILE`（既定 `./unitykits-debug.json`）で接続先を解決する。

```bash
unitykits-debug status
unitykits-debug debug sections
unitykits-debug debug snapshot --section player
unitykits-debug debug invoke player.reset
unitykits-debug debug set player.speed 12.5
unitykits-debug nodes
unitykits-debug invoke menu.start
```

### VContainer 連携（`UnityKits.Debug.VContainer`）

```csharp
using UnityKits.Debug.VContainer;

builder.RegisterDebug(host => host.WithHttpServer());
// DebugHub / DebugSectionRegistry / DebugControlRegistry / SignalHost / UnityDebugHost / DebugHostEntryPoint を一括登録
```

### R3 任意アダプタ（`UnityKits.Debug.R3`）

```csharp
using R3;
using UnityKits.Debug;
using UnityKits.Debug.Signals;

hub.ObserveControlExecuted().Subscribe(exec => Console.WriteLine(exec.ControlId));
signals.ObserveRevision().Subscribe(rev => Console.WriteLine(rev));
```

### インゲーム UI パネル（`UnityKits.Debug.UI`）

```csharp
using UnityEngine;
using UnityKits.Debug.UI;

var model = new DebugPanelModel(hub, logger);
var root = new GameObject("DebugPanel", typeof(DebugPanelView));
Object.DontDestroyOnLoad(root);

var view = root.GetComponent<DebugPanelView>();
view.Initialize(model, new DebugPanelViewOptions { SortingOrder = 2001 });
view.Show();
```
