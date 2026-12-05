# Lifecycle

アプリのポーズ・フォーカス・終了状態を扱うパッケージ

## 概要

アプリケーションの状態を Pure C# へ渡す橋渡しの置き場所。ポーズやフォーカスは Unity のコールバックや静的イベントでしか受けられず、Pure C# のコードからは直接見えないため、その差をこのパッケージで吸収する。

中核は UnityEngine に依存しない Pure C# で、状態は標準の C# イベントで通知する。Unity 側との接続は橋渡し層が担い、R3 での購読と VContainer への登録は任意アダプタに分けてある。起動順序の管理は各アプリの責務であり、このパッケージには含めない。

## 入れ方

UPM で入れる。バージョンは `0.1.0`。

```json
"com.dreamingdog0529.lifecycle": "https://github.com/dreamingdog0529/UnityKits.git?path=/Lifecycle/Unity"
```

中核のアセンブリ `UnityKits.Lifecycle` と橋渡し層の `UnityKits.Lifecycle.Unity` はそのまま使える。`UnityKits.Lifecycle.R3` は R3 がある場合にだけ有効になり、`UnityKits.Lifecycle.VContainer` は VContainer がある場合にだけ有効になる。

スレッドセーフではない。Unity のメインスレッドから使う前提にしている。

## 主な型

名前空間は `UnityKits.Lifecycle`。

- `IAppLifecycle` — 状態の読み取りと通知の購読口。`IsPaused`、`IsFocused`、`IsQuitting` と、変化を伝えるイベントを持つ
- `AppLifecycle` — `IAppLifecycle` の実装兼テスト用ホスト。`SetPaused`、`SetFocused`、`NotifyQuitting` で状態を動かす。生成は Composition Root に限る

名前空間は `UnityKits.Lifecycle.Unity`。

- `UnityAppLifecycleBridge` — `Application` のフォーカス変化と終了、隠し GameObject 経由のポーズ変化を `AppLifecycle` へ中継する。`Dispose` で接続を外し、隠し GameObject を破棄する

名前空間は `UnityKits.Lifecycle.R3`。

- `AppLifecycleR3Extensions` — `ObserveIsPaused`、`ObserveIsFocused`、`ObserveQuitting`。購読中のみイベントへ接続し、Subject は常駐させない

名前空間は `UnityKits.Lifecycle.VContainer`。

- `LifecycleVContainerExtensions` — `RegisterLifecycle` で `AppLifecycle` と橋渡しを一括登録する

アダプタの名前空間は、Time の R3 アダプタが親名前空間に置かれているのとは異なり、製品名の下に分かれている。使う側では `using UnityKits.Lifecycle.R3;` と `using UnityKits.Lifecycle.VContainer;` が要る。

## 型の関係

```mermaid
classDiagram
    class IAppLifecycle {
        <<interface>>
        +IsPaused bool
        +IsFocused bool
        +IsQuitting bool
        +IsPausedChanged event
        +IsFocusedChanged event
        +Quitting event
    }
    class AppLifecycle {
        +SetPaused(isPaused)
        +SetFocused(isFocused)
        +NotifyQuitting()
    }
    class UnityAppLifecycleBridge {
        +Dispose()
    }
    class AppLifecycleR3Extensions {
        <<static>>
        +ObserveIsPaused(lifecycle) Observable~bool~
        +ObserveIsFocused(lifecycle) Observable~bool~
        +ObserveQuitting(lifecycle) Observable~Unit~
    }
    class LifecycleVContainerExtensions {
        <<static>>
        +RegisterLifecycle(builder)
    }
    IAppLifecycle <|.. AppLifecycle
    UnityAppLifecycleBridge --> AppLifecycle : relays
    AppLifecycleR3Extensions ..> IAppLifecycle : extends
    LifecycleVContainerExtensions ..> UnityAppLifecycleBridge : registers
```

## 使い方

### Pure C# で状態を購読する

```csharp
// 状態の保持役を用意し、業務コードへは IAppLifecycle として渡す
var lifecycle = new AppLifecycle();

// 変化したときだけ通知が来る
lifecycle.IsPausedChanged += isPaused => audio.PauseAll(isPaused);
lifecycle.Quitting += () => save.Flush();
```

### Unity と接続する

```csharp
// 生成時に現在のフォーカスで同期し、以降の変化を中継する
var bridge = new UnityAppLifecycleBridge(lifecycle);

// 使い終わったら接続を外し、隠し GameObject を破棄する
bridge.Dispose();
```

### VContainer で登録する

```csharp
// AppLifecycle と橋渡しを Singleton で登録し、構築時に橋渡しが起動する
builder.RegisterLifecycle();
```

### R3 で購読する

```csharp
// 購読開始時に現在値がまず流れ、以降は変化のたびに流れる
lifecycle
    .ObserveIsPaused()
    .Subscribe(isPaused => time.PauseAll(isPaused))
    .AddTo(this);

// 終了は1回だけ流れ、ストリームが完了する
lifecycle
    .ObserveQuitting()
    .Subscribe(_ => save.Flush())
    .AddTo(this);
```

## 振る舞い

- 初期状態は、ポーズしていない・フォーカスがある・終了していない。生成時に引数で変えられる
- `SetPaused` と `SetFocused` は、現在の値と同じ値を渡しても通知しない
- `NotifyQuitting` は初回だけ通知し、2回目以降は何もしない
- 状態の更新と通知ではヒープ確保が発生しない
- `ObserveIsPaused` と `ObserveIsFocused` は、既定では購読開始時に現在値を流す。`replayCurrent: false` で変化のみにできる
- `ObserveQuitting` は、終了時に1回流れて完了する。既に終了している場合は、購読開始時に現在値として流れて完了する
- 橋渡しを `Dispose` すると、それ以降の Unity 側の変化は `AppLifecycle` へ届かなくなる
