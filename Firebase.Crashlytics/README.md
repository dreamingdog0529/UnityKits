# Crashlytics

Firebase Crashlytics の取り扱いを担うパッケージ

## 概要

Crashlytics への送信を `ICrashReporter` の受け口に寄せ、アプリ側は Firebase SDK の静的 API を直接触らずに済む形にする。本体は SDK に依存せず、SDK が無い環境では無動作の `NullCrashReporter` で置き換えられる。実送信は Firebase アダプタ `UnityKits.Crashlytics.Firebase` が担い、SDK のパッケージがあるときだけ Define で有効になる。FirebaseApp の初期化もアダプタが担い、ホストは初期化の入口を呼ぶだけで依存関係の確認からレポーターの用意までが済む。

捕捉できていない例外の収集そのものは Crashlytics SDK 側の仕事で、このパッケージは担わない。パッケージが担うのは、カスタムログ、捕捉した例外の記録、カスタムキー、ユーザー識別子、収集の有効と無効の切り替えという、アプリ側から SDK へ渡す操作の置き場所である。Unity のログ出力は `UnityLogForwarder` がカスタムログとして転送し、次回クラッシュ時のレポートに添付される。

## 入れ方

UPM で入れる。バージョンは `0.2.0`。

```json
"com.dreamingdog0529.crashlytics": "https://github.com/dreamingdog0529/UnityKits.git?path=/Crashlytics/Unity"
```

本体に依存パッケージはない。アセンブリ `UnityKits.Crashlytics` は自動参照が無効なので、使う側の asmdef から参照を足す。Firebase アダプタは `com.google.firebase.crashlytics` がある場合にだけ有効になり、自動参照される。アダプタの初期化は UniTask を使うため、ホスト側に UniTask が必要になる。

## 主な型

名前空間は `UnityKits.Crashlytics`。

- `ICrashReporter` — Crashlytics への送信の受け口。`Log` でカスタムログ、`RecordException` で捕捉した例外の記録、`SetCustomKey` と `SetUserId` でレポートへの付帯情報、`CollectionEnabled` と `ReportUncaughtExceptionsAsFatal` で SDK の設定を扱う
- `NullCrashReporter` — 何もしない既定の実装。検証引数の確認だけを行い、値は保持しない。`CollectionEnabled` と `ReportUncaughtExceptionsAsFatal` はメモリ上の値として保持する
- `SwitchableCrashReporter` — 委譲先を差し替えられる `ICrashReporter` 実装。初期状態では `NullCrashReporter` へ委譲し、`SwitchTo` で実体へ切り替える
- `CrashlyticsInitializationResult` — 初期化の結果。成否を示す `IsInitialized` と、使うレポーターを示す `Reporter` を持つ。失敗時も `Reporter` は `NullCrashReporter` になり、null にはならない
- `UnityLogForwarder` — `Application.logMessageReceivedThreaded` を購読し、Unity のログ出力を `ICrashReporter.Log` へ転送する。`Dispose` で購読を止める

アダプタ側の名前空間は `UnityKits.Crashlytics.Firebase`。

- `FirebaseCrashlytics` — 初期化の入口。`InitializeAsync` が依存関係の確認と修復、FirebaseApp の用意、レポーターの用意を行い、結果を `UniTask<CrashlyticsInitializationResult>` で返す
- `FirebaseCrashlyticsReporter` — Firebase SDK の `Crashlytics` 静的 API へ委譲する `ICrashReporter` 実装。`RecordException` は SDK の `LogException` に対応する

## 型の関係

```mermaid
classDiagram
    class ICrashReporter {
        +CollectionEnabled bool
        +ReportUncaughtExceptionsAsFatal bool
        +Log(message)
        +RecordException(exception)
        +SetCustomKey(key, value)
        +SetUserId(userId)
    }
    class NullCrashReporter {
        +Instance NullCrashReporter
    }
    class SwitchableCrashReporter {
        +SwitchTo(reporter)
    }
    class CrashlyticsInitializationResult {
        +IsInitialized bool
        +Reporter ICrashReporter
    }
    class UnityLogForwarder {
        +Dispose()
    }
    class FirebaseCrashlytics {
        +InitializeAsync() UniTask~CrashlyticsInitializationResult~
    }
    class FirebaseCrashlyticsReporter
    ICrashReporter <|.. NullCrashReporter
    ICrashReporter <|.. SwitchableCrashReporter
    ICrashReporter <|.. FirebaseCrashlyticsReporter
    SwitchableCrashReporter --> ICrashReporter
    CrashlyticsInitializationResult --> ICrashReporter
    FirebaseCrashlytics ..> CrashlyticsInitializationResult
    UnityLogForwarder --> ICrashReporter
```

