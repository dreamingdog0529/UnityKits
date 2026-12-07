# UnityKits.Navigation

**Scene** と **Screen** の 2 概念のみを単一スタックで扱う、Pure C# コア＋任意アダプタ構成（v2＋Fluent 標準形）のナビゲーションパッケージ（Unity `6000.6` 対応）。

## 設計方針

- 概念は **Scene** と **Screen** の 2 つだけ（タブビューやシーンレイヤーは持たない）。
- コア (`UnityKits.Navigation`) は外部依存ゼロの Pure C#（`Task` / `ValueTask` + `IAsyncDisposable` + 素の C# `event`）。`R3` / `VContainer` / `Addressables` / `Debug` はすべて `versionDefines` による任意アダプタ。`UniTask`・`MessagePipe` は不使用。
- 戻る入力 (`TryGoBackAsync`) は **Screen → SceneHandler → Scene Pop** の順に消費され、`UnityKits.Input` の `BackInputRouter` / `InputNavigationExtensions` とそのまま整合する。

## アセンブリ構成

| アセンブリ | 配置 | 役割 | `defineConstraints` |
|---|---|---|---|
| `UnityKits.Navigation` | `Unity/Runtime/` | Pure C# コア（`SceneNavigator` / `ScreenNavigator` / `NavigationBackCoordinator` / Fluent API） | なし (`noEngineReferences: true`) |
| `UnityKits.Navigation.Unity` | `Unity/Runtime/Unity/` | Unity 層（`BuiltinSceneSource` / `UnitySceneHandle` / `UnitySceneLoader` / `GameObjectScreenPresentation`） | なし |
| `UnityKits.Navigation.Addressables` | `Unity/Runtime/Addressables/` | Addressables シーン読み込み（`AddressableSceneSource`） | `UNITYKITS_NAVIGATION_ADDRESSABLES` |
| `UnityKits.Navigation.VContainer` | `Unity/Runtime/VContainer/` | VContainer 連携（`SceneLifetimeScope` / `ScreenLifetimeScope` / `VContainerSceneBackend` / `RegisterNavigation`） | `UNITYKITS_NAVIGATION_VCONTAINER` |
| `UnityKits.Navigation.R3` | `Unity/Runtime/R3/` | R3 購読アダプタ（`ObserveIsTransitioning` / `ObserveTransitionProgress` / `ObserveStack` / `ObserveCurrent` / `ObserveTransitionCompleted`） | `UNITYKITS_NAVIGATION_R3` |
| `UnityKits.Navigation.Debug` | `Unity/Runtime/Debug/` | `UnityKits.Debug` 連携（`ISceneNavigator.BindDebug` / `IScreenNavigator.BindDebug`） | `UNITYKITS_NAVIGATION_DEBUG` |

## 基本的な使い方（Fluent API）

```csharp
// シーン遷移（Fluent Builder + 値型リクエストビルダー）
using var sceneNav = SceneNavigator
    .Create(new VContainerSceneBackend(rootScope))
    .WithDefaultPhysicsMode(ScenePhysicsMode.None)
    .WithLogger(logger)
    .Build();

var title = UnitySceneSource.FromPath("Assets/Scenes/Title.unity");
var game = AddressableSceneSource.FromAddress("scenes/game");

await sceneNav.PushAsync(title);
await sceneNav.To(game).WithArgument(new GameArgs(stageId: 1)).PushAsync(ct);
await sceneNav.PopToAsync(title, ct);

// スクリーン遷移（Fluent Builder + 結果付き呼び出し）
await using var screenNav = ScreenNavigator
    .Create()
    .Add<HomeRoute>(() => new HomeScreen())
    .Add<ConfirmRoute>(() => new ConfirmScreen())
    .Build();

await screenNav.PushAsync(new HomeRoute(), ct);
var result = await screenNav.CallAsync(new ConfirmRoute("Quit?"), ct);
```

## 戻る入力の連携

- `SceneNavigator.TryGoBackAsync(ct)` は現在シーンに紐づく `IScreenNavigator.TryGoBackAsync(ct)` を最優先で呼び、未消費の場合のみ `SceneHandler.OnBackAsync(ct)` → シーン `Pop` へフォールバックする。
- `NavigationBackCoordinator.TryGoBackAsync(screenNav, sceneNav, ct)` および `UnityKits.Input.Navigation` の `BindBackNavigation(screenNav, sceneNav)` でも同じ優先順位（画面優先 → シーン側）で動作する。
