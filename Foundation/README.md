# UnityKits.Foundation

汎用プリミティブと階層時間管理を提供する最下層パッケージ。

## 概要

特定ドメインに属さない小さな部品だけを置き、他の自作パッケージには一切依存しない。ソースの正本は UPM パッケージの `Runtime` に置き、.NET プロジェクトからリンク参照して Unity と .NET の双方で同一コードを共有する。

構成は 2 つのランタイムアセンブリと 1 つのソースジェネレータ DLL から成る。バージョンは UPM・NuGet とも `0.2.0`。

- `UnityKits.Foundation` — 外部依存ゼロの純粋 .NET プリミティブ層。`CompositeProgress` と `ReusableCancellationTokenSource` を提供する
- `UnityKits.Foundation.Time` — R3 のみに依存する階層時間管理層。`Time<TChannels>`、`TimeChannel`、`TimeChannelsAttribute` を提供する
- `UnityKits.Foundation.Time.SourceGenerator` — `[TimeChannels]` を処理する Roslyn 増分ソースジェネレータ。UPM パッケージの `Analyzers/` および `UnityKits.Foundation.Time` NuGet パッケージへ同梱される

## 入れ方

Unity 側は UPM で入れる。外部依存は R3 のみ。

```json
"com.dreamingdog0529.foundation": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/UnityKits.Foundation"
```

.NET 側は NuGet で入れる。

```bash
dotnet add package UnityKits.Foundation
dotnet add package UnityKits.Foundation.Time
```

## 公開型

全体で 5 型のみを公開する。

### UnityKits.Foundation

- `UnityKits.Foundation.Progress.CompositeProgress` — 複数の子進捗を重み付き平均で 1 つの `IProgress<float>` へ合成する
- `UnityKits.Foundation.Threading.ReusableCancellationTokenSource` — キャンセル後に世代を差し替えて再利用できる `CancellationTokenSource` ラッパー

### UnityKits.Foundation.Time

- `UnityKits.Foundation.Time.Time<TChannels>` — チャネル定義を束ねる時間管理ファサード
- `UnityKits.Foundation.Time.TimeChannel` — 倍率、停止状態、フレーム経過時間を保持するチャネル
- `UnityKits.Foundation.Time.TimeChannelsAttribute` — ソースジェネレータへ階層チャネル定義の補完を指示する属性

## 使い方

### CompositeProgress

`CreateChild` で子進捗を作成し、各子の報告を重み付き平均で合成する。子からの報告値は `[0, 1]` にクランプされ、`CurrentValue` で最新の合成値を参照できる。

```csharp
using UnityKits.Foundation.Progress;

var composite = new CompositeProgress(target);
var assets = composite.CreateChild(3f);
var scene = composite.CreateChild(1f);

assets.Report(0.5f);
scene.Report(1f);
```

### ReusableCancellationTokenSource

`CancelAndReset` は現行世代のキャンセルと新世代への差し替えを原子的に行い、旧世代の `CancellationTokenSource` を即座に破棄して新しい `CancellationToken` を返す。`Reset` はキャンセル済みのときだけ新世代へ差し替える。

```csharp
using UnityKits.Foundation.Threading;

using var cts = new ReusableCancellationTokenSource();
var token = cts.Token;

var nextToken = cts.CancelAndReset();
```

### Time

`UnityEngine.Time.timeScale` には触れず、ホストから毎フレーム `Tick(unscaledDeltaTime)` を呼んで駆動する。親の倍率と停止状態は子孫へ変更時のみトップダウンに伝播し、`Tick` と `StepFrame` はフラット配列の線形走査で 0 アロケーション実行する。

#### 手書き経路

フラット構成ではサブクラス不要で `TimeChannel` プロパティを並べるだけでよい。階層構成では子を持つ中間ノードだけ `TimeChannel` を継承する。

```csharp
using UnityKits.Foundation.Time;

public sealed class TimeChannels
{
    public GameplayGroup Gameplay { get; } = new();
    public TimeChannel Ui { get; } = new();

    public sealed class GameplayGroup : TimeChannel
    {
        public TimeChannel Hud { get; } = new();
    }
}

using var time = new Time<TimeChannels>();
time.Channels.Gameplay.SetScale(0.5f);
time.Tick(0.016f);
var hudDelta = time.Channels.Gameplay.Hud.DeltaTime;
```

#### ソース生成経路

`[TimeChannels]` を付けた `partial` クラスの中に `Channel` 接尾辞の入れ子 `partial` クラスを書くと、`: TimeChannel` 継承と接尾辞を除いたプロパティが自動生成される。規約違反は診断 `TC0001`–`TC0004` でエラーになる。

```csharp
using UnityKits.Foundation.Time;

[TimeChannels]
public partial class GameTimeChannels
{
    public partial class GameplayChannel
    {
        public partial class HudChannel { }
    }

    public partial class CutsceneChannel { }
}
```

#### 全体操作と検索

- `PauseAll` / `ResumeAll` — 全チャネルの停止と再開を切り替え、`IsGloballyPaused` で状態を公開する
- `StepFrame` — ポーズ状態を無視し、倍率の積だけを適用して 1 フレーム進める
- `TryGetChannel` — ドット区切りの完全パスでチャネルを取得する
- `AllChannels` — トポロジカル順の全チャネル一覧を読み取り専用リストで返す

## テスト

純粋 C# の単体テスト正本は .NET ソリューション側に一本化している。Unity 側には同梱ソースジェネレータ DLL とランタイム疎通を確認する最小スモークテストのみを置く。

```bash
DOTNET_ROLL_FORWARD=LatestMajor dotnet test Foundation/Foundation.slnx
```
