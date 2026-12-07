# Lifecycle

アプリのポーズ・フォーカス・低メモリ・終了状態を扱うパッケージ

## 概要

アプリケーションの状態を Pure C# へ渡す小さな橋渡し。ポーズ・フォーカス・低メモリ・終了は Unity のコールバックや静的イベントでしか受けられず、Pure C# のコードからは直接見えないため、その差をこのパッケージで吸収する。

中核は UnityEngine に依存しない Pure C# で、状態変化は標準の C# イベント、終了待機は `CancellationToken` / `Task` で提供する。Unity 側との接続は橋渡し層が担い、R3・VContainer・Debug 連携は `versionDefines` による任意アダプタに分けてある。起動順序の管理やアプリ全体のステートマシンは各アプリの責務であり、このパッケージには含めない。

## 入れ方

UPM で入れる。バージョンは `0.2.0`（Unity 6000.6 前提）。

```json
"com.dreamingdog0529.lifecycle": "https://github.com/dreamingdog0529/UnityKits.git?path=/Lifecycle/Unity"
```

中核のアセンブリ `UnityKits.Lifecycle` と橋渡し層の `UnityKits.Lifecycle.Unity` はそのまま使える。`UnityKits.Lifecycle.R3`、`UnityKits.Lifecycle.VContainer`、`UnityKits.Lifecycle.Debug` は対応パッケージが導入されている場合にのみ自動で有効になる。

スレッドセーフではない。Unity のメインスレッドから使う前提にしている。

## 主な型

名前空間は `UnityKits.Lifecycle`。

- `IAppLifecycle` — 状態の読み取りと通知の購読口。`IsPaused`、`IsFocused`、`IsQuitting`、`IsActive`、`QuittingToken`、各変化イベント（`IsPausedChanged`、`IsFocusedChanged`、`LowMemory`、`Quitting`）、および `WaitForQuitAsync` を持つ
- `AppLifecycle` — `IAppLifecycle` の実装兼テスト用ホスト（`IDisposable`）。`SetPaused`、`SetFocused`、`NotifyLowMemory`、`NotifyQuitting` で状態を動かし、チェーン可能に自身を返す。生成は Composition Root に限る

名前空間は `UnityKits.Lifecycle.Unity`。

- `UnityAppLifecycleBridge` — `Application.focusChanged`、`Application.lowMemory`、`Application.quitting`、および隠し GameObject 経由の `OnApplicationPause` を `AppLifecycle` へ中継する。`Dispose` で接続を外し、隠し GameObject を破棄する

名前空間は `UnityKits.Lifecycle.R3`。

- `AppLifecycleR3Extensions` — `ObserveIsPaused`、`ObserveIsFocused`、`ObserveLowMemory`、`ObserveQuitting`。購読中のみイベントへ接続し、Subject は常駐させない

名前空間は `UnityKits.Lifecycle.VContainer`。

- `LifecycleVContainerExtensions` — `RegisterLifecycle` で `AppLifecycle` と橋渡しを一括登録し、`LifecycleRegistrationBuilder.Configure(...)` で初期構成をチェーンできる

名前空間は `UnityKits.Lifecycle.Debug`。

- `LifecycleDebugExtensions` — `BindDebug` で `isPaused` / `isFocused` / `isQuitting` / `isActive` のスナップショット公開と、ポーズ・フォーカス切替および低メモリ・終了の擬似発火コントロールを `DebugHub` へ登録する

## 型の関係