`UnityLogForwarder` は `ICrashReporter` へ転送し、送信の実体は差し替えられる。

## 使い方

### 初期化する

```csharp
CrashlyticsInitializationResult result = await FirebaseCrashlytics.InitializeAsync();
ICrashReporter reporter = result.Reporter;
```

初期化は、依存関係の確認と修復、FirebaseApp の用意、`ReportUncaughtExceptionsAsFatal` の有効化までを行う。依存関係を解決できない場合は例外にならず、`IsInitialized` が false で `Reporter` が `NullCrashReporter` の結果が返るため、アプリは送信なしで起動を続けられる。

### 初期化の完了前からログを転送する

起動直後のログも転送したい場合は、先に切り替え式のレポーターで転送を始めておき、初期化が済んだら実体へ切り替える。

```csharp
var reporter = new SwitchableCrashReporter();
var forwarder = new UnityLogForwarder(reporter);

CrashlyticsInitializationResult result = await FirebaseCrashlytics.InitializeAsync();
if (result.IsInitialized)
    reporter.SwitchTo(result.Reporter);
```

### レポータを直接組み立てる

```csharp
ICrashReporter reporter = new FirebaseCrashlyticsReporter();
reporter.ReportUncaughtExceptionsAsFatal = true;
reporter.SetUserId("user-1234");
reporter.SetCustomKey("stage", "title");
```

SDK が無い環境では `NullCrashReporter.Instance` に差し替える。呼び出し側のコードは変わらない。

### Unity のログを転送する

```csharp
var forwarder = new UnityLogForwarder(reporter);
```

生成した時点で購読が始まる。止めるときは `Dispose` する。寿命はホストが持ち、アプリ全体で使う場合は起動直後に生成して保持し続ける。

### 捕捉した例外を記録する

```csharp
try
{
    LoadStage();
}
catch (Exception exception)
{
    reporter.RecordException(exception);
}
```

捕捉できていない例外は SDK が自動で収集するため、ここで扱う必要はない。

## 振る舞い

テストで固定している契約。

- `Log`、`RecordException`、`SetCustomKey` の引数に null を渡すと、どの実装でも `ArgumentNullException` になる。`SetUserId` の null は識別子の解除として扱い、例外にならない
- `NullCrashReporter` は送信を一切行わない。`CollectionEnabled` の既定値は true
- `UnityLogForwarder` は全てのログ出力をカスタムログとして転送する。エラーの種別でスタックトレースがある場合は、スタックトレースも続けて転送する。転送に失敗しても例外を投げない
- `FirebaseCrashlytics.InitializeAsync` は、依存関係を解決できない場合と確認自体が失敗した場合は例外を投げず、`IsInitialized` が false で `Reporter` が `NullCrashReporter` の結果を返す。失敗の内容はエラーログに出る。キャンセルは `OperationCanceledException` として伝わる
- 初期化が成功した場合、レポーターの `ReportUncaughtExceptionsAsFatal` は true に設定される
- `SwitchableCrashReporter` は初期状態では `NullCrashReporter` へ委譲する。切り替え前に代入した設定は切り替え先へ引き継がれ、代入していない設定は切り替え先の値を変えない

## ホスト側の作業

パッケージの外で用意するもの。

- Firebase プロジェクトの作成
- `google-services.json` と `GoogleService-Info.plist` の配置
- Firebase App と Crashlytics の SDK パッケージの導入
- `ICrashReporter` の登録先の用意と、`UnityLogForwarder` の寿命の保持

FirebaseApp の初期化はパッケージ側が担うため、ホスト側で行う必要はない。