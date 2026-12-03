# UnityKits.Foundation

共通部品をまとめたパッケージ

## 概要

どのドメインにも属さない共通部品の置き場。一番下の層として、他の自作パッケージには依存しない。

部品をここに入れるかの基準は次の3つをすべて満たすこと。

1. 特定のドメインに属さない汎用の仕組みか、ドメインの基本型までで、ドメインの振る舞い自体は入れない
2. 実装とアダプタと運用面を持つサブシステムではなく、小さく自己完結した部品である
3. 一番下の層で、自分の他のパッケージに依存しない。Unity と標準スタックへの依存は可

中身は .NET 側の小さな部品群と、Unity 側の領域に分かれる。Unity 側の前提は標準スタックで、R3、UniTask、VContainer を使う。

## 入れ方

.NET 側は NuGet で入れる。

```bash
dotnet add package UnityKits.Foundation.Base
```

Unity 側は UPM で入れる。

```json
"com.dreamingdog0529.foundation": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/Foundation"
```

## .NET 側の部品

いずれも 0.1.0、netstandard2.0。

- UnityKits.Foundation.Base — 名前空間 UnityKits.Foundation。引数検証の Throw と、古いランタイム向けのポリフィルを持つ。一番下の土台
- UnityKits.Foundation.Pooling — オブジェクトプール。ObjectPool<T>、PooledObjectLease<T>、PooledObjectPolicy<T> を持つ
- UnityKits.Foundation.Progress — 進捗の合成。CompositeProgress が子進捗を重み付き平均でまとめる
- UnityKits.Foundation.StateMachines — 状態機械。StateMachine<TEvent>、State<TEvent>、LambdaState<TEvent> を持つ
- UnityKits.Foundation.Threading — ReusableCancellationTokenSource。使い回せるキャンセルトークンの発行元

### 使い方

プールはポリシーを継承して生成と返却を定義し、Get と Return で回す。

```csharp
private sealed class CountingPolicy : PooledObjectPolicy<Widget>
{
    public override Widget Create() => new Widget();

    public override bool Return(Widget obj) => true;
}

var pool = new ObjectPool<Widget>(new CountingPolicy());
Widget widget = pool.Get();
pool.Return(widget);
```

状態機械は状態を足し、Start で入り、Send でイベントを送る。送れなかった場合は偽が返る。

```csharp
var machine = new StateMachine<TestEvent>();
machine.AddState(a);
machine.AddState(b);
machine.Start(a);
machine.Send(TestEvent.Begin);
```

進捗は CreateSubProgress で子を作り、それぞれの Report が重み付きで合成される。

```csharp
var composite = new CompositeProgress(combined);
IProgress<float> sub = composite.CreateSubProgress();
sub.Report(0.5f);
```

## 対応表

部品ごとに、.NET 側と Unity 側のどちらで使えるかを示す。

| 部品 | .NET | Unity |
| --- | --- | --- |
| Base | 使える | 使える |
| StateMachines | 使える | 使える |
| Pooling | 使える | 使えない |
| Progress | 使える | 使えない |
| Threading | 使える | 使えない |
| Time | 使えない | 使える |
| Graphics | 使えない | 使える |

Pooling を Unity で使う場合は、代わりに Unity 標準の UnityEngine.Pool を使う。自前のプールを Unity 側へは同梱しない。

## Unity 側の領域

### Time

時間の管理。名前空間は UnityKits.Foundation.Time。

- Time<TChannels> — チャンネル定義を結び付けた時間の入口
- ITimeService / TimeService — 時間サービスの受け口と実装
- TimeChannelNode — チャンネルの操作対象。定義の入れ子の型が継承する
- ITimeChannelState — チャンネルごとの倍率と停止と、経過時間の状態

チャンネルは入れ子の型で階層を表す。親の倍率と停止が子へ伝播し、有効な倍率は祖先の積になる。親が止まると子も止まる。子の IsPaused は自分の停止だけを表し、親の停止で止まっているかは IsEffectivelyPaused で読む。UnityEngine.Time.timeScale には触れず、駆動はホストが Tick へ unscaledDeltaTime を渡して行う。

