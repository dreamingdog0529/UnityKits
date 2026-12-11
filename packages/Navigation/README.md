# UnityKits.Navigation

**Scene** と **Screen** の 2 概念のみを単一スタックで扱うナビゲーションパッケージ。Pure C# コアの上に Unity 6000.6 アダプタと Godot 4 .NET アダプタを備える。

## 設計方針

- 概念は **Scene** と **Screen** の 2 つだけに限定し、タブビューやシーンレイヤーは持たない。
- コア `UnityKits.Navigation` は `Task`・`ValueTask`・`IAsyncDisposable`・素の C# `event` のみで構成し、他パッケージ依存の `R3`・`VContainer`・`Debug` を `versionDefines` による任意アダプタとして分離している。`UniTask` と `MessagePipe` は不使用。
- 戻る入力の `TryGoBackAsync` は **Screen → SceneHandler → Scene Pop** の順に消費され、`UnityKits.Input` の `BackInputRouter` および `InputNavigationExtensions` とそのまま整合する。

## パッケージ構成

| レイヤ | プロジェクト / パッケージ | 役割 |
| --- | --- | --- |
| Pure C# コア | `packages/Navigation/src/UnityKits.Navigation/UnityKits.Navigation.csproj` | `netstandard2.1` 向けのエンジン非依存コア。`Scenes`・`Screens`・`Internal` のみを収録 |
| Pure C# R3 アダプタ | `packages/Navigation/src/UnityKits.Navigation.R3/UnityKits.Navigation.R3.csproj` | Pure C# 向けの R3 購読アダプタ |
| Unity アダプタ | `packages/Navigation/Unity/` | Unity 6000.6 向け UPM パッケージ。Pure C# コアに Unity 組み込みシーン読み込みと Addressables 連携を統合 |
| Godot アダプタ | `packages/Navigation/Godot/UnityKits.Navigation.Godot.csproj` | Godot 4 .NET 向けアダプタ。`GodotSceneBackend`・`PackedSceneSource`・`GodotSceneHandle`・`IGodotSceneContent`・`CanvasItemScreenPresentation` を提供 |

## 導入

### Unity UPM

`Packages/manifest.json` に Git URL を追加する。

```json
"com.dreamingdog0529.navigation": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Navigation/Unity"
```

### Godot 4 .NET

Godot プロジェクトの `.csproj` から `UnityKits.Navigation.Godot.csproj` を参照する。ビルド時にリポジトリ直下の `.local-feed` へ NuGet パッケージも生成されるため、ローカルフィード経由でも導入できる。

```xml
<ItemGroup>
  <ProjectReference Include="path/to/packages/Navigation/Godot/UnityKits.Navigation.Godot.csproj" />
</ItemGroup>
```

## Unity 環境の必須プリコンパイル DLL

Unity アセンブリは `overrideReferences: true` で以下のプリコンパイル DLL を参照するため、使用するアセンブリに応じて `Assets/Plugins` 等への配置が必要。

| プリコンパイル DLL | 参照するアセンブリ |
| --- | --- |
| `Microsoft.Extensions.Logging.Abstractions.dll` | `UnityKits.Navigation`, `UnityKits.Navigation.VContainer` |
| `R3.dll` | `UnityKits.Navigation.R3` |
| `System.Text.Json.dll` | `UnityKits.Navigation.Debug` |

## Unity アセンブリ構成

| アセンブリ | 配置 | 役割 | `defineConstraints` |
| --- | --- | --- | --- |
| `UnityKits.Navigation` | `Unity/Runtime/` | `SceneNavigator`・`ScreenNavigator`・`NavigationBackCoordinator` と Unity・Addressables シーン読み込みを統合したコア | なし |
| `UnityKits.Navigation.VContainer` | `Unity/Runtime/VContainer/` | VContainer 連携。`SceneLifetimeScope`・`ScreenLifetimeScope`・`VContainerSceneBackend`・`RegisterNavigation` を提供 | `UNITYKITS_NAVIGATION_VCONTAINER` |
| `UnityKits.Navigation.R3` | `Unity/Runtime/R3/` | R3 購読アダプタ。遷移状態やスタック変化の Observable を提供 | `UNITYKITS_NAVIGATION_R3` |
| `UnityKits.Navigation.Debug` | `Unity/Runtime/Debug/` | `UnityKits.Debug` 連携。`ISceneNavigator.BindDebug` と `IScreenNavigator.BindDebug` を提供 | `UNITYKITS_NAVIGATION_DEBUG` |

## 基本的な使い方

### Unity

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

### Godot

`GodotSceneBackend` にコンテナ `Node` を渡し、`PackedSceneSource` で `.tscn` パスまたは `PackedScene` を指定してシーンを遷移する。画面表示制御には `CanvasItemScreenPresentation` を使用する。

```csharp
using Godot;
using UnityKits.Navigation;
using UnityKits.Navigation.Godot;

var backend = new GodotSceneBackend(sceneContainer);
using var sceneNav = SceneNavigator.Create(backend).Build();

var title = new PackedSceneSource("res://Scenes/Title.tscn");
var detail = new PackedSceneSource("res://Scenes/Detail.tscn");

await sceneNav.PushAsync(title);
await sceneNav.PushAsync(detail);
await sceneNav.PopAsync();

// CanvasItem ベースのスクリーン表示制御
var presentation = new CanvasItemScreenPresentation(screenRoot, inputBlocker);
await presentation.ShowAsync();
presentation.SetInputBlocked(true);
```

## 戻る入力の連携

- `SceneNavigator.TryGoBackAsync(ct)` は現在シーンに紐づく `IScreenNavigator.TryGoBackAsync(ct)` を最優先で呼び、未消費の場合のみ `SceneHandler.OnBackAsync(ct)` からシーン `Pop` へフォールバックする。
- `NavigationBackCoordinator.TryGoBackAsync(screenNav, sceneNav, ct)` および `UnityKits.Input.Navigation` の `BindBackNavigation(screenNav, sceneNav)` でも画面優先からシーン側の順で動作する。
