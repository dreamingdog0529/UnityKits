# UnityKits.Firebase.Crashlytics

Firebase Crashlytics の取り扱いを担うパッケージ。土台の初期化は UnityKits.Firebase.Core が担い、このパッケージはクラッシュレポートの送信に集中する。

このパッケージは単体で導入するもので、ほかの UnityKits 製品への依存はない。バージョンは `0.3.0`。

## 入れ方

UPM の Git URL で入れる。

```json
{
  "dependencies": {
    "com.dreamingdog0529.firebasecore": "https://github.com/dreamingdog0529/UnityKits.git?path=/Firebase.Core/Unity",
    "com.dreamingdog0529.firebasecrashlytics": "https://github.com/dreamingdog0529/UnityKits.git?path=/Firebase.Crashlytics/Unity"
  }
}
```

コアのアセンブリは依存を持たない。Firebase 向けの実装は、Firebase SDK for Unity の Crashlytics パッケージが入っているときだけ読み込まれる。VContainer 向けの登録も、VContainer が入っているときだけ読み込まれる任意のアダプタとして用意する。SDK が無い環境でも、コアと Null / Debug の実装だけでビルドが通る。

## 主な型

コア側に置く型。

- `ICrashReporter` — レポーターの表面。ログ、例外、カスタムキー、ユーザー ID の送信と、収集の有効・無効などの設定を持つ
- `NullCrashReporter` — 何もしない実装。引数の検証だけは行う
- `DebugCrashReporter` — 送信せずコンソールへ出す実装。Editor や開発中の確認用で、設定はメモリ上に保持する
- `SwitchableCrashReporter` — 送り先を差し替えられる実装。差し替え前は呼び出しを検証してからバッファに溜め、差し替え時に順番どおり流す
- `UnityLogForwarder` — `Application.logMessageReceivedThreaded` を購読し、Unity のログを `ICrashReporter` へ転送する

Firebase 向けのアダプタ側に置く型。

- `FirebaseCrashlyticsReporter` — Crashlytics の SDK を直接呼ぶ実装
- `FirebaseCrashlytics` — 初期化の入口。`UnityKits.Firebase.Core` の初期化を待ち、成否で送り先を切り替えて結果を `UniTask<bool>` で返す

ZLogger 向けのアダプタ側に置く型。

- `CrashlyticsLogProcessor` — ZLogger の `IAsyncLogProcessor` 実装。Warning 以上のログと例外を `ICrashReporter` へ自動で転送する

VContainer 向けのアダプタ側に置く型。

- `CrashlyticsContainerExtensions` — `RegisterFirebaseCrashlytics` が登録をまとめる拡張メソッド
- `CrashlyticsOptions` — 登録時の切り替え。`Enabled` と、無効時にコンソールへ出すかを決める `LogToConsoleWhenDisabled` を持つ

```mermaid
classDiagram
    class ICrashReporter {
        <<interface>>
        +Log(message)
        +RecordException(exception)
        +SetCustomKey(key, value)
        +SetUserId(userId)
    }
    class NullCrashReporter
    class DebugCrashReporter
    class SwitchableCrashReporter {
        +SwitchTo(reporter)
    }
    class FirebaseCrashlyticsReporter
    class FirebaseCrashlytics {
        +InitializeAsync(coreInitializer, reporter) UniTask~bool~
    }
    class IFirebaseCoreInitializer {
        <<interface>>
        +EnsureInitializedAsync() UniTask~bool~
    }
    ICrashReporter <|.. NullCrashReporter
    ICrashReporter <|.. DebugCrashReporter
    ICrashReporter <|.. SwitchableCrashReporter
    ICrashReporter <|.. FirebaseCrashlyticsReporter
    SwitchableCrashReporter o--> ICrashReporter
    FirebaseCrashlytics ..> IFirebaseCoreInitializer
    FirebaseCrashlytics ..> SwitchableCrashReporter
    FirebaseCrashlytics ..> FirebaseCrashlyticsReporter
```

## 使い方

### VContainer で入れる場合

土台と Crashlytics の登録を LifetimeScope に書く。初期化はエントリー・ポイントが裏で始め、起動を待たせない。

```csharp
using UnityKits.Firebase.Core.VContainer;
using UnityKits.Firebase.Crashlytics.VContainer;
using VContainer;
using VContainer.Unity;

public sealed class RootLifetimeScope : LifetimeScope
{
    protected override void Configure(IContainerBuilder builder)
    {
        // 土台の初期化はアプリ側が明示的に登録する。製品パッケージは重ねて登録しない
        builder.RegisterFirebaseCore();
        // Crashlytics の登録はこの1行に閉じる
        builder.RegisterFirebaseCrashlytics();
    }
}
```

Editor では既定で無効になり、レポートは `DebugCrashReporter` 経由でコンソールへ出る。実機では既定で有効になる。切り替えは `CrashlyticsOptions` で行い、業務コードに `#if UNITY_EDITOR` は書かない。

