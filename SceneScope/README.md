# UnityKits.SceneScope

シーン遷移を担うパッケージ

## 概要

Unity のシーン遷移をスタックで扱う小さなライブラリ。前の画面に戻る、ポーズ画面を上に重ねるといったことを、VContainer と Addressables の上で扱う。

扱う遷移は2層ある。シーンそのものを積むシーン層と、1つのシーンの中で画面を積むスクリーン層で、概念はシーンとスクリーンの2つだけ。シーン層は単一のスタックで、スクリーン層はエンジンに依存しない純粋な .NET のアセンブリに分かれている。

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.scenescope": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/UnityKits.SceneScope"
```

依存は UniTask、Addressables、VContainer。

## シーン層

名前空間は UnityKits.SceneScope。

### 主な型

- ISceneNavigator — シーンスタックの受け口。深さや現在のシーン、遷移中かどうかもここから読む
- 戻れるかどうかは深さで読む。深さが2以上なら戻れる。遷移の進み具合はシーン層だけが持ち、シーンの読み込みの進捗を TransitionProgressState で流す。スクリーン層は読み込みを伴わないため進み具合を持たず、遷移中かどうかは両層とも IsTransitioningState で読む
- SceneNavigator — 唯一の実装。コンストラクタでルートの LifetimeScope を受け取る
- SceneReference — シーンの参照の基底。BuiltinSceneReference はビルド設定のパス、AddressableSceneReference は Addressables の参照やアドレスで作る
- SceneEntrypoint — シーンの入口の基底。入場と退場と状態の保存を担う
- SceneLifetimeScope — シーン側の VContainer スコープの基底。エントリポイントを登録する版は SceneLifetimeScope<TEntrypoint>
- SceneEnterContext — 入場時に渡る文脈。遷移の種類と、戻り遷移で復元される状態を持つ
- SceneLoadException — シーンの読み込みに失敗したときの例外

### 登録と初期シーン

ルートの LifetimeScope で ISceneNavigator を単一で登録する。SceneNavigator はルートのスコープを引数に取る。

```csharp
builder.Register<ISceneNavigator, SceneNavigator>(Lifetime.Singleton)
    .WithParameter<LifetimeScope>(this);
```

初期シーンはホストが決める。既に読み込まれているシーンへの入場を TryEnterLoadedSceneAsync で試し、駄目なら初期シーンへ ResetToAsync で入る形を取る。

```csharp
if (!await _sceneNavigator.TryEnterLoadedSceneAsync(cancellation))
    await _sceneNavigator.ResetToAsync(initialScene, cancellation);
```

### シーンの入口と遷移

各シーンには SceneLifetimeScope<TEntrypoint> のサブクラスを置き、エントリポイントで入場時の処理と状態の保存を書く。

```csharp
public sealed class TitleSceneEntrypoint : SceneEntrypoint
{
    public override UniTask EnterAsync(SceneEnterContext context, CancellationToken cancellationToken)
    {
        // 入場時の処理
        return UniTask.CompletedTask;
    }

