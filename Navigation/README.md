# UnityKits.Navigation

シーン遷移とシーン内の画面遷移をスタックで扱う Unity パッケージ。バージョンは `0.16.0`。

## 概要

シーンそのものを積むシーン層と、1 つのシーン内で画面を積むスクリーン層の 2 層を、単一スタックと統合された戻る入力で扱う。状態変化の公開は R3 の `ReadOnlyReactiveProperty` に統一し、ログ出力は `Microsoft.Extensions.Logging` の `ILogger` で任意注入する。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.navigation": "https://github.com/dreamingdog0529/UnityKits.git?path=/Navigation/Unity"
```

必須依存は R3、UniTask、VContainer。Addressables は必須ではない。

### アセンブリ構成

- `UnityKits.Navigation` — シーン層とスクリーン層の全コア機能を提供するランタイムアセンブリ。名前空間は `UnityKits.Navigation`
- `UnityKits.Navigation.Addressables` — `com.unity.addressables` 導入時のみ有効になる任意アダプタ。名前空間は `UnityKits.Navigation.Addressables`

## シーン層

名前空間は `UnityKits.Navigation`。

### 主な型

- `ISceneNavigator` — シーンスタックの操作と状態参照の契約。深さ、現在のシーン、履歴を同期プロパティで公開し、遷移中フラグ `IsTransitioning` とロード進捗 `TransitionProgress` を R3 の `ReadOnlyReactiveProperty` で公開する
- `SceneNavigator` — `ISceneNavigator` の実装。ルートの `LifetimeScope` と任意の `ILogger<SceneNavigator>` を受け取る
- `SceneReference` — シーン参照の基底。組み込みシーン向けの `BuiltinSceneReference` と `SceneReference.FromPath` を備え、Addressables 導入時は `UnityKits.Navigation.Addressables.AddressableSceneReference` を利用できる
- `SceneLoadHandle` — ロード済みシーンと対応するアンロード手順をまとめる構造体
- `SceneEntrypoint` — シーンの入場・退場・戻る入力を担う基底。状態復元が必要なシーンは型付き基底 `SceneEntrypoint<TState>` を継承する
- `SceneLifetimeScope` — シーン側の VContainer スコープ基底。エントリポイント登録用の `SceneLifetimeScope<TEntrypoint>` と、スクリーン層を明示接続する `RegisterScreens` / `AttachScreenNavigator` を備える
- `SceneTransitionMode` — 遷移種別を表す列挙型
- `SceneEnterContext` — 入場時の遷移文脈
- `SceneExitContext` — 退場時の遷移文脈
- `SceneLoadException` — シーンのロードまたはアンロード失敗時の例外
- `BackInputResult` — 戻る入力を消費したかどうかを表す列挙型

### 型の関係

```mermaid
classDiagram
    class ISceneNavigator {
        +ResetToAsync(reference)
        +PushAsync(reference)
        +PopAsync()
        +HandleBackInputAsync()
    }
    class SceneNavigator
    class SceneReference {
        +FromPath(path)$ SceneReference
    }
    class BuiltinSceneReference
    class AddressableSceneReference
    class SceneEntrypoint {
        +HandleBackInputAsync() BackInputResult
    }
    class SceneEntrypoint~TState~
    class SceneLifetimeScope~TEntrypoint~
    class BackInputResult {
        <<enumeration>>
    }
    ISceneNavigator <|.. SceneNavigator
    SceneNavigator o-- SceneEntrypoint : スタック
    SceneNavigator ..> SceneReference : 遷移先
    SceneReference <|-- BuiltinSceneReference
    SceneReference <|-- AddressableSceneReference
    SceneEntrypoint <|-- SceneEntrypoint~TState~
    SceneEntrypoint ..> BackInputResult
    SceneLifetimeScope~TEntrypoint~ ..> SceneEntrypoint : エントリポイント
```

シーン層は `ISceneNavigator` の契約と `SceneNavigator` の実装を中心とし、遷移先は `SceneReference` の派生で表す。Addressables 用の派生は任意アダプタ側に置く。

### 登録と遷移

ルートの `LifetimeScope` で `ISceneNavigator` を登録し、初期シーンへ `ResetToAsync` で遷移する。

```csharp
// 実装はルートの LifetimeScope を受け取るため、登録時に自スコープを渡す
builder.Register<ISceneNavigator, SceneNavigator>(Lifetime.Singleton)
    .WithParameter<LifetimeScope>(this);
```

各シーンは `SceneLifetimeScope<TEntrypoint>` と `SceneEntrypoint` のサブクラスで構成する。戻る遷移で状態を復元したいシーンは `SceneEntrypoint<TState>` を継承し、`CaptureState` と型付き `EnterAsync` を実装する。

```csharp
// 復元したい状態だけを切り出した型を用意する
public sealed class StageSelectState
{
    public int SelectedIndex { get; init; }
}

public sealed class StageSelectEntrypoint : SceneEntrypoint<StageSelectState>
{
    private int _selectedIndex;

    protected override UniTask EnterAsync(SceneEnterContext context, StageSelectState? restoredState, CancellationToken cancellationToken)
    {
        // 初回入場では restoredState が null で、戻ってきたときだけ復元値が入る
        if (restoredState is not null)
        {
            _selectedIndex = restoredState.SelectedIndex;
        }

        return UniTask.CompletedTask;
    }

    // 退場時に現在の状態を退避し、次の入場で restoredState として受け取る
    protected override StageSelectState CaptureState() => new() { SelectedIndex = _selectedIndex };
}
```

遷移は `ISceneNavigator` から行う。引数付きオーバーロードは遷移先シーンのコンテナへ引数を登録し、戻る遷移時にも同じ引数を再適用する。

```csharp
// スタックを空にして積み直す。初期シーンへの遷移はこれを使う
await _scenes.ResetToAsync(SceneReference.FromPath("Assets/Scenes/Title.unity"), ct);

// 引数は遷移先のコンテナへ登録され、戻る遷移でも再適用される
await _scenes.PushAsync(SceneReference.FromPath("Assets/Scenes/StageSelect.unity"), args, ct);
await _scenes.PopAsync(ct);
```

### 戻る入力とスクリーン接続

シーン内でスクリーン層を使う場合は、`SceneLifetimeScope.ConfigureScene` で `RegisterScreens` または `AttachScreenNavigator` を呼ぶ。これにより、そのシーンのコンテナへの登録と、戻る入力連携およびシーン退場時の自動破棄がまとめて配線される。

`SceneNavigator.HandleBackInputAsync` の処理順序は固定されている。

1. 現在シーンに明示接続された `IScreenNavigator` に委譲する
2. 未接続または未消費のとき、現在シーンの `SceneEntrypoint.HandleBackInputAsync` に聞く
3. どちらも消費しなければシーンを Pop する

戻る入力の処理順序は次の通り。

```mermaid
flowchart TD
    A["戻る入力"] --> B{"接続された IScreenNavigator が消費"}
    B -->|消費した| C["画面側で完結"]
    B -->|未消費| D{"SceneEntrypoint が消費"}
    D -->|消費した| E["シーン側で完結"]
    D -->|未消費| F["シーンを Pop"]
```

シーンが退場するとき、接続された `ScreenNavigator` の `DisposeAsync` が自動で実行され、全画面の終了と待機中呼び出しの終了解決が行われる。

## スクリーン層

名前空間は `UnityKits.Navigation`。

### 主な型

- `IScreenNavigator` — スクリーンスタックの操作と状態参照の契約。遷移中フラグ `IsTransitioning` を R3 の `ReadOnlyReactiveProperty<bool>` で公開する
- `ScreenNavigator` — `IScreenNavigator` と `IUniTaskAsyncDisposable` の実装。`ScreenRegistration` 列または `ScreenLifetimeScope` テンプレート列と、任意の `ILogger<ScreenNavigator>` を受け取る
- `ScreenRoute` — 画面を型で識別し、起動引数を保持するデータ基底。結果を返す画面は `ScreenRoute<TResult>` を継承する
- `Screen` — 画面のライフサイクルと下位画面方針を担う抽象基底。ルート型付きの `Screen<TRoute>` と結果付きの `Screen<TRoute, TResult>` を備える
- `LowerScreenPolicy` — 上に画面を重ねたときの下位画面の扱い。既定は `KeepVisible` で、他に `Hide` と `Release` がある
- `ScreenEnterContext` — `EnterAsync` に渡る入場文脈。履歴からの復帰判定と型安全な復元状態の取得を提供する
- `ScreenResult<TResult>` — 結果付き呼び出しの戻り値。`HasValue`、`Value`、`TryGetValue`、`GetValueOrDefault` を備える
- `ScreenRegistration` — 画面の登録記述子。`FromScope` と `FromFactory` で生成する
- `ScreenLifetimeScope` — Unity 側で画面を VContainer スコープとして構成する基底。標準の登録は `ScreenLifetimeScope<TRoute, TScreen>` を使う
- `IScreenPresentation` — 表示、非表示、入力遮断の契約。既定実装として `GameObjectScreenPresentation` を備える

### 型の関係

```mermaid
classDiagram
    class IScreenNavigator {
        +PushAsync(route)
        +CallAsync(route)
        +ReplaceAsync(route)
    }
    class ScreenNavigator
    class ScreenRoute
    class ScreenRoute~TResult~
    class Screen {
        +LowerScreenPolicy LowerScreenPolicy
        +EnterAsync(route, context)
    }
    class Screen~TRoute~
    class Screen~TRoute, TResult~
    class ScreenResult~TResult~
    class ScreenRegistration
    class ScreenLifetimeScope~TRoute, TScreen~
    class IScreenPresentation
    class GameObjectScreenPresentation
    class LowerScreenPolicy {
        <<enumeration>>
        KeepVisible
        Hide
        Release
    }
    IScreenNavigator <|.. ScreenNavigator
    ScreenNavigator o-- Screen : スタック
    ScreenNavigator ..> ScreenRegistration : 生成元
    ScreenRoute <|-- ScreenRoute~TResult~
    Screen <|-- Screen~TRoute~
    Screen~TRoute~ <|-- Screen~TRoute, TResult~
    Screen ..> LowerScreenPolicy
    IScreenNavigator ..> ScreenResult~TResult~ : CallAsync の結果
    ScreenLifetimeScope~TRoute, TScreen~ ..> Screen : スコープ構成
    IScreenPresentation <|.. GameObjectScreenPresentation
    ScreenNavigator ..> IScreenPresentation : 表示の適用