```csharp
builder.RegisterFirebaseCrashlytics(options =>
{
    options.Enabled = true;
    options.LogToConsoleWhenDisabled = false;
});
```

### ZLogger から転送する場合

業務コードが `ILogger<T>` で出したログは、`CrashlyticsLogProcessor` を ZLogger へ登録すると Warning 以上と例外が自動で届く。ZLogger は UPM パッケージではなく NuGetForUnity で導入する DLL のため、他のアダプタと違って自動では有効化されない。使う場合は、NuGetForUnity で ZLogger と Microsoft.Extensions.Logging.Abstractions を導入したうえで、Scripting Define Symbols に `UNITYKITS_FIREBASECRASHLYTICS_ZLOGGER` を追加する。

```csharp
using Microsoft.Extensions.Logging;
using UnityKits.Firebase.Crashlytics;
using UnityKits.Firebase.Crashlytics.ZLogger;
using ZLogger;

public static class LoggingSetup
{
    public static ILoggerFactory CreateLoggerFactory(ICrashReporter reporter)
    {
        // Processor が Warning 以上と例外を ICrashReporter へ転送する
        return LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddZLoggerLogProcessor(new CrashlyticsLogProcessor(reporter));
        });
    }
}
```

`UnityLogForwarder` との棲み分けは、Unity のログは `UnityLogForwarder`、ILogger のログは `CrashlyticsLogProcessor` が担う形にする。ZLogger の出力先に Unity のコンソールを選ぶと、同じ内容が両方の経路で届いて二重送信になるため、その場合は `UnityLogForwarder` を使わない。

### 手で組み立てる場合

推奨はパターン A で、初期化を裏で走らせて完了を待たない。初期化前に呼ばれた分は `SwitchableCrashReporter` がバッファに溜め、初期化が終わった時点でまとめて流れる。失敗した場合はバッファを破棄し、以後は無動作になる。

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityKits.Firebase.Core;
using UnityKits.Firebase.Crashlytics;
using UnityKits.Firebase.Crashlytics.Firebase;

public static class CrashReporting
{
    public static void Start()
    {
        // アプリ全体で共有するレポーター。初期化が終わるまで呼び出しはバッファに溜まる
        SwitchableCrashReporter reporter = new SwitchableCrashReporter();
        ICrashReporter crashReporter = reporter;

        // Unity のログもレポートへ流す。購読は生成時に始まり、Dispose で止まる
        UnityLogForwarder forwarder = new UnityLogForwarder(crashReporter);

        // 初期化は裏で走らせる。失敗しても例外は出ず、アプリの起動は止まらない
        FirebaseCrashlytics.InitializeAsync(new FirebaseCoreInitializer(), reporter, CancellationToken.None).Forget();
    }
}
```

初期化の完了を待ちたい場合は `InitializeAsync` を await する。結果は bool で返り、例外は投げない。キャンセルだけは `OperationCanceledException` として伝播し、その場合はレポーターは切り替わらずバッファを保持し続ける。

初期化を差し止めたい場合は、土台に `NullFirebaseCoreInitializer` を渡す。初期化は常に失敗として扱われ、Crashlytics は無動作になる。

```csharp
// Editor などで Firebase を使わないときの組み立て
FirebaseCrashlytics.InitializeAsync(NullFirebaseCoreInitializer.Instance, reporter).Forget();
```

## 振る舞い

- 初期化前の `Log`、`RecordException`、`SetCustomKey`、`SetUserId` は、引数を検証してからバッファに溜まる。上限は 1,024 件で、超えた分は古いものから捨てる。設定の代入は切り替え先へ引き継ぐ
- 初期化に成功すると、バッファの内容が順番どおり `FirebaseCrashlyticsReporter` へ流れ、`ReportUncaughtExceptionsAsFatal` は有効になる
- 初期化に失敗すると、送り先は `NullCrashReporter` になり、バッファは破棄される。以後の呼び出しは何もしない
- `UnityLogForwarder` は転送中のログを拾い直さないため、`DebugCrashReporter` と組み合わせてもループにはならない。ただし `DebugCrashReporter` がコンソールへ出した内容は転送されない

## 0.2.0 からの移行

- パッケージは UnityKits.Crashlytics から UnityKits.Firebase.Crashlytics へ改名した。名前空間とアセンブリ名も同じ形に変わる
- `CrashlyticsInitializationResult` は廃止した。`FirebaseCrashlytics.InitializeAsync` は土台の初期化と `SwitchableCrashReporter` を引数に取り、結果を `UniTask<bool>` で返す
- 初期化前の呼び出しは捨てられず、バッファに溜まるようになった

## ホスト側の作業

Firebase 側の初期化そのものは UnityKits.Firebase.Core が担うため、そちらの README にある作業が前提になる。Crashlytics 固有の作業は次のとおり。

1. Firebase コンソールで Crashlytics を有効化する
2. Firebase SDK for Unity の Crashlytics パッケージを取り込む
