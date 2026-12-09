# Lifecycle

アプリのポーズ・フォーカス・低メモリ・終了状態を扱うパッケージ

## 概要

アプリケーションのライフサイクル状態（ポーズ・フォーカス・低メモリ・終了）をシンプルなイベントと `CancellationToken` / `Task` で扱うための Unity パッケージ。

中核と Unity 橋渡し（`UnityAppLifecycleBridge`）は単一アセンブリ `UnityKits.Lifecycle` に統合されている。R3・VContainer・Debug 連携は `versionDefines` による任意アダプタに分けてある。起動順序の管理やアプリ全体のステートマシンは各アプリの責務であり、このパッケージには含めない。

## 入れ方

UPM で入れる。バージョンは `0.2.0`（Unity 6000.6 前提）。

```json
"com.dreamingdog0529.lifecycle": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Lifecycle/Unity"
```

中核アセンブリ `UnityKits.Lifecycle` はそのまま使える。`UnityKits.Lifecycle.R3`、`UnityKits.Lifecycle.VContainer`、`UnityKits.Lifecycle.Debug` は対応パッケージが導入されている場合にのみ自動で有効になる。

### UPM と NuGet の違い

- **UPM パッケージ**: `UnityKits.Lifecycle`（Pure C# 中核 + `UnityAppLifecycleBridge`）および任意アダプタ（`UnityKits.Lifecycle.R3` / `UnityKits.Lifecycle.VContainer` / `UnityKits.Lifecycle.Debug`）を含む
- **NuGet パッケージ**: Pure C# の中核 `UnityKits.Lifecycle`（`IAppLifecycle` / `AppLifecycle`）と `UnityKits.Lifecycle.R3` のみを提供する。`UnityAppLifecycleBridge`・VContainer・Debug アダプタは含まない

## 主な型

名前空間は `UnityKits.Lifecycle`。

- `IAppLifecycle` — 状態の読み取りと通知の購読口。`IsPaused`、`IsFocused`、`IsQuitting`、`IsActive`、`QuittingToken`、各変化イベント（`IsPausedChanged`、`IsFocusedChanged`、`LowMemory`、`Quitting`）、および `WaitForQuitAsync` を持つ
- `AppLifecycle` — `IAppLifecycle` の実装兼テスト用ホスト（`IDisposable`）。`SetPaused`、`SetFocused`、`NotifyLowMemory`、`NotifyQuitting` で状態を動かす。生成は Composition Root に限る
- `UnityAppLifecycleBridge` — `Application.focusChanged`、`Application.lowMemory`、`Application.quitting`、および隠し GameObject 経由の `OnApplicationPause` を `AppLifecycle` へ中継する。`Dispose` で接続を外し、隠し GameObject を破棄する

名前空間は `UnityKits.Lifecycle.R3`。

- `AppLifecycleR3Extensions` — `ObserveIsPaused`、`ObserveIsFocused`、`ObserveLowMemory`、`ObserveQuitting`。購読中のみイベントへ接続し、Subject は常駐させない

名前空間は `UnityKits.Lifecycle.VContainer`。

- `LifecycleVContainerExtensions` — `RegisterLifecycle(Action<AppLifecycle>? configure = null)` で `AppLifecycle` と `UnityAppLifecycleBridge` を一括登録する

名前空間は `UnityKits.Lifecycle.Debug`。

- `LifecycleDebugExtensions` — `BindDebug` で `isPaused` / `isFocused` / `isQuitting` / `isActive` のスナップショット公開と、ポーズ・フォーカス切替および低メモリ・終了の擬似発火コントロールを `DebugHub` へ登録する

## 使い方

### 状態を購読・待機する

```csharp
using UnityKits.Lifecycle;

using var lifecycle = new AppLifecycle();
using var bridge = new UnityAppLifecycleBridge(lifecycle);

// 変化したときだけ通知が来る
lifecycle.IsPausedChanged += isPaused => audio.PauseAll(isPaused);
lifecycle.LowMemory += () => cache.Trim();
lifecycle.Quitting += () => save.Flush();

// 終了連動のキャンセルトークン・非同期待機
var ct = lifecycle.QuittingToken;
await lifecycle.WaitForQuitAsync(cancellationToken);
```

