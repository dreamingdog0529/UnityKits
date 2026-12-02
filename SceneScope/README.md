# UnityKits.SceneScope

シーン遷移を担うパッケージ

## 概要

Unity のシーン遷移をスタックで扱う小さなライブラリ。前の画面に戻る、ポーズ画面を上に重ねるといったことを、VContainer と Addressables の上で扱う。

扱う遷移は2層ある。シーンそのものを積むシーン層と、1つのシーンの中で画面を積むスクリーン層で、概念はシーンとスクリーンの2つだけ。シーン層は単一のスタックで、スクリーン層はエンジンに依存しない純粋な .NET のアセンブリに分かれている。

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.scenescope": "https://github.com/dreamingdog0529/UnityKits.git?path=/SceneScope/src/SceneScope.Unity/Assets/SceneScope.Unity"
```

依存は UniTask、Addressables、VContainer。エディタ拡張として、SceneKey のプロパティドロワとシーン定数の自動生成が付く。

## シーン層

名前空間は UnityKits.SceneScope。

### 主な型

- ISceneNavigator — シーンスタックの受け口。深さや現在のシーン、遷移中かどうかもここから読む
- SceneNavigator — 唯一の実装。コンストラクタでルートの LifetimeScope を受け取る
- SceneReference — シーンの参照の基底。BuiltinSceneReference はビルド設定のパス、AddressableSceneReference は Addressables の参照やアドレスで作る
- SceneKey — インスペクタでシーンを指定するための直列化できる構造体。ToSceneReference で SceneReference に変換する
- SceneEntrypoint — シーンの入口の基底。パラメータと復元状態を受け取る版は SceneEntrypoint<TParam, TState>
- SceneLifetimeScope — シーン側の VContainer スコープの基底。エントリポイントを登録する版は SceneLifetimeScope<TEntrypoint>
- SceneLoadException — シーンの読み込みに失敗したときの例外

### 登録と初期シーン

ルートの LifetimeScope で ISceneNavigator を単一で登録する。SceneNavigator はルートのスコープを引数に取る。

```csharp
builder.Register<ISceneNavigator, SceneNavigator>(Lifetime.Singleton)
    .WithParameter<LifetimeScope>(this);
```

初期シーンはホストが決める。M4U ではルートのエントリポイントが、既に読み込まれているシーンへの入場を試し、駄目なら初期シーンへ ResetToAsync で入る。

```csharp
if (!await _sceneNavigator.TryEnterLoadedSceneAsync(cancellation) && _initialScene is { } initialScene)
    await _sceneNavigator.ResetToAsync(initialScene, Unit.Default, cancellation);
```

初期シーンの指定は、ルートの LifetimeScope に SceneKey を直列化フィールドとして持たせ、TryGetSceneReference で変換する形を取る。

### シーンの入口と遷移

各シーンには SceneLifetimeScope<TEntrypoint> のサブクラスを置き、エントリポイントで入場時の処理と状態の保存を書く。

```csharp
public sealed class TitleSceneEntrypoint : SceneEntrypoint<Unit, EmptySceneState>
{
    public override UniTask EnterAsync(SceneEnterContext<Unit, EmptySceneState> context, CancellationToken cancellation)
    {
        // 入場時の処理。context.Param が Push 時に渡したパラメータ
        return UniTask.CompletedTask;
    }