```mermaid
classDiagram
    class IAppLifecycle {
        <<interface>>
        +IsPaused bool
        +IsFocused bool
        +IsQuitting bool
        +IsActive bool
        +QuittingToken CancellationToken
        +IsPausedChanged event
        +IsFocusedChanged event
        +LowMemory event
        +Quitting event
        +WaitForQuitAsync(ct) Task
    }
    class AppLifecycle {
        +SetPaused(isPaused) AppLifecycle
        +SetFocused(isFocused) AppLifecycle
        +NotifyLowMemory() AppLifecycle
        +NotifyQuitting() AppLifecycle
        +Dispose()
    }
    class UnityAppLifecycleBridge {
        +Dispose()
    }
    class AppLifecycleR3Extensions {
        <<static>>
        +ObserveIsPaused(lifecycle, replayCurrent) Observable~bool~
        +ObserveIsFocused(lifecycle, replayCurrent) Observable~bool~
        +ObserveLowMemory(lifecycle) Observable~Unit~
        +ObserveQuitting(lifecycle, replayCurrent) Observable~Unit~
    }
    class LifecycleVContainerExtensions {
        <<static>>
        +RegisterLifecycle(builder) LifecycleRegistrationBuilder
    }
    class LifecycleDebugExtensions {
        <<static>>
        +BindDebug(lifecycle, hub, sectionName, controlPrefix) IDisposable
    }
    IAppLifecycle <|.. AppLifecycle
    UnityAppLifecycleBridge --> AppLifecycle : relays
    AppLifecycleR3Extensions ..> IAppLifecycle : extends
    LifecycleVContainerExtensions ..> UnityAppLifecycleBridge : registers
    LifecycleDebugExtensions ..> IAppLifecycle : binds
```

## 使い方

### Pure C# で状態を購読・待機する

```csharp
// 状態の保持役を用意し、業務コードへは IAppLifecycle として渡す
using var lifecycle = new AppLifecycle();

// 変化したときだけ通知が来る
lifecycle.IsPausedChanged += isPaused => audio.PauseAll(isPaused);
lifecycle.LowMemory += () => cache.Trim();
lifecycle.Quitting += () => save.Flush();

// テスト等では Fluent に状態を組み立てられる
lifecycle.SetPaused(true).SetFocused(false).NotifyLowMemory();

// 終了連動のキャンセルトークン・非同期待機
var ct = lifecycle.QuittingToken;
await lifecycle.WaitForQuitAsync(cancellationToken);
```

### Unity と接続する

```csharp
// 生成時に現在のフォーカスで同期し、以降の変化を中継する
using var bridge = new UnityAppLifecycleBridge(lifecycle);
```

### VContainer で登録する

```csharp
// AppLifecycle と橋渡しを Singleton で登録し、構築時に橋渡しが起動する
builder.RegisterLifecycle()
    .Configure(lifecycle => lifecycle.LowMemory += () => Resources.UnloadUnusedAssets());
```

### R3 で購読する

```csharp
// 購読開始時に現在値がまず流れ、以降は変化のたびに流れる
lifecycle
    .ObserveIsPaused()
    .Subscribe(isPaused => time.SetGloballyPaused(isPaused))
    .AddTo(this);

// 低メモリ通知は瞬間イベントとして都度流れる
lifecycle
    .ObserveLowMemory()
    .Subscribe(_ => cache.Trim())
    .AddTo(this);

// 終了は1回だけ流れ、ストリームが完了する
lifecycle
    .ObserveQuitting()
    .Subscribe(_ => save.Flush())
    .AddTo(this);
```

### Debug と連携する

```csharp
using var debugBinding = lifecycle.BindDebug(debugHub);
```

## 振る舞い

- 初期状態は、ポーズしていない・フォーカスがある・終了していない（`IsActive == true`）。生成時に引数で変えられる
- `SetPaused` と `SetFocused` は、現在の値と同じ値を渡しても通知しない
- `NotifyLowMemory` は終了前のみ都度通知する
- `NotifyQuitting` は初回だけ通知し、`QuittingToken` をキャンセルして `WaitForQuitAsync` を完了させる。2回目以降は何もしない
- 定常状態での状態更新・イベント通知、および終了済みの `WaitForQuitAsync` / `QuittingToken` 参照ではヒープ確保が発生しない
- `ObserveIsPaused` と `ObserveIsFocused` は、既定では購読開始時に現在値を流す。`replayCurrent: false` で変化のみにできる
- `ObserveLowMemory` は瞬間イベントのため初期値は流さない
- `ObserveQuitting` は、終了時に1回流れて完了する。既に終了している場合は、購読開始時に現在値として流れて完了する
- 橋渡しを `Dispose` すると、それ以降の Unity 側の変化は `AppLifecycle` へ届かなくなる