### VContainer で登録する

```csharp
using UnityEngine;
using UnityKits.Lifecycle.VContainer;
using VContainer;

// AppLifecycle と橋渡しを Singleton で登録し、構築時に橋渡しが起動する
builder.RegisterLifecycle(lifecycle => lifecycle.LowMemory += () => Resources.UnloadUnusedAssets());
```

### R3 で購読する

```csharp
using R3;
using UnityKits.Lifecycle.R3;

lifecycle
    .ObserveIsPaused()
    .Subscribe(isPaused => time.SetGloballyPaused(isPaused))
    .AddTo(this);

lifecycle
    .ObserveLowMemory()
    .Subscribe(_ => cache.Trim())
    .AddTo(this);

lifecycle
    .ObserveQuitting()
    .Subscribe(_ => save.Flush())
    .AddTo(this);
```

### Debug と連携する

```csharp
using UnityKits.Lifecycle.Debug;

using var debugBinding = lifecycle.BindDebug(debugHub);
```

## 振る舞い

- 初期状態は、ポーズしていない・フォーカスがある・終了していない（`IsActive == true`）。生成時に引数で変えられる
- `AppLifecycle` の状態読み取り・更新および遅延初期化は内部ロックで保護されている（Unity 側イベントの受け渡しはメインスレッド前提）
- `SetPaused` と `SetFocused` は、現在の値と同じ値を渡しても通知しない。イベント購読者からの再入呼び出しがあっても最新状態へ追従して通知する
- `NotifyLowMemory` は終了前のみ都度通知する
- `NotifyQuitting` は初回だけ通知し、`WaitForQuitAsync` の完了、`QuittingToken` のキャンセル、`Quitting` イベントの順に送出して終了関連ハンドラの参照を解放する。2回目以降は何もしない
- `Dispose()` 後の契約:
  - `SetPaused` / `SetFocused` / `NotifyLowMemory` / `NotifyQuitting` は何もしない
  - `QuittingToken` および `WaitForQuitAsync` は、既に終了済み（`IsQuitting == true`）ならキャンセル済みトークン／完了済みタスクを返し、未終了のまま破棄された場合は `ObjectDisposedException` を送出する
  - 未終了状態で待機中だった `WaitForQuitAsync` タスクは `Dispose()` 時にキャンセルされ、内部イベントハンドラへの参照もすべて解放される
- 定常状態での状態更新・イベント通知、および終了済みの `WaitForQuitAsync` / `QuittingToken` 参照ではヒープ確保が発生しない
- `ObserveIsPaused` と `ObserveIsFocused` は、既定では購読開始時に現在値を流す。`replayCurrent: false` で変化のみにできる
- `ObserveLowMemory` は瞬間イベントのため初期値は流さない
- `ObserveQuitting(bool replayCurrent = true)` は、終了時に1回流れて完了する。既に終了している場合は、`replayCurrent: true` なら現在値として1回流れて完了し、`replayCurrent: false` なら値を流さず即座に完了する
- `UnityAppLifecycleBridge` は構築時に `Application.isFocused` の値で `AppLifecycle.SetFocused` を同期する。構築前から `IsFocusedChanged` を購読している場合（`RegisterLifecycle` の `configure` など）、初期値と異なれば構築タイミングで通知が飛ぶ。橋渡しを `Dispose` すると、それ以降の Unity 側の変化は `AppLifecycle` へ届かなくなる
- `BindDebug` は `IAppLifecycle` に対してスナップショット（`isPaused` / `isFocused` / `isQuitting` / `isActive`）を登録し、実体が `AppLifecycle` の場合にのみポーズ・フォーカス切替および低メモリ・終了の操作コントロールを追加登録する。返却される `IDisposable` の破棄で登録を解除する