    public override EmptySceneState CaptureState() => default;
}
```

遷移は ISceneNavigator から行う。

```csharp
await navigator.PushAsync(new BuiltinSceneReference("Assets/Scenes/Gameplay.unity"));
await navigator.PopAsync();
```

Push は現在のシーンの状態を CaptureState で保存してから次のシーンへ移る。Pop は前のシーンを読み込み直し、保存した状態を Mode が Back の入場として渡す。Replace は状態を保存せずに現在のシーンと入れ替える。PopAsync は戻り先が無いと例外になり、戻れるかどうかを結果で受け取るなら TryPopAsync を使う。

エントリポイントの無いシーンも読み込める。その場合は入場や退場の呼び出しが来ないだけで、遷移自体は成立する。

### 戻る入力

戻る入力の入口は HandleBackInputAsync で、処理の順序は固定されている。

1. 現在のシーンのスクリーンナビゲータが消費するか試す
2. シーンのエントリポイントの HandleBackInputAsync が消費するか試す
3. どちらも消費しなければシーンを Pop する

エントリポイントの戻る挙動は HandleBackInputAsync を上書きして変えられる。既定は GoBack で、Consumed を返すとシーンはそのまま残る。シーンが1つだけで誰も消費しない場合は false が返り、何も起きない。戻る入力そのものを発火させるのはホストの担当で、M4U ではルートのエントリポイントが入力サービスのキャンセルを購読してこのメソッドを呼んでいる。

## スクリーン層

名前空間は UnityKits.SceneScope.Navigation。表示側の受け口だけ Unity 側のアセンブリ UnityKits.SceneScope.Navigation.Unity にある。

現時点でスクリーン層を使っている利用側の実例は無く、この節の例はパッケージのテストから取っている。

### 主な型

- Route と Route<TResult> — スクリーンを指すルート。スクリーンはルートの型で区別する
- ScreenCatalog — ルートと生成方法の登録表。ScreenCatalog.Build で組み立てる
- IScreenNavigator と IScreenNavigation — スクリーンスタックの受け口。状態の読み取りは IScreenNavigator、遷移の指示は IScreenNavigation 側
- ScreenNavigator — 唯一の実装。コンストラクタで ScreenDefinition の列と ILogger を受け取る
- IScreenLifecycleHandler — スクリーンの寿命に合わせた処理の受け口
- IScreenStateCapture — 状態の保存を担う任意の受け口
- IScreenBackInputHandler — スクリーンの戻る挙動を上書きする任意の受け口
- IScreenPresentation — 表示と非表示と入力境界の受け口。GameObject の有効化で実装した GameObjectScreenPresentation が Unity 側に付いている
- LowerPresentationPolicy — 下のスクリーンの扱い。Preserve は表示したまま入力だけ塞ぎ、HideAndRetain は隠して実体を残し、HideAndRelease は隠して実体を捨てる
- RouteEntryOperations — そのルートで許可する入り方。Push、Replace、Reset、Invoke の組み合わせ
- ScreenInstancePolicy — Single は複数の入口で1つの実体を共有し、Multiple は入口ごとに実体を持つ

### カタログの組み立てと遷移

```csharp
var catalog = ScreenCatalog.Build(builder =>
    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve,
        (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(handlerA, presentationA))));

var navigator = new ScreenNavigator(catalog);
await navigator.PushAsync(new RouteA());
```

生成関数は CreatedScreen.Create で、寿命の処理を担うハンドラと任意で表示の受け口を渡して作る。同じルート型を2回登録すると例外になる。許可されていない入り方や、未登録のルートへの遷移も例外になる。

寿命の順序は、最初の Push で Initialize、Prepare、表示、Activate の順。戻るときは上のスクリーンが Deactivate、状態の保存、非表示、Terminate の順に片付けられ、下のスクリーンが Activate に戻る。保持されている下のスクリーンには Initialize と Prepare は来ない。

遷移の最中に寿命の処理の中から遷移を呼ぶと例外になる。寿命の処理の中から遷移したい場合は、PostPush や PostBack といった後回しの指示を使う。

### 結果を返すスクリーン

Route<TResult> のスクリーンは Push できず、InvokeAsync でだけ開く。

```csharp
var task = navigator.InvokeAsync(new ConfirmRoute());
// スクリーン側が Activate で受け取った ScreenActivityContext<TResult> の Call を使う
call.Complete(true);
var result = await task;
```

結果は呼び出し側が再び Activate された後に届く。Call.Dismiss で閉じる、戻る入力で閉じる、呼び出し側がキャンセルする、といった結果の無い閉じ方は、待っている側に OperationCanceledException として届く。

### スクリーンの戻る入力

スクリーンが IScreenBackInputHandler を実装していると、戻る入力でまずそのスクリーンに聞く。Consumed を返せばスタックはそのまま。GoBack を返すか、そもそも実装していなければ上のスクリーンを閉じる。下のスクリーンに聞くことは無い。スクリーンが1つだけの場合は false が返り、呼び出し側の処理に委ねられる。

## 振る舞い

テストで固定している契約。

- シーンの読み込みに失敗してもスタックは変わらず、次の遷移は続けて行える
- シーン層の戻る入力の順序は、スクリーン、エントリポイント、Pop の順で固定されている。TryPopAsync はこの順序を経由せず、エントリポイントに聞かない
- HideAndRelease で捨てたスクリーンに戻ると、生成から作り直され、Prepare に保存済みの状態が渡る
- Single の実体共有では、入口ごとに保存状態は別々に保たれる
- Reload は最上位のスクリーンを作り直し、Prepare には状態なしで理由 Reload が渡る
- Reset と Shutdown は最上位から順に全て Terminate する。Shutdown は結果待ちの Invoke もキャンセルする
- ScreenLifetime に登録した所有物は、Terminate の後に登録と逆の順序で破棄される

## ホスト側の作業

- ルートの LifetimeScope で ISceneNavigator を登録し、初期シーンを決める
- シーンごとに SceneLifetimeScope<TEntrypoint> のサブクラスとエントリポイントを用意する
- 戻る入力の発火元を用意し、HandleBackInputAsync につなぐ
- スクリーン層を使う場合は、ScreenCatalog を組み立てて ScreenNavigator を生成し、そのシーンのコンテナへ IScreenNavigator として登録する。戻る入力の連携は、この登録があるシーンでのみ働く
- ルート、ハンドラ、表示の受け口の実装は全てホストが書く
