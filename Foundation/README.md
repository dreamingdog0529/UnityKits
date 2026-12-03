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

## Unity 側の領域

### Time

時間の管理。名前空間は UnityKits.Foundation.Time。

- ITimeService / TimeService — 時間サービスの受け口と実装
- ITimeChannel — チャンネルの共通契約。Time 側はこれだけを受け取る
- ITimeChannelState — チャンネルごとの倍率と停止と、経過時間の状態

チャンネルは親を持てて、有効な倍率は親までの積になる。親は定義時に固定し、後から変えられない。UnityEngine.Time.timeScale には触れず、駆動はホストが Tick へ unscaledDeltaTime を渡して行う。

チャンネルの定義は2つの経路がある。生成経路は、enum に TimeChannels 属性を付けるだけである。ソースジェネレータが、ハンドルと定義クラスを生成する。親は TimeChannelParent 属性で enum 定数として書く。

```csharp
[TimeChannels]
public enum AppChannel
{
    Gameplay,
    Ui,
    [TimeChannelParent(AppChannel.Gameplay)] Hud,
}
```

生成される定義クラスは enum の複数形の名前を持ち、ハンドルの静的プロパティと All と TryFind と RegisterAll を備える。TryFind は名前から定義済みチャンネルへの逆引きで、大小文字を区別しない。

手書き経路は、生成に乗らないチャンネルを DefinedTimeChannel で定義する。定義クラスに並べ、生成経路の定義クラスと All と TryFind の形を揃える。All への追加漏れは、定義クラスの公開ハンドル全件と All の一致を検証するテストで検出する。

使用は両経路で同じ形である。

```csharp
builder.Register<ITimeService>(_ =>
{
    var service = new TimeService();
    AppChannels.RegisterAll(service);
    return service;
}, Lifetime.Singleton);
builder.RegisterEntryPoint<TimeServiceTicker>();
```

```csharp
public void Tick() => _timeService.Tick(UnityEngine.Time.unscaledDeltaTime);
```

倍率と停止はチャンネルごとに SetScale と SetPaused で変え、全体の停止は PauseAll と ResumeAll で行う。チャンネルの DeltaTime と ElapsedTime と EffectiveScale は購読して読める。

### Graphics

描画設定の管理。名前空間は UnityKits.Foundation.Graphics。

- IGraphicsService / GraphicsService — 解像度、フルスクリーン、品質レベル、VSync、目標フレームレートをリアクティブな値で持ち、SetResolution などのメソッドで変える

設定の永続化はパッケージの仕事ではなく、呼び出し側が値の変化を見て保存する。

```csharp
builder.Register<IGraphicsService>(_ => new GraphicsService(), Lifetime.Singleton);
```

## UnityKits.RefinedUGUI の切り出し

UnityKits.RefinedUGUI は独立パッケージへ切り出した。UnityKits.Foundation に含まれていた UnityKits.RefinedUGUI を使っていた場合は、UnityKits.RefinedUGUI パッケージを追加し、参照側の asmdef のアセンブリ名を UnityKits.Foundation.RefinedUGUI から UnityKits.RefinedUGUI へ読み替える。名前空間と公開 API、スクリプトと asmdef の GUID は変わらないので、コードの書き換えとシリアライズ済みコンポーネントの付け替えは要らない。
