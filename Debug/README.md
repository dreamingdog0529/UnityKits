# UnityKits.Debug

デバッグ状態の収集・操作コントロールの登録・ライブ観測を担うパッケージ（v0.5.0 / v2 + Fluent 標準形）。

## 概要

機能ごとの状態セクションと実行中の操作コントロールを登録し、例外を隔離した JSON スナップショットとして一括取得・操作するための基盤。コア (`UnityKits.Debug`) と HTTP サーバ (`UnityKits.Debug.Http`) は Unity API に依存しない Pure C# アセンブリであり、C# イベントと `Task` / `ValueTask` を標準とする。R3 と VContainer は `versionDefines` による任意アダプタとして分離している。

## 構成

- `Unity/Runtime/` (`UnityKits.Debug`) — Pure C# コア（`noEngineReferences: true`）
- `Unity/Runtime/Http/` (`UnityKits.Debug.Http`) — Pure C# HTTP JSON API サーバ（`Pump()` / `AutoDispatch` / `IAsyncDisposable`）
- `Unity/Runtime/Http/Unity/` (`UnityKits.Debug.Http.Unity`) — Unity メインスレッド `Update` 連携ホスト (`UnityDebugHttpHost`)
- `Unity/Runtime/UI/` (`UnityKits.Debug.UI`) — UI Toolkit インゲームパネル（R3 非依存）
- `Unity/Runtime/R3/` (`UnityKits.Debug.R3`) — 任意アダプタ（`com.cysharp.r3` 導入時に `UNITYKITS_DEBUG_R3` で自動有効化）
- `Unity/Runtime/VContainer/` (`UnityKits.Debug.VContainer`) — 任意アダプタ（`jp.hadashikick.vcontainer` 導入時に `UNITYKITS_DEBUG_VCONTAINER` で自動有効化）

## 入れ方

UPM で入れる。バージョンは `0.5.0`（Unity `6000.6`）。

```json
"com.dreamingdog0529.debug": "https://github.com/dreamingdog0529/UnityKits.git?path=/Debug/Unity"
```

NuGetForUnity での依存パッケージ:

- `UnityKits.Debug`: `System.Text.Json` 8.0.5 以上
- `UnityKits.Debug.UI` / `UnityKits.Debug.Http.Unity`: `Microsoft.Extensions.Logging.Abstractions` 8.0.0 以上

## 使い方

### Fluent スコープでセクションとコントロールを登録する

```csharp
using UnityKits.Debug;

var hub = new DebugHub();
var speed = 5.0;
var godMode = false;

// 途中で重複などの例外が起きた場合は登録済み要素を自動でロールバックする
using var registration = hub.Scope()
    .AddSection("player", () => new { speed, godMode })
    .AddButton("player.reset", () => speed = 5.0, label: "Reset")
    .AddToggle("player.god", () => godMode, v => godMode = v, label: "God Mode")
    .AddSlider("player.speed", 0, 20, () => speed, v => speed = v, step: 0.5, label: "Speed")
    .Build();

// スナップショット取得・JSON 出力・型付き値設定
var json = hub.CaptureJson(indented: true);
var result = hub.SetValue("player.speed", 12.5);
```

### イベント購読と R3 任意アダプタ

コアは素の C# イベント（`Changed`, `SectionRegistered`, `SectionUnregistered`, `ControlRegistered`, `ControlUnregistered`, `ControlExecuted`, `SnapshotCaptured`）を公開する。R3 導入環境では `UnityKits.Debug.R3` の拡張メソッドで購読できる。

```csharp
using R3;
using UnityKits.Debug;

hub.ObserveControlExecuted()
    .Subscribe(exec => Console.WriteLine($"{exec.ControlId}: {exec.Result.Error}"))
    .AddTo(disposables);
```

### インゲーム UI パネル（`UnityKits.Debug.UI`）

```csharp
using UnityEngine;
using UnityKits.Debug.UI;

var model = new DebugPanelModel(hub, logger);
model.SetSectionFilter("player").SetControlFilter("speed");

var root = new GameObject("DebugPanel", typeof(DebugPanelView));
Object.DontDestroyOnLoad(root);

root.GetComponent<DebugPanelView>()
    .Initialize(model, options => options.WithSortingOrder(2001))
    .Show();
```

### HTTP リモート観測・操作（`UnityKits.Debug.Http` / `UnityKits.Debug.Http.Unity`）

```csharp
using UnityKits.Debug.Http.Unity;

using var httpHost = UnityDebugHttpHost.Start(
    hub,
    options => options.WithPort(58123).WithBearerToken("dev-token")
);
```

### VContainer 連携（`UnityKits.Debug.VContainer`）

```csharp
using UnityKits.Debug.VContainer;

builder.RegisterDebug(); // DebugSectionRegistry / DebugControlRegistry / DebugHub を Singleton 登録し builder を返す
```
