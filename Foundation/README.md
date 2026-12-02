# Foundation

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
dotnet add package Foundation.Base
```

Unity 側は UPM で入れる。

```json
"com.dreamingdog0529.foundation": "https://github.com/dreamingdog0529/UnityKits.git?path=/Foundation/src/Foundation.Unity/Assets/Foundation"
```

## .NET 側の部品

いずれも 0.1.0、netstandard2.0。

- Foundation.Base — 名前空間 Foundation。引数検証の Throw と、古いランタイム向けのポリフィルを持つ。一番下の土台
- Foundation.Assets — アセットの識別。AssetPath と AddressableAssetId を持つ
- Foundation.Pooling — オブジェクトプール。ObjectPool<T>、PooledObjectLease<T>、PooledObjectPolicy<T> を持つ
- Foundation.Progress — 進捗の合成。CompositeProgress が子進捗を重み付き平均でまとめる
- Foundation.StateMachines — 状態機械。StateMachine<TEvent>、State<TEvent>、LambdaState<TEvent> を持ち、状態は階層に組める
- Foundation.Threading — ReusableCancellationTokenSource。使い回せるキャンセルトークンの発行元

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

### RefinedUGUI

uGUI の上に置く UI コンポーネント群。名前空間は RefinedUGUI。状態と通知は R3 を前提にし、イベントは Observable、状態は ReadOnlyReactiveProperty で出す。

- Interactable — 操作可否の土台。階層で合成した操作可否を IsInteractableInHierarchyState、入力遮断を IsInputBlockedInHierarchyState で出す
- Pressable — 押下の土台。Pressed、Released、Clicked、Entered、Exited、FocusChanged、Cancelled を持ち、PerformClick でプログラムからクリックできる。フォーカスの移動は FocusNavigation で指定する
- RefinedButton — ボタン
- RefinedToggle / RefinedToggleGroup — トグルと、その排他グループ。選択は SelectedToggleState で出し、AllowEmptySelection が空の選択を許すかを決める
- RefinedSlider / RefinedScrollbar — スライダーとスクロールバー。値は ValueState で出す
- RefinedScrollView — スクロールビュー。正規化位置は NormalizedPositionState で出し、動き方は ScrollMovementType で選ぶ
- RefinedGroup — 階層の状態合成。不透明度と操作可否とレイキャスト可否を子へ効かせる
- PressableAnimatorDriver — Pressable の状態を Animator へ渡す
- PressableUniTaskExtensions — 押下やクリックやフォーカス変化を UniTask で待つ拡張

購読は通常の R3 の形で行う。

```csharp
button.Clicked.Subscribe(_ => OnClicked());
toggle.IsOnState.Subscribe(isOn => Apply(isOn));
```

待つ形では UniTask の拡張を使う。

```csharp
await button.WaitUntilClickAsync(cancellationToken);
```

RefinedGroup の合成規則は、不透明度は乗算、操作可否とレイキャスト可否は論理積で効く。IgnoreParentGroups が有効なグループで上への遡りが止まる。無効なグループは合成に影響しない。

SignalRouter 連携は任意のアダプタで、SignalRouter の UPM パッケージがある環境でのみアセンブリが有効になる。ホストは ControlCatalog を作って SignalRouterBinder へ渡し、対象ごとに Bind する。BindToggleGroup は、先に対象グループのメンバーを Bind しておく必要がある。

```csharp
var catalog = new ControlCatalog(domains);
using var binder = new SignalRouterBinder(catalog);
using var binding = binder.BindButton("ok-button", button);
```

### RefinedScope

UI の DI スコープ。VContainer の LifetimeScope を継承し、単位は SceneScope のスクリーンに合わせる。名前空間は RefinedUGUI。

ホストは RefinedScope を継承し、ConfigureScope で自スコープの登録を書く。RefinedScope 自体を DI へ登録することはしない。

```csharp
private sealed class ScreenScope : RefinedScope
{
    protected override void ConfigureScope(IContainerBuilder builder)
    {
        builder.Register<ScreenService>(Lifetime.Singleton);
    }
}
```

スコープは配下の Interactable、RefinedGroup、RefinedToggleGroup をメンバーとして集める。Members で読み、StructureChanged はメンバーの集合が実際に変わったときだけ流れる。Rebuild は、まだ注入されていない配下の MonoBehaviour へ注入し、メンバーを取り直し、グループの所属を更新する。実行時に UI を足した場合は Rebuild を呼ぶ。

親スコープは、階層で最も近い祖先の LifetimeScope になる。祖先に無い場合はシーンルートにある RefinedScope でない LifetimeScope を取る。兄弟の RefinedScope 同士が親子になることはない。スコープに属する Pressable のフォーカス移動候補は、そのスコープのメンバーから選ばれる。

### Time

時間の管理。名前空間は UnityKits.Time。

- ITimeService / TimeService — 時間サービスの受け口と実装
- TimeChannel — 名前で区別するチャンネル
- ITimeChannelState — チャンネルごとの倍率と停止と、経過時間の状態

チャンネルは親を持てて、有効な倍率は親までの積になる。UnityEngine.Time.timeScale には触れず、駆動はホストが Tick へ unscaledDeltaTime を渡して行う。チャンネルの定義はホスト側に置く。次は M4U の登録例で、チャンネルの定義は M4U 側の TimeChannels に集めてある。

```csharp
builder.Register<ITimeService>(_ =>
{
    var service = new TimeService();
    TimeChannels.CreateAll(service);
    return service;
}, Lifetime.Singleton);
builder.RegisterEntryPoint<TimeServiceTicker>();
```

```csharp
public void Tick() => _timeService.Tick(UnityEngine.Time.unscaledDeltaTime);
```

倍率と停止はチャンネルごとに SetScale と SetPaused で変え、全体の停止は PauseAll と ResumeAll で行う。チャンネルの DeltaTime と ElapsedTime と EffectiveScale は購読して読める。

### Graphics

描画設定の管理。名前空間は UnityKits.Graphics。

- IGraphicsService / GraphicsService — 解像度、フルスクリーン、品質レベル、VSync、目標フレームレートをリアクティブな値で持ち、SetResolution などのメソッドで変える

設定の永続化はパッケージの仕事ではなく、呼び出し側が値の変化を見て保存する。

```csharp
builder.Register<IGraphicsService>(_ => new GraphicsService(), Lifetime.Singleton);
```

## 旧パッケージからの移行

旧パッケージ `com.dreamingdog0529.refinedugui` を使っていた場合は、先にそちらを外してから Foundation を入れる。両方を同時に入れると型と GUID が重複する。名前空間と公開 API、スクリプトと asmdef の GUID は従来通りなので、コードの書き換えとシリアライズ済みコンポーネントの付け替えは要らない。変わるのはアセンブリ参照の名前だけで、参照側の asmdef は新しい名前へ読み替える。
