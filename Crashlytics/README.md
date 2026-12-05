# Crashlytics

Firebase Crashlytics の取り扱いを担うパッケージ

## 概要

Crashlytics への送信を `ICrashReporter` の受け口に寄せ、アプリ側は Firebase SDK の静的 API を直接触らずに済む形にする。本体は SDK に依存せず、SDK が無い環境では無動作の `NullCrashReporter` で置き換えられる。実送信は Firebase アダプタ `UnityKits.Crashlytics.Firebase` が担い、SDK のパッケージがあるときだけ Define で有効になる。

捕捉できていない例外の収集そのものは Crashlytics SDK 側の仕事で、このパッケージは担わない。パッケージが担うのは、カスタムログ、捕捉した例外の記録、カスタムキー、ユーザー識別子、収集の有効と無効の切り替えという、アプリ側から SDK へ渡す操作の置き場所である。Unity のログ出力は `UnityLogForwarder` がカスタムログとして転送し、次回クラッシュ時のレポートに添付される。

## 入れ方

UPM で入れる。バージョンは `0.1.0`。

```json
"com.dreamingdog0529.crashlytics": "https://github.com/dreamingdog0529/UnityKits.git?path=/Crashlytics/Unity"
```

本体に依存パッケージはない。アセンブリ `UnityKits.Crashlytics` は自動参照が無効なので、使う側の asmdef から参照を足す。Firebase アダプタは `com.google.firebase.crashlytics` がある場合にだけ有効になり、自動参照される。

## 主な型

名前空間は `UnityKits.Crashlytics`。

- `ICrashReporter` — Crashlytics への送信の受け口。`Log` でカスタムログ、`RecordException` で捕捉した例外の記録、`SetCustomKey` と `SetUserId` でレポートへの付帯情報、`CollectionEnabled` と `ReportUncaughtExceptionsAsFatal` で SDK の設定を扱う
- `NullCrashReporter` — 何もしない既定の実装。検証引数の確認だけを行い、値は保持しない。`CollectionEnabled` と `ReportUncaughtExceptionsAsFatal` はメモリ上の値として保持する
- `UnityLogForwarder` — `Application.logMessageReceivedThreaded` を購読し、Unity のログ出力を `ICrashReporter.Log` へ転送する。`Dispose` で購読を止める

アダプタ側の名前空間は `UnityKits.Crashlytics.Firebase`。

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
    class UnityLogForwarder {
        +Dispose()
    }
    class FirebaseCrashlyticsReporter
    ICrashReporter <|.. NullCrashReporter
    ICrashReporter <|.. FirebaseCrashlyticsReporter
    UnityLogForwarder --> ICrashReporter
```

`UnityLogForwarder` は `ICrashReporter` へ転送し、送信の実体は差し替えられる。

## 使い方

### レポータを組み立てる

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
- `UnityLogForwarder` はエラ
...[truncated 1107 chars]