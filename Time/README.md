# UnityKits.Time

外部依存ゼロ・リフレクションゼロの階層時間管理パッケージ。

## 概要

ゲームプレイや UI、カットシーンなどの時間軸を階層チャネルとして定義し、親チャネルの倍率と停止状態を子孫へ変更時のみトップダウンに伝播する。`UnityEngine.Time.timeScale` には一切触れず、ホスト側から `Tick` または `StepFrame` を呼んで進行させる。

ソースの正本は `Time/Unity/Runtime` に置き、.NET 側プロジェクトからリンク参照して Unity と .NET の双方で同一コードを共有する。バージョンは UPM・NuGet とも `0.1.0`。

## 構成

- `UnityKits.Time` — エンジン非依存・外部依存ゼロのコア層。`Time<TChannels>`、`TimeChannel`、`TimeChannelsAttribute`、`ITimeChannelSet` を公開する
- `UnityKits.Time.Unity` — Unity `PlayerLoop` の `Update` 先頭へ差し込む `TimeUnityExtensions` を提供する
- `UnityKits.Time.R3` — R3 購読向けの `TimeR3Extensions` を提供する。Unity では `com.cysharp.r3` 導入時に自動有効化され、.NET では独立 NuGet パッケージとして配布する
- `UnityKits.Time.VContainer` — VContainer 登録向けの `TimeVContainerExtensions` を提供する。Unity では `jp.hadashikick.vcontainer` 導入時に自動有効化される
- `UnityKits.Time.SourceGenerator` — `[TimeChannels]` を処理する Roslyn 増分ソースジェネレータ。UPM の `Analyzers` と `UnityKits.Time` NuGet パッケージへ同梱される

## 型の関係

```mermaid
classDiagram
    class Time~TChannels~ {
        +Channels TChannels
        +Tick(deltaTime)
        +PauseAll()
        +ResumeAll()
    }
    class ITimeChannelSet
    class TimeChannel {
        +Parent TimeChannel
        +Children IReadOnlyList~TimeChannel~
        +Scale float
        +DeltaTime float
        +Pause()
        +Resume()
    }
    class TimeChannelsAttribute
    class GeneratedChannels["生成されたチャネル階層"]
    class TimeUnityExtensions
    class TimeR3Extensions
    class TimeVContainerExtensions
    Time~TChannels~ --> ITimeChannelSet : Channels の型条件
    GeneratedChannels --|> TimeChannel : 各チャネルが継承
    TimeChannelsAttribute ..> GeneratedChannels : ソースジェネレータが生成
    TimeChannel --> TimeChannel : 親子
    TimeUnityExtensions ..> Time~TChannels~ : PlayerLoop 接続
    TimeR3Extensions ..> TimeChannel : 購読
    TimeVContainerExtensions ..> Time~TChannels~ : 登録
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

### 基本操作

```csharp
// 階層全体の実体は1つ作り、ホスト側が保持して使い回す
var time = new Time<GameTimeChannels>();

// 親の倍率は子孫へ伝わるため、この指定は Hud と World にも効く
time.Channels.Gameplay.Scale = 0.5f;

// 実効倍率の変化はイベントでも受け取れる
time.Channels.Gameplay.Hud.EffectiveScaleChanged += scale => { };

// 進行はホスト側が駆動する。UnityEngine.Time.timeScale には触れない
time.Tick(1f / 60f);

// DeltaTime は実効倍率を反映した、そのチャネル専用の経過時間
var hudDelta = time.Channels.Gameplay.Hud.DeltaTime;
```

- `Pause` / `Resume` / `IsPaused` — 個別チャネルの停止と再開を切り替える
- `PauseAll` / `ResumeAll` / `IsGloballyPaused` — 全チャネルの停止と再開を切り替える
- `StepFrame` — ポーズおよび全体ポーズを無視し、倍率の積だけを適用して 1 フレーム進める
- `TryGetChannel` — ドット区切りの完全パスで大文字小文字を無視してチャネルを検索する
- `AllChannels` — トポロジカル順の不変一覧を返す

### Unity・R3・VContainer 連携

- `time.AttachToPlayerLoop(maxDeltaTime)` — `UnityKits.Time.Unity` 経由で `PlayerLoop` の `Update` 先頭へ差し込み、戻り値の `IDisposable` で解除する
- `channel.ObserveEffectiveScale()` — `UnityKits.Time.R3` 経由で現在値リプレイ付きの `Observable<T>` として購読する
- `builder.RegisterTime<GameTimeChannels>(maxDeltaTime)` — `UnityKits.Time.VContainer` 経由で `Time<TChannels>`、`TChannels`、および `ITickable` を一括登録する

## テストとベンチマーク

```bash
dotnet test Time/Time.slnx
dotnet run -c Release --project Time/benchmarks/UnityKits.Time.Benchmarks/UnityKits.Time.Benchmarks.csproj -- --filter "*"
```
