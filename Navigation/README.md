# UnityKits.Navigation

シーン遷移とシーン内の画面遷移を単一スタックで扱う Unity パッケージ。

## 概要

- 概念は **Scene** と **Screen** の 2 つだけ。シーン側は単一スタックのみでレイヤーを持たない。
- 戻る入力 (`TryGoBackAsync`) は **Screen → SceneHandler → Scene Pop** の順に処理される。
- シーン読み込み基盤 (`SceneSource` / `ISceneLoader` / `SceneLoader` / `SceneHandle`) をナビゲーション層から分離しており、将来のシーン分割読み込み（加算サブシーン・チャンク）を同じロード窓口と VContainer スコープ注入ゲートの上で安全に共存させられる。
- 状態変化の公開は R3 の `ReadOnlyReactiveProperty`、ログ出力は `Microsoft.Extensions.Logging` の `ILogger` で任意注入する。

## アセンブリ構成

- `UnityKits.Navigation` — シーン読み込み基盤・シーンナビゲーション・スクリーンナビゲーションの全コア機能（名前空間: `UnityKits.Navigation`）
- `UnityKits.Navigation.Addressables` — `com.unity.addressables` 導入時のみ有効になる任意アダプタ（`AddressableSceneSource`、名前空間: `UnityKits.Navigation.Addressables`）
- `UnityKits.Navigation.Debug` — `UnityKits.Debug` 連携アダプタ（`NavigationDebugExtensions.BindDebug`）

## シーン読み込み基盤（分割読み込み対応の土台）

- `SceneSource` — シーンの読み込み元を表す抽象基底。組み込みシーンは `SceneSource.FromPath(path)` (`BuiltinSceneSource`)、Addressables は `AddressableSceneSource` を使う。
- `SceneLoadOptions` — `LocalPhysicsMode`、`Priority`、`ParentScope`、`Installer` をまとめるオプション構造体。
- `ISceneLoader` / `SceneLoader` — 安全な加算ロード窓口（既定共有インスタンス: `SceneLoader.Shared`）。`ParentScope` または `Installer` 指定時のみ内部の `SceneScopeGate` で VContainer 静的キューを直列化し、未指定時はロックなしで並列ロードできる。キャンセル時は裏で完了したシーンを自動アンロードしてリークを防ぐ。
- `SceneHandle` — `IUniTaskAsyncDisposable` を実装するロード済みシーンハンドル。`UnloadAsync()` / `DisposeAsync()` は冪等で、解放失敗時は再試行可能。

## シーン層

- `ISceneNavigator` / `SceneNavigator` — 単一スタックのシーン遷移コントローラ。`Count` / `CanGoBack` / `Current` / `Stack` / `IsTransitioning` / `TransitionProgress` と、`PushAsync` / `ReplaceAsync` / `ResetAsync` / `PopAsync` / `TryPopAsync` / `TrimHistoryAsync` / `TryGoBackAsync` を提供する。
- `SceneHandler` / `SceneHandler<TState>` — シーンのライフサイクル (`OnEnterAsync`, `OnExitAsync`, `OnBackAsync`, `CaptureState`) を担う基底。
- `SceneLifetimeScope` / `SceneLifetimeScope<THandler>` — シーンの VContainer スコープ基底。`RegisterScreens`（自スコープを親として明示紐づけ）、`RegisterScreenNavigator`、および退場時に自動 `await` される `RegisterAsyncCleanup` を備える。
- `NavigationMode` (`Push`, `Replace`, `Reset`, `Back`) / `BackHandling` (`Propagate`, `Handled`) / `SceneEnterContext` / `SceneExitContext` / `SceneLoadException`

## スクリーン層

- `IScreenNavigator` / `ScreenNavigator` — シーン内の画面スタックコントローラ（`IUniTaskAsyncDisposable`）。`ISceneNavigator` と対称な `Count` / `CanGoBack` / `Current` / `Stack` / `PushAsync` / `ReplaceAsync` / `ResetAsync` / `PopAsync` / `TryPopAsync` / `TrimHistoryAsync` / `TryGoBackAsync` に加え、結果付き呼び出し `CallAsync` を提供する。
- `ScreenRoute` / `ScreenRoute<TResult>` — 画面識別と起動引数・結果型の契約。
- `Screen` / `Screen<TRoute>` / `Screen<TRoute, TResult>` — `OnEnterAsync`, `OnActivateAsync`, `OnDeactivateAsync`, `OnExitAsync`, `OnBackAsync`, `CaptureState` と `LowerScreenPolicy` (`KeepVisible`, `Hide`, `Release`) を担う基底。
- `ScreenResult<TResult>` — 値等価な結果構造体 (`HasValue`, `Value`, `TryGetValue`, `GetValueOrDefault`)。
- `ScreenRegistration` / `ScreenLifetimeScope` / `ScreenLifetimeScope<TRoute, TScreen>` / `IScreenPresentation` / `GameObjectScreenPresentation`
