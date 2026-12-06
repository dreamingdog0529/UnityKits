# UnityKits.Time

外部依存ゼロ・リフレクションゼロの階層時間管理パッケージ。

## 概要

ゲームプレイや UI、カットシーンなどの時間軸を階層チャネルとして定義し、親チャネルの倍率と停止状態を子孫へ変更時のみトップダウンに伝播する。`UnityEngine.Time.timeScale` には一切触れず、ホスト側から `Tick` または `StepFrame` を呼んで進行させる。

ソースの正本は `Time/Unity/Runtime` に置き、.NET 側プロジェクトからリンク参照して Unity と .NET の双方で同一コードを共有する。バージョンは UPM・NuGet とも `0.2.0`。前提 Unity バージョンは `6000.6`。

## 構成

- `UnityKits.Time` — エンジン非依存・外部依存ゼロのコア層。`Time<TChannels>`、`TimeChannel`、`TimeChannelsAttribute`、`ITimeChannelSet` を公開する
- `UnityKits.Time.Unity` — Unity `PlayerLoop` の `Update` 先頭へ差し込む `TimeUnityExtensions` を提供する
- `UnityKits.Time.R3` — R3 購読向けの `TimeR3Extensions` を提供する。Unity では `com.cysharp.r3` 導入時に自動有効化され、.NET では独立 NuGet パッケージとして配布する
- `UnityKits.Time.VContainer` — VContainer 登録向けの Fluent ビルダー `TimeVContainerExtensions` / `TimeRegistrationBuilder<TChannels>` を提供する。Unity では `jp.hadashikick.vcontainer` 導入時に自動有効化される
- `UnityKits.Time.Debug` — `DebugHub` へスナップショットと制御コントロール（`pauseAll` / `resumeAll` / `stepFrame` / `resetAll` / 各チャネルの `paused`・`scale`）を登録する `TimeDebugExtensions` を提供する。Unity では `com.dreamingdog0529.debug` 導入時に自動有効化される
- `UnityKits.Time.SourceGenerator` — `[TimeChannels]` を処理する Roslyn 増分ソースジェネレータ。UPM の `Analyzers` と `UnityKits.Time` NuGet パッケージへ同梱される

## 型の関係

```mermaid
classDiagram
    class Time~TChannels~ {
        +Channels TChannels
        +Tick(deltaTime)
        +StepFrame(deltaTime)
        +PauseAll() Time~TChannels~
        +ResumeAll() Time~TChannels~
        +PauseAllScope() IDisposable
        +ResetAll() Time~TChannels~
    }
    class ITimeChannelSet
    class TimeChannel {
        +Parent TimeChannel
        +Children IReadOnlyList~TimeChannel~
        +Scale float
        +EffectiveScale float
        +DeltaTime float
        +ElapsedTime double
        +Elapsed TimeSpan
        +SetScale(scale) TimeChannel
        +Pause() TimeChannel
        +Resume() TimeChannel
        +PauseScope() IDisposable
        +ScaleScope(multiplier) IDisposable
        +DelayAsync(seconds, ct) Task
    }
    class TimeChannelsAttribute
    class GeneratedChannels["生成されたチャネル階層"]
    class TimeUnityExtensions
    class TimeR3Extensions
    class TimeVContainerExtensions
    class TimeDebugExtensions
    Time~TChannels~ --> ITimeChannelSet : Channels の型条件
    GeneratedChannels --|> TimeChannel : 各チャネルが継承
    TimeChannelsAttribute ..> GeneratedChannels : ソースジェネレータが生成
    TimeChannel --> TimeChannel : 親子
    TimeUnityExtensions ..> Time~TChannels~ : PlayerLoop 接続
    TimeR3Extensions ..> TimeChannel : 購読
    TimeVContainerExtensions ..> Time~TChannels~ : 登録
    TimeDebugExtensions ..> Time~TChannels~ : デバッグ連携
```

`Time<TChannels>` がチャネル階層のルートを所有し、各チャネルは `TimeChannel` を継承する。階層の定義は `[TimeChannels]` とソースジェネレータが担う。

## 入れ方

Unity 側は UPM で入れる。必須の外部依存はない。

```json
"com.dreamingdog0529.time": "https://github.com/dreamingdog0529/UnityKits.git?path=/Time/Unity"
```

.NET 側は NuGet で入れる。

