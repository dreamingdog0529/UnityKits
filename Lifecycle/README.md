# Lifecycle

アプリのポーズ・フォーカス・低メモリ・終了状態を扱うパッケージ

## 概要

アプリケーションのライフサイクル状態（ポーズ・フォーカス・低メモリ・終了）をシンプルなイベントと `CancellationToken` / `Task` で扱うための Unity パッケージ。

中核と Unity 橋渡し（`UnityAppLifecycleBridge`）は単一アセンブリ `UnityKits.Lifecycle` に統合されている。R3・VContainer・Debug 連携は `versionDefines` による任意アダプタに分けてある。起動順序の管理やアプリ全体のステートマシンは各アプリの責務であり、このパッケージには含めない。

## 入れ方

UPM で入れる。バージョンは `0.2.0`（Unity 6000.6 前提）。

```json
"com.dreamingdog0529.lifecycle": "https://github.com/dreamingdog0529/UnityKits.git?path=/Lifecycle/Unity"
```

中核アセンブリ `UnityKits.Lifecycle` はそのまま使える。`UnityKits.Lifecycle.R3`、`UnityKits.Lifecycle.VContainer`、`UnityKits.Lifecycle.Debug` は対応パッケージが導入されている場合にのみ自動で有効になる。

スレッドセーフではない。Unity のメインスレッドから使う前提にしている。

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
// AppLifecycle と橋渡しを Singleton で登録し、構築時に橋渡しが起動する
builder.RegisterLifecycle(lifecycle => lifecycle.LowMemory += () => Resources.UnloadUnusedAssets());
```

### R3 で購読する

```csharp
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