```

スクリーン層は `IScreenNavigator` の契約と `ScreenNavigator` の実装を中心とし、画面は `ScreenRoute` と `Screen` の組で定義する。

### 画面定義とライフサイクル

1 スタックエントリにつき 1 インスタンスを生成し、ライフサイクルは `EnterAsync`、`ActivateAsync`、`DeactivateAsync`、`ExitAsync` の 4 段階で進む。`ScreenLifetimeScope` 内でカスタムの `IScreenPresentation` を登録しない場合は、`GameObjectScreenPresentation` が自動適用される。

```csharp
// 画面テンプレートを登録すると、戻る入力の連携とシーン退場時の自動破棄まで配線される
public sealed class GameplaySceneScope : SceneLifetimeScope<GameplayEntrypoint>
{
    [SerializeField] private ScreenLifetimeScope[] _screenTemplates = default!;

    protected override void ConfigureScene(IContainerBuilder builder)
    {
        RegisterScreens(builder, _screenTemplates);
    }
}

// ルートが起動引数と結果の型を宣言し、画面はその組を受け取る
public sealed class ConfirmRoute : ScreenRoute<bool>
{
    public string Message { get; init; } = string.Empty;
}

public sealed class ConfirmScreen : Screen<ConfirmRoute, bool>
{
    public override LowerScreenPolicy LowerScreenPolicy => LowerScreenPolicy.KeepVisible;

    public override UniTask EnterAsync(ConfirmRoute route, ScreenEnterContext context, CancellationToken cancellationToken)
    {
        return UniTask.CompletedTask;
    }
}

public sealed class ConfirmScreenScope : ScreenLifetimeScope<ConfirmRoute, ConfirmScreen> { }
```

### 呼び出しと結果

`ScreenRoute<TResult>` は `PushAsync`、`ReplaceAsync`、`ResetToAsync` では開けず、`CallAsync` で開く。`await` は呼ばれた画面が取り除かれ、呼び出し元画面が再アクティブ化した後に再開する。

```csharp
// 結果を返さずに閉じられた場合は値が無いため、既定値をここで決める
var confirmed = (await _screens.CallAsync(new ConfirmRoute { Message = "破棄しますか？" }, ct))
    .GetValueOrDefault(false);
```

`Complete` を経ずに閉じた場合は例外にならず `HasValue` が `false` の結果が返る。呼び出し元の `CancellationToken` が発火した場合のみ、呼ばれた画面を閉じた上で `OperationCanceledException` を送出する。

## 振る舞い

- シーンのロードや退場が失敗してもスタックの不変条件を保ち、次の遷移を継続できる
- `LowerScreenPolicy.Release` で解放された下位画面へ戻ると再生成され、`CaptureState` で退避した状態が `ScreenEnterContext` 経由で渡る
- ライフサイクルコールバック内からの再入遷移は `InvalidOperationException` を送出する
- 画面破棄時の後片付け処理は `ExitAsync` 完了後に実行される