定義は2つの経路があり、どちらの経路でも同じ形になる。手書き経路は、入れ子の型を TimeChannelNode の継承と入口のプロパティで書く。型名と同名のメンバーは置けないため、型名は Channel 接尾辞とし、入口の名前は接尾辞を落とした形にする。

```csharp
public sealed class TimeChannels
{
    public GameplayChannel Gameplay { get; } = new GameplayChannel();

    public CutsceneChannel Cutscene { get; } = new CutsceneChannel();

    public sealed class GameplayChannel : TimeChannelNode
    {
        public HudChannel Hud { get; } = new HudChannel();

        public WorldChannel World { get; } = new WorldChannel();

        public sealed class HudChannel : TimeChannelNode
        {
        }

        public sealed class WorldChannel : TimeChannelNode
        {
        }
    }

    public sealed class CutsceneChannel : TimeChannelNode
    {
    }
}
```

生成経路は、入れ子の骨組みへ TimeChannels 属性を付ける。ソースジェネレータが TimeChannelNode の継承と入口のプロパティを補い、手書きと同じ形にする。

```csharp
[TimeChannels]
public partial class TimeChannels
{
    public partial class GameplayChannel
    {
        public partial class HudChannel
        {
        }

        public partial class WorldChannel
        {
        }
    }

    public partial class CutsceneChannel
    {
    }
}
```

使用は Time クラス経由で、文字列は出てこない。ITimeService を注入する構成では、Time のコンストラクタへサービスを渡す。

```csharp
var time = new Time<TimeChannels>();
time.Channels.Gameplay.Pause();
time.Channels.Gameplay.Hud.SetScale(0.5f);
var hudDelta = time.Channels.Gameplay.Hud.DeltaTime;
```

全体の停止は PauseAll と ResumeAll で行う。チャンネルの DeltaTime と ElapsedTime と EffectiveScale は購読して読める。StepFrame は停止を無視して倍率の積だけで進める手動送りで、通常の Tick とは意味が違う例外である。デバッグ境界で名前から引きたい場合は、TryFind がドット区切りの完全パスで引く。入れ子では葉の名前が重なり得るため、葉の名前だけでは引けない。

### StateMachines

状態機械。名前空間は UnityKits.Foundation.StateMachines。.NET 側と同じソースを共用し、両側で同じ形で使える。

- StateMachine<TEvent> — 状態と遷移を登録し、イベントとガードで遷移する平坦な状態機械
- State<TEvent> / LambdaState<TEvent> — 状態の基底と、デリゲートで作る状態

```csharp
var machine = new StateMachine<TestEvent>();
machine.AddState(a);
machine.AddState(b);
machine.Start(a);
machine.Send(TestEvent.Begin);
```

### Graphics

描画設定の管理。名前空間は UnityKits.Foundation.Graphics。

- IGraphicsService / GraphicsService — 解像度、フルスクリーン、品質レベル、VSync、目標フレームレートをリアクティブな値で持ち、SetResolution などのメソッドで変える

設定の永続化はパッケージの仕事ではなく、呼び出し側が値の変化を見て保存する。

```csharp
builder.Register<IGraphicsService>(_ => new GraphicsService(), Lifetime.Singleton);
```

## UnityKits.RefinedUGUI の切り出し

UnityKits.RefinedUGUI は独立パッケージへ切り出した。UnityKits.Foundation に含まれていた UnityKits.RefinedUGUI を使っていた場合は、UnityKits.RefinedUGUI パッケージを追加し、参照側の asmdef のアセンブリ名を UnityKits.Foundation.RefinedUGUI から UnityKits.RefinedUGUI へ読み替える。名前空間と公開 API、スクリプトと asmdef の GUID は変わらないので、コードの書き換えとシリアライズ済みコンポーネントの付け替えは要らない。
