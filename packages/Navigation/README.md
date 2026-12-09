# UnityKits.Navigation

**Scene** と **Screen** の 2 概念のみを単一スタックで扱う、Pure C# コア＋任意アダプタ構成（v2＋Fluent 標準形）のナビゲーションパッケージ（Unity `6000.6` 対応）。

## 設計方針

- 概念は **Scene** と **Screen** の 2 つだけ（タブビューやシーンレイヤーは持たない）。
- コア (`UnityKits.Navigation`) は `Task` / `ValueTask` + `IAsyncDisposable` + 素の C# `event` のみで構成し、サードパーティ・他パッケージ依存の `R3` / `VContainer` / `Debug` のみを `versionDefines` による任意アダプタとして分離している。`UniTask`・`MessagePipe` は不使用。
- 戻る入力 (`TryGoBackAsync`) は **Screen → SceneHandler → Scene Pop** の順に消費され、`UnityKits.Input` の `BackInputRouter` / `InputNavigationExtensions` とそのまま整合する。

## 収録範囲の違い（Unity UPM vs NuGet）

- **Unity UPM パッケージ (`Unity/Runtime/UnityKits.Navigation.asmdef`)**: Pure C# コア（`Scenes` / `Screens` / `Internal`）に加え、Unity 組み込みシーン読み込み（`Unity/` 配下の `UnitySceneSource` / `UnitySceneLoader` / `UnitySceneHandle` / `GameObjectScreenPresentation` 等）および Addressables 連携（`Addressables/` 配下の `AddressableSceneSource`）を単一アセンブリとして収録。
- **NuGet Pure C# コア (`src/UnityKits.Navigation/UnityKits.Navigation.csproj`)**: `Unity/Runtime/*.cs`・`Internal/*.cs`・`Scenes/*.cs`・`Screens/*.cs` のみを収録し、UnityEngine / Addressables 依存は含まない（`netstandard2.1`）。

## 必須プリコンパイル DLL（Unity 環境）

各アセンブリは `overrideReferences: true` で以下のプリコンパイル DLL を参照するため、使用するアセンブリに応じて `Assets/Plugins` 等への配置が必要。

| プリコンパイル DLL | 参照するアセンブリ |
|---|---|
| `Microsoft.Extensions.Logging.Abstractions.dll` | `UnityKits.Navigation`, `UnityKits.Navigation.VContainer` |
| `R3.dll` | `UnityKits.Navigation.R3` |
| `System.Text.Json.dll` | `UnityKits.Navigation.Debug` |

## アセンブリ構成

| アセンブリ | 配置 | 役割 | `defineConstraints` |
|---|---|---|---|
| `UnityKits.Navigation` | `Unity/Runtime/` | コア（`SceneNavigator` / `ScreenNavigator` / `NavigationBackCoordinator` / Unity・Addressables シーン読み込み） | なし |
| `UnityKits.Navigation.VContainer` | `Unity/Runtime/VContainer/` | VContainer 連携（`SceneLifetimeScope` / `ScreenLifetimeScope` / `VContainerSceneBackend` / `RegisterNavigation`） | `UNITYKITS_NAVIGATION_VCONTAINER` |
| `UnityKits.Navigation.R3` | `Unity/Runtime/R3/` | R3 購読アダプタ（`ObserveIsTransitioning` / `ObserveTransitionProgress` / `ObserveStack` / `ObserveCurrent` / `ObserveTransitionCompleted`） | `UNITYKITS_NAVIGATION_R3` |
| `UnityKits.Navigation.Debug` | `Unity/Runtime/Debug/` | `UnityKits.Debug` 連携（`ISceneNavigator.BindDebug` / `IScreenNavigator.BindDebug`、`System.Text.Json.dll` 前提） | `UNITYKITS_NAVIGATION_DEBUG` |

## 基本的な使い方（Fluent API）

```csharp
using UnityKits.Navigation;
using UnityKits.Navigation.Addressables;
using UnityKits.Navigation.Unity;
using UnityKits.Navigation.VContainer;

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