    public override object CaptureState() => null;
}
```

遷移は ISceneNavigator から行う。パラメータ付きの版は、パラメータを遷移先シーンのコンテナへ登録し、エントリポイントはコンテナから受け取る。

```csharp
await navigator.PushAsync(new BuiltinSceneReference("Assets/Scenes/Gameplay.unity"));
await navigator.PushAsync(new BuiltinSceneReference("Assets/Scenes/Gameplay.unity"), param);
await navigator.PopAsync();
```

Push は現在のシーンの状態を CaptureState で保存してから次のシーンへ移る。Pop は前のシーンを読み込み直し、保存した状態を RestoredState に入れて Mode が Back の入場として渡す。戻り遷移かどうかは SceneEnterContext.IsBackTransition で読める。Replace は状態を保存せずに現在のシーンと入れ替える。PopAsync は戻り先が無いと例外になり、戻れるかどうかを結果で受け取るなら TryPopAsync を使う。

エントリポイントの無いシーンも読み込める。その場合は入場や退場の呼び出しが来ないだけで、遷移自体は成立する。

### 戻る入力

戻る入力の入口は HandleBackInputAsync で、処理の順序は固定されている。

1. 現在のシーンのスクリーンナビゲータが消費するか試す
2. シーンのエントリポイントの HandleBackInputAsync が消費するか試す
3. どちらも消費しなければシーンを Pop する

エントリポイントの戻る挙動は HandleBackInputAsync を上書きして変えられる。既定は GoBack で、Consumed を返すとシーンはそのまま残る。シーンが1つだけで誰も消費しない場合は false が返り、何も起きない。戻る入力そのものを発火させるのはホストの担当。

## スクリーン層

名前空間は UnityKits.SceneScope.Navigation。表示側の受け口だけ Unity 側のアセンブリ UnityKits.SceneScope.Navigation.Unity にある。

現時点でスクリーン層を使っている利用側の実例は無く、この節の例はパッケージのテストから取っている。

### 主な型

- ScreenRoute と ScreenRoute<TResult> — 画面そのものの識別子。画面は型で区別し、開くときに渡す値はサブクラスのインスタンスが持つ
- ScreenDefinition — スクリーンの定義の基底。画面ルートの型と方針と生成方法を持つ
- IScreenNavigator — スクリーンスタックの受け口。状態の読み取りと遷移の指示を担う
- ScreenNavigator — 唯一の実装。コンストラクタで ScreenDefinition の列と ILogger を受け取る
- IScreenLifecycleHandler — スクリーンの寿命に合わせた処理の受け口
- IScreenStateCapture — 状態の保存を担う任意の受け口
- IScreenBackInputHandler — スクリーンの戻る挙動を上書きする任意の受け口
- IScreenPresentation — 表示と非表示と入力境界の受け口。GameObject の有効化で実装した GameObjectScreenPresentation が Unity 側に付いている
- ScreenLifetimeScope — Unity 側でスクリーンを VContainer のスコープとして定義する基底。画面ルートの型で引く版は ScreenLifetimeScope<TRoute> と ScreenLifetimeScope<TRoute, TResult>

### 定義と遷移

画面の識別子は型そのものである。ChapterRoute という型が章画面を指し、どの章を開くかはインスタンスが持つ。

```csharp
public sealed class ChapterRoute : ScreenRoute
{
    public ChapterRoute(int chapter) => Chapter = chapter;

    public int Chapter { get; }
}
```

定義は ScreenDefinition のサブクラスとして書き、ScreenNavigator へ渡す。

```csharp
public sealed class ChapterScreenDefinition : ScreenDefinition
{
    public override Type ScreenRouteType => typeof(ChapterRoute);

    protected override UniTask<CreatedScreen> CreateAsync(CancellationToken cancellationToken)
        => UniTask.FromResult(CreatedScreen.Create(new ChapterScreenHandler()));
}

var navigator = new ScreenNavigator(new ScreenDefinition[] { new ChapterScreenDefinition() }, logger);
await navigator.PushAsync(new ChapterRoute(1));
```

生成は CreatedScreen.Create で、寿命の処理を担うハンドラと任意で表示の受け口を渡して作る。同じ画面ルート型を2回登録すると例外になる。許可されていない入り方や、未登録の画面ルートへの遷移も例外になる。

方針は ScreenDefinition の仮想プロパティで決める。Unity 側では ScreenLifetimeScope の同じ名前のプロパティが対応する。

- AllowedOperations — その画面ルートで許可する入り方。既定は Push と Replace と Reset と Invoke の全て
- LowerScreenPolicy — 上に画面が重なったとき、下の画面がどうなるか。既定は Preserve
- InstancePolicy — 同じ画面を再び開いたとき、実体をどうするか。既定は Single

LowerScreenPolicy は、重ねた側ではなく重ねられた下の画面の結果で読む。

| LowerScreenPolicy | 重ねられたときの下の画面 | 上の画面が閉じて戻ったとき |
|---|---|---|
| Preserve | 表示したままになり、入力だけ塞がれる | Activate だけが来る |
| HideAndRetain | 隠れるが、実体は残る | Activate だけが来る |
| HideAndRelease | 隠れて、実体は捨てられる | 生成から作り直され、Prepare に保存済みの状態が渡る |

InstancePolicy は、同じ画面ルートを複数の入口で開いたときの結果で読む。

| InstancePolicy | 結果 |
|---|---|
| Single | 入口が違っても実体は1つを共有する。入口ごとに保存状態は別々に保たれる |
| Multiple | 入口ごとに別の実体を持つ |

2つの方針は独立に組み合わさる。下の画面の扱いは LowerScreenPolicy が決め、実体の共有は InstancePolicy が決める。

寿命の順序は、最初の Push で Initialize、Prepare、表示、Activate の順。戻るときは上のスクリーンが Deactivate、状態の保存、非表示、Terminate の順に片付けられ、下のスクリーンが Activate に戻る。保持されている下のスクリーンには Initialize と Prepare は来ない。

遷移の最中に寿命の処理の中から遷移を呼ぶと例外になる。寿命の処理の中から遷移したい場合は、EnqueuePush や EnqueuePop といった Enqueue 系の指示で実行を予約する。予約した遷移は現在の遷移が終わった直後に実行され、失敗しても呼び出し側へは返らず、ログへ記録される。

### 結果を返すスクリーン

ScreenRoute<TResult> のスクリーンは Push できず、InvokeAndResumeAfterReactivationAsync でだけ開く。

呼び出し側:

```csharp
// Confirm 表示中はこの画面は非アクティブになる。
// await は Confirm が閉じた時点ではなく、この画面の Activate が済んだ後に再開する。
ScreenCallResult<bool> outcome = await navigator.InvokeAndResumeAfterReactivationAsync(new ConfirmRoute());
if (!outcome.HasResult)
    return; // 結果なしで閉じられた。通常の分岐であり、例外ではない
if (outcome.Result)
    Apply();
```

画面側は、Activate で受け取った ScreenActivityContext<TResult> の Call を使う。

```csharp
protected override void OnOkClicked() => Call.Complete(true);
protected override void OnCloseClicked() => Call.DismissWithoutResult();
```

結果なしは値で届く。DismissWithoutResult、戻る入力、Pop や Replace や Reset による除去、Shutdown のいずれで閉じても、HasResult が false の ScreenCallResult として完了し、経路による違いは無い。例外になるのは呼び出し側自身の CancellationToken が発火した場合だけで、その場合も呼ばれた画面は閉じられ、OperationCanceledException になる。

### スクリーンの戻る入力

スクリーンが IScreenBackInputHandler を実装していると、戻る入力でまずそのスクリーンに聞く。Consumed を返せばスタックはそのまま。GoBack を返すか、そもそも実装していなければ上のスクリーンを閉じる。下のスクリーンに聞くことは無い。スクリーンが1つだけの場合は false が返り、呼び出し側の処理に委ねられる。

## 振る舞い

テストで固定している契約。

- シーンの読み込みに失敗してもスタックは変わらず、次の遷移は続けて行える
- シーン層の戻る入力の順序は、スクリーン、エントリポイント、Pop の順で固定されている。TryPopAsync はこの順序を経由せず、エントリポイントに聞かない
- HideAndRelease で捨てたスクリーンに戻ると、生成から作り直され、Prepare に保存済みの状態が渡る
- Single の実体共有では、入口ごとに保存状態は別々に保たれる
- Reload は最上位のスクリーンを作り直し、Prepare には状態なしで理由 Reload が渡る
- Reset と Shutdown は最上位から順に全て Terminate する。Shutdown で閉じられた結果待ちの呼び出しには、結果なしが値として届く
- CreatedScreen の後片付けは、Terminate の後に呼ばれる

## ホスト側の作業

- ルートの LifetimeScope で ISceneNavigator を登録し、初期シーンを決める
- シーンごとに SceneLifetimeScope<TEntrypoint> のサブクラスとエントリポイントを用意する
- 戻る入力の発火元を用意し、HandleBackInputAsync につなぐ
- スクリーン層を使う場合は、ScreenDefinition の列で ScreenNavigator を生成し、そのシーンのコンテナへ IScreenNavigator として登録する。戻る入力の連携は、この登録があるシーンでのみ働く
- 画面ルート、ハンドラ、表示の受け口の実装は全てホストが書く