```bash
dotnet add package UnityKits.Time
dotnet add package UnityKits.Time.R3
```

## 使い方

### チャネル階層の定義

`[TimeChannels]` を付けた `partial` クラスの中に `Channel` 接尾辞の入れ子 `partial` クラスを書くと、継承・親子配線・コンパイル時パスリテラル・`ITimeChannelSet` 実装までが自動生成される。規約違反は診断 `TC0001`–`TC0007` で報告される。

```csharp
using UnityKits.Time;

namespace MyGame;

// 階層の形はこの定義だけに書き、継承や親子配線はソースジェネレータへ任せる
[TimeChannels]
public sealed partial class GameTimeChannels
{
    // 入れ子にしたクラスが、そのまま子チャネルになる
    public sealed partial class GameplayChannel
    {
        public sealed partial class HudChannel { }
        public sealed partial class WorldChannel { }
    }

    public sealed partial class CutsceneChannel { }
}
```

### 基本操作と Fluent API

```csharp
// 階層全体の実体は1つ作り、ホスト側が保持して使い回す
var time = new Time<GameTimeChannels>();

// 設定系は自身を返す Fluent API でチェーン可能
time.Channels.Gameplay.SetScale(0.5f).Pause();
time.Channels.Gameplay.Resume();

// 実効倍率の変化は C# イベントで受け取れる
time.Channels.Gameplay.Hud.EffectiveScaleChanged += scale => { };

// 進行はホスト側が駆動する。UnityEngine.Time.timeScale には触れない
time.Tick(1f / 60f);

// DeltaTime / ElapsedTime / Elapsed はホットパスでゼロ割り当て読み取り
var hudDelta = time.Channels.Gameplay.Hud.DeltaTime;
```

### スコープ制御とチャネル時間準拠の非同期待機

```csharp
// 参照カウント付きのポーズスコープ（複数箇所が重なっても競合しない）
using (time.Channels.Gameplay.PauseScope())
{
    // ポーズ中
}

// 乗算スタック型の倍率スコープ（ヒットストップ等、0 倍からの復帰でも誤差なし）
using (time.Channels.Gameplay.ScaleScope(0.2f))
{
    // スロー演出中
}

// チャネルの倍率・ポーズに従う Pure C# Task 待機（UniTask 非依存）
await time.Channels.Gameplay.DelayAsync(1.5f, cancellationToken);
```

- `SetScale` / `Pause` / `Resume` / `SetPaused` / `Reset` / `ResetElapsed` — `TimeChannel` を返す Fluent 設定 API
- `PauseAll` / `ResumeAll` / `SetGloballyPaused` / `ResetAll` — `Time<TChannels>` を返す Fluent 全体制御 API
- `PauseScope` / `ScaleScope` / `PauseAllScope` — `IDisposable` 返却のスコープ制御（`using`・R3 `AddTo` 連携）
- `DelayAsync(float / TimeSpan, CancellationToken)` — チャネル経過時間に連動する非同期待機（待機なし時の `Tick` は 0 割り当て）
- `StepFrame` — ポーズおよび全体ポーズを無視し、倍率の積だけを適用して 1 フレーム進める
- `TryGetChannel` — ドット区切りの完全パスで大文字小文字を無視してチャネルを検索する
- `AllChannels` — トポロジカル順の不変一覧を返す

### Unity・R3・VContainer・Debug 連携

- `time.AttachToPlayerLoop(maxDeltaTime)` — `UnityKits.Time.Unity` 経由で `PlayerLoop` の `Update` 先頭へ差し込み、戻り値の `IDisposable` で解除する
- `channel.ObserveEffectiveScale()` — `UnityKits.Time.R3` 経由で現在値リプレイ付きの `Observable<T>` として購読する
- `builder.RegisterTime<GameTimeChannels>().WithMaxDeltaTime(0.1f).Configure(t => ...)` — `UnityKits.Time.VContainer` 経由で `Time<TChannels>`、`TChannels`、および `ITickable` を Fluent に一括登録する
- `time.BindDebug(hub)` — `UnityKits.Time.Debug` 経由でライブスナップショットと制御コントロールを登録する

## テストとベンチマーク

```bash
dotnet test Time/Time.slnx
dotnet run -c Release --project Time/benchmarks/UnityKits.Time.Benchmarks/UnityKits.Time.Benchmarks.csproj -- --filter "*"
```
