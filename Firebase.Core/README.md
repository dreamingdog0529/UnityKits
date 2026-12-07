# UnityKits.Firebase.Core

Firebase 製品共通の非ブロッキング初期化・依存関係チェック・フェイルセーフを担う Pure C# 基盤パッケージ（Unity 6000.6 対応 / v2 + Fluent 標準形）。

## 特徴

- **外部依存ゼロの Pure C# コア（`UnityKits.Firebase.Core`）**: `noEngineReferences: true`、`autoReferenced: true`、`ValueTask` / `Task` と素の C# `event` のみで構成。`UniTask` / `R3` / `MessagePipe` への必須依存なし。
- **非ブロッキング・バックグラウンド初期化**: `StartBackgroundInitialization()` や `AutoStart()` によりアプリ起動をブロックせずバックグラウンドで初期化を進行。
- **同時呼び出し重複排除 & 成功キャッシュ**: 複数製品（Crashlytics / Analytics 等）が同時に `EnsureInitializedAsync` / `WaitUntilReadyAsync` を呼んでも初期化は 1 回だけ実行。成功後は同期完了 `ValueTask` でゼロアロケーション返却。
- **フェイルセーフ & リトライ・タイムアウト**: 例外でアプリを落とさず `FirebaseInitResult`（失敗理由・`FirebaseDependencyStatus`・試行回数・所要時間・例外）で返却。`InvalidOperationException` の設定可能リトライ、タイムアウト、呼び出し元キャンセルの分離、失敗後の再試行に対応。
- **任意アダプタ群（`versionDefines` 自動有効化）**:
  - `UnityKits.Firebase.Core.App` (`UNITYKITS_FIREBASECORE_APP`): Firebase Unity SDK 向け `FirebaseAppBackend`
  - `UnityKits.Firebase.Core.R3` (`UNITYKITS_FIREBASECORE_R3`): 未購読コスト 0 の `ObserveState` / `ObserveIsReady` / `ObserveStats` / `ObserveInitialized` / `ObserveInitializationFailed`
  - `UnityKits.Firebase.Core.VContainer` (`UNITYKITS_FIREBASECORE_VCONTAINER`): `builder.RegisterFirebaseCore()` Fluent 登録（デフォルト `AutoStart(true)` で起動非ブロッキング、SDK 不在時は自動で `FirebaseCore.Disabled` へフォールバック）
  - `UnityKits.Firebase.Core.Debug` (`UNITYKITS_FIREBASECORE_DEBUG`): `core.BindDebug(hub)` による状態・統計・直近結果の JSON スナップショット公開

## インストール

Unity Package Manager の `Packages/manifest.json` に以下を追加します。

```json
"com.dreamingdog0529.firebasecore": "https://github.com/dreamingdog0529/UnityKits.git?path=/Firebase.Core/Unity"
```

## 使い方

### Fluent Builder（直接構築）

```csharp
using System;
using UnityKits.Firebase.Core;
using UnityKits.Firebase.Core.App;

using var firebaseCore = FirebaseAppBackend
    .CreateCore()
    .WithMaxRetryAttempts(10)
    .WithRetryDelay(TimeSpan.FromMilliseconds(500))
    .WithTimeout(TimeSpan.FromSeconds(30))
    .AutoStart() // アプリ起動をブロックせずバックグラウンドで初期化開始
    .OnInitialized(result => /* 完了通知 */)
    .OnInitializationFailed(result => /* 失敗通知 */)
    .Build();

// 他製品からの待機
var result = await firebaseCore.EnsureInitializedAsync(cancellationToken);
if (result.IsSuccess)
{
    // Firebase 製品を安全に利用可能
}

// 準備完了時のみ実行（失敗時はフェイルセーフでスキップ）
await firebaseCore.ExecuteWhenReadyAsync(() => /* ... */, cancellationToken);
```

### VContainer

```csharp
using UnityKits.Firebase.Core.VContainer;
using VContainer;

// SDK がある場合は FirebaseAppBackend、無い場合は自動で FirebaseCore.Disabled へフォールバック
// デフォルトで AutoStart(true) のため、エントリポイント起動時に非ブロッキングで開始される
builder.RegisterFirebaseCore()
    .WithMaxRetryAttempts(10)
    .WithTimeout(TimeSpan.FromSeconds(30));

// Editor 等で明示的に無効化する場合
builder.RegisterDisabledFirebaseCore();
```

### R3 / Debug アダプタ

```csharp
using R3;
using UnityKits.Firebase.Core;
using UnityKits.Firebase.Core.Debug;

firebaseCore.ObserveIsReady().Subscribe(isReady => /* ... */).AddTo(disposables);
firebaseCore.BindDebug(debugHub).AddTo(disposables);
```
