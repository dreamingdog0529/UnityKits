# Firebase Core

Firebase の初期化を担う共通基盤パッケージ

## 概要

Firebase 製品パッケージ（UnityKits.Firebase.Crashlytics など）が共通で使う、FirebaseApp の依存関係チェックと初期化の置き場所。依存関係の確認と修復はこのパッケージが実行する。成功した結果はキャッシュし、失敗した場合は次の呼び出しで再試行する。各製品パッケージが個別に呼び合うことはない。

初期化は Fail-Safe で、失敗しても例外にならず、成否が bool で返る。初期化の完了を待つかどうかは呼び出し側が決める。待機はキャンセルできるが、裏で進む初期化自体はキャンセルされずに完了する。

## 入れ方

UPM で入れる。バージョンは `0.1.0`。

```json
"com.dreamingdog0529.firebasecore": "https://github.com/dreamingdog0529/UnityKits.git?path=/Firebase.Core/Unity"
```

本体は UniTask に依存する。アセンブリ `UnityKits.Firebase.Core` は自動参照が無効なので、使う側の asmdef から参照を足す。実初期化を行うアダプタ `UnityKits.Firebase.Core.App` は `com.google.firebase.app` がある場合にだけ有効になり、自動参照される。VContainer 向けの登録拡張は任意アダプタで、VContainer がある場合にだけ有効になる。

## 主な型

名前空間は `UnityKits.Firebase.Core`。

- `IFirebaseCoreInitializer` — 初期化の受け口。`EnsureInitializedAsync` は同時に呼ばれても初期化を1回だけ実行し、成否を `UniTask<bool>` で返す。成功後は結果を保持し、失敗した場合は次の呼び出しで再試行する
- `NullFirebaseCoreInitializer` — 初期化を行わない実装。`EnsureInitializedAsync` は常に false を返す。Editor で Firebase を使わない場合の切り替え先
- `FirebaseCoreInitializer` — アダプタ側の実装。`FirebaseApp.CheckAndFixDependenciesAsync` で依存関係の確認と修復を行い、解決できた場合に FirebaseApp を用意する

VContainer 向けの名前空間は `UnityKits.Firebase.Core.VContainer`。

- `FirebaseCoreContainerExtensions` — `RegisterFirebaseCore` が `FirebaseCoreInitializer` を、`RegisterNullFirebaseCore` が `NullFirebaseCoreInitializer` を、それぞれ `IFirebaseCoreInitializer` として登録する。Firebase App の SDK が無い環境では、`RegisterFirebaseCore` も `NullFirebaseCoreInitializer` の登録へフォールバックする

## 型の関係

```mermaid
classDiagram
    class IFirebaseCoreInitializer {
        +EnsureInitializedAsync(cancellationToken) UniTask~bool~
    }
    class NullFirebaseCoreInitializer {
        +Instance NullFirebaseCoreInitializer
    }
    class FirebaseCoreInitializer
    class FirebaseCoreContainerExtensions {
        +RegisterFirebaseCore(builder)
        +RegisterNullFirebaseCore(builder)
    }
    IFirebaseCoreInitializer <|.. NullFirebaseCoreInitializer
    IFirebaseCoreInitializer <|.. FirebaseCoreInitializer
    FirebaseCoreContainerExtensions ..> IFirebaseCoreInitializer
```

## 使い方

### 初期化する

```csharp
IFirebaseCoreInitializer core = new FirebaseCoreInitializer();
bool initialized = await core.EnsureInitializedAsync();
```

複数箇所から同時に呼ばれても、依存関係の確認は1回だけが実行され、全員が同じ結果を受け取る。成功後は確認を再実行しない。失敗した場合は、次の呼び出しで再試行される。

### VContainer で登録する

アプリ側の LifetimeScope で明示的に登録する。各製品パッケージは Core を重複登録しない。

```csharp
protected override void Configure(IContainerBuilder builder)
{
    builder.RegisterFirebaseCore();
    builder.RegisterFirebaseCrashlytics();
}
```

Editor で Firebase を使わない場合は、代わりに Null へ切り替える。

```csharp
    builder.RegisterNullFirebaseCore();
```

Firebase App の SDK が無い環境では、`RegisterFirebaseCore` が自動で Null へフォールバックするため、同じ登録コードのままビルドできる。

## 振る舞い

テストで固定している契約。

- `EnsureInitializedAsync` は、依存関係を解決できない場合と確認自体が失敗した場合は例外を投げず、false を返す。失敗の内容はエラーログに出る
- 初期化の実行は同時には1回だけ。成功した結果は保持され、失敗した結果は保持されない。待機側のキャンセルは `OperationCanceledException` として伝わるが、初期化自体は裏で完了する
- `NullFirebaseCoreInitializer` は初期化を一切行わず、常に false を返す。そのため、Core に依存する製品は無動作になる

## ホスト側の作業

パッケージの外で用意するもの。

- Firebase プロジェクトの作成
- `google-services.json` と `GoogleService-Info.plist` の配置
- Firebase App の SDK パッケージの導入
- `IFirebaseCoreInitializer` の登録（VContainer の場合は `RegisterFirebaseCore`）
