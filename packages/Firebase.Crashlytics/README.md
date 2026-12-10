# UnityKits.Firebase.Crashlytics

Firebase Crashlytics の取り扱いを担うパッケージ（Unity 6000.6 対応）。
土台の初期化は `UnityKits.Firebase.Core` が担い、本パッケージはクラッシュレポート抽象・バッファリング・初期化調停・Unity ログ連携の `DebugCrashReporter` / `UnityLogForwarder` と、各種任意アダプタを提供する。

## 設計方針

- **シンプルな単一コア `UnityKits.Firebase.Crashlytics`**: クラッシュレポート抽象・バッファリング・初期化調停・Unity 連携の `DebugCrashReporter` と `UnityLogForwarder` を単一アセンブリに統合。非同期は `ValueTask` / `Task`、状態通知は C# `event` で公開し、`UniTask` / `R3` / `VContainer` / `Firebase SDK` への必須依存を持たない。
- **起動をブロックしないバックグラウンド初期化**: `CrashlyticsCoordinator.StartInBackground()` により、アプリ起動を待たずにバックグラウンドで初期化する。
- **初期化前バッファリングと失敗時破棄**: 初期化完了前の呼び出しは `BufferedCrashReporter` に FIFO バッファし、成功時に順番通りフラッシュする。失敗時はバッファを破棄して `NullCrashReporter`（No-Op）へ切り替える。
- **成功キャッシュ・失敗時再試行**: `CrashlyticsCoordinator` は成功結果をキャッシュし、失敗時は再度の `InitializeAsync()` / `StartInBackground()` で再試行できる。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.firebasecrashlytics": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Firebase.Crashlytics/Unity"
```

必須依存として `com.dreamingdog0529.firebasecore` を使用する。

## アセンブリ構成

| アセンブリ | 配置 | 役割 / 有効化条件 |
|---|---|---|
| `UnityKits.Firebase.Crashlytics` | `Unity/Runtime/` | 本体コア＋Unity 連携として `ICrashReporter`、`BufferedCrashReporter`、`NullCrashReporter`、`CrashlyticsCoordinator`、`CrashlyticsBuilder`、`CrashReporterExtensions`、`DebugCrashReporter`、`UnityLogForwarder`、`UnityLogForwarderOptions` を収録 |
| `UnityKits.Firebase.Crashlytics.Firebase` | `Unity/Runtime/Firebase/` | Firebase SDK 連携（`com.google.firebase.crashlytics` 導入時に自動有効化） |
| `UnityKits.Firebase.Crashlytics.VContainer` | `Unity/Runtime/VContainer/` | VContainer 登録拡張（`jp.hadashikick.vcontainer` 導入時に自動有効化） |
| `UnityKits.Firebase.Crashlytics.R3` | `Unity/Runtime/R3/` | R3 購読拡張（`com.cysharp.r3` 導入時に自動有効化） |
| `UnityKits.Firebase.Crashlytics.Debug` | `Unity/Runtime/Debug/` | `UnityKits.Debug` 連携（`com.dreamingdog0529.debug` 導入時に自動有効化） |
| `UnityKits.Firebase.Crashlytics.ZLogger` | `Unity/Runtime/ZLogger/` | ZLogger 連携（`UNITYKITS_FIREBASECRASHLYTICS_ZLOGGER` 定義時に有効化） |

## 使い方

### VContainer での登録（推奨）

```csharp
using UnityKits.Firebase.Core.VContainer;
using UnityKits.Firebase.Crashlytics.VContainer;
using VContainer;
using VContainer.Unity;

public sealed class AppLifetimeScope : LifetimeScope
{
    protected override void Configure(IContainerBuilder builder)
    {
        builder.RegisterFirebaseCore();
        builder.RegisterFirebaseCrashlytics(options =>
        {
            options.BufferCapacity = 512;
            options.ReportUncaughtExceptionsAsFatal = true;
        });
    }
}
```

### レポート記録

```csharp
reporter.SetUserId("user-123");
reporter.SetCustomKey("scene", "Battle");
reporter.SetCustomKey("wave", 3);
reporter.Log("Boss phase started");
```

### 手動構築（DI なし）

```csharp
using UnityKits.Firebase.Core.App;
using UnityKits.Firebase.Crashlytics.Firebase;

var coordinator = FirebaseCrashlytics
    .CreateBuilder(FirebaseAppBackend.CreateCore().Build())
    .WithBufferCapacity(1024)
    .Build();

coordinator.StartInBackground();
```

### R3 / Debug 任意アダプタ

```csharp
// R3
coordinator.ObserveState().Subscribe(state => { /* ... */ }).AddTo(disposables);
reporter.ObserveCollectionEnabled().Subscribe(enabled => { /* ... */ }).AddTo(disposables);

// Debug
coordinator.BindDebug(signalHost).AddTo(disposables);
```
