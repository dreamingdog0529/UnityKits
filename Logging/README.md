# Logging

ログの出力側を担うパッケージ

## 概要

ログの実装側。ZLogger によるファイルやコンソールへの出力、カテゴリ別の動的レベル切り替え、直近ログのリングバッファを担う。各ライブラリは Logging に依存せず、Microsoft.Extensions.Logging の `ILogger<T>` をコンストラクタ注入で受け取って直接ログを出す。ホストが `ILoggerFactory` を差し込んだときだけ出力され、何も差し込まなければ Unity 側も .NET 側も無出力になる。

## できること

- MEL の `ILoggingBuilder` へローリングファイル出力・リングバッファ・動的レベルフィルタを追加する
- 全体の最小レベルとカテゴリ接頭辞ごとの上書きを実行時に切り替える
- 直近ログをリングバッファに保持し、購読とスナップショット取得で読み返す
- ローリングファイルの合計容量を上限内に保つ

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.logging": "https://github.com/dreamingdog0529/UnityKits.git?path=/Logging/Unity"
```

ファイル出力には NuGet の ZLogger などを使うため、導入先では NuGetForUnity で対象パッケージを入れておく前提。対象は ZLogger 2.6.2、Microsoft.Extensions.Logging 8.0.0、Microsoft.Extensions.DependencyInjection 8.0.0 など。Unity コンソールへの出力を足す場合は、ビルダーの構成で `AddZLoggerUnityDebug` を追加する。

## 主な型

### UnityKits.Logging

名前空間は `UnityKits.Logging`。

- `UnityKitsLoggingBuilderExtensions` — MEL の `ILoggingBuilder` に対する拡張メソッド群。`AddRollingFile`、`AddLogBuffer`、`AddLogLevelFilter` を提供する
- `RollingFileLoggerOptions` — ローリングファイル出力の設定。出力先ディレクトリ `LogDirectory` と保持容量上限 `MaxTotalBytes` を持ち、上限の既定は `DefaultMaxTotalBytes` の 32 MiB
- `LogLevelFilter` — 実行時のレベルフィルタ。`MinimumLevel` とカテゴリ接頭辞ごとの上書きを管理し、変更時に `Changed` を流す
- `LogBuffer` — 直近ログのリングバッファ。容量の既定は `DefaultCapacity` の 512。追加時に `Added`、消去時に `Cleared` を流し、`GetSnapshot` で読み取り専用スナップショットを返す
- `LogEntry` — バッファに残る 1 件のログ。タイムスタンプ、レベル、カテゴリ、メッセージ、`Exception` を保持する

### UnityKits.Logging.VContainer

VContainer がある場合だけ有効になる任意アダプタで、名前空間は `UnityKits.Logging`。Logging 本体は VContainer に依存しない。

- `LoggingOptions` — `RegisterLogging` へ渡す設定。初期最小レベル、バッファ容量、ローリングファイル設定、追加のビルダー構成を持つ
- `LoggingVContainerExtensions` — `IContainerBuilder.RegisterLogging` を提供する拡張クラス

### MEL との対応

土台は Microsoft.Extensions.Logging で、自前型は MEL に無い役割だけを担う。

- `UnityKitsLoggingBuilderExtensions` は MEL 標準の `LoggerFactory.Create` の中でプロバイダとフィルタを合成するための拡張である
- `LogLevelFilter` は MEL の静的な `LoggerFilterOptions` とは異なり、実行時に全体・カテゴリ接頭辞ごとの最小レベルを変更でき、変更通知を R3 の `Observable<Unit>` で購読できる
- `LogBuffer` と `LogEntry` は MEL に対応物が無い独自概念で、直近ログの保持とビューア表示のために用意している

## 型の関係

```mermaid
classDiagram
    class UnityKitsLoggingBuilderExtensions {
        +AddRollingFile()$
        +AddLogBuffer()$
        +AddLogLevelFilter()$
    }
    class RollingFileLoggerOptions {
        +LogDirectory string
        +MaxTotalBytes long
    }
    class LogLevelFilter {
        +MinimumLevel LogLevel
        +SetCategoryLevel(prefix, level)
        +Changed Observable~Unit~
    }
    class LogBuffer {
        +GetSnapshot()
    }
    class LogEntry
    class LoggingOptions
    class LoggingVContainerExtensions {
        +RegisterLogging()$
    }
    class LogViewerModel
    class LogViewerView
    UnityKitsLoggingBuilderExtensions ..> RollingFileLoggerOptions
    UnityKitsLoggingBuilderExtensions ..> LogBuffer : プロバイダ登録
    UnityKitsLoggingBuilderExtensions ..> LogLevelFilter : フィルタ登録
    LogBuffer *-- LogEntry : 保持
    LoggingVContainerExtensions ..> LoggingOptions
    LoggingVContainerExtensions ..> LogBuffer : 登録して共有
    LoggingVContainerExtensions ..> LogLevelFilter : 登録して共有
    LogViewerModel --> LogBuffer
    LogViewerModel --> LogLevelFilter
    LogViewerView --> LogViewerModel
```

出力の合成は `UnityKitsLoggingBuilderExtensions` が担い、状態を持つ部品は `LogLevelFilter` と `LogBuffer` の2つに絞る。ビューアはこの2つを共有して読む。

## 使い方

### ファクトリを作る

ローリングファイル出力だけを使う場合は `LoggerFactory.Create` に `AddRollingFile` を渡す。`LogDirectory` を省略すると出力先は `Application.persistentDataPath` 配下の `Logs` フォルダになり、ファイル名は `app-{date}_{seq}.log` の形になる。

```csharp
// ローリングファイルだけを使う最小構成。出力先を省略すると persistentDataPath 配下の Logs になる
using var factory = LoggerFactory.Create(builder => builder
    .SetMinimumLevel(LogLevel.Trace)
    .AddRollingFile());
var logger = factory.CreateLogger<Program>();
```

動的フィルタ・リングバッファ・ローリングファイルを組み合わせる場合は次のように構成する。

```csharp
// フィルタとバッファはインスタンスを外で保持し、ビューアとも同じものを共有する
using var filter = new LogLevelFilter();
using var buffer = new LogBuffer();
using var factory = LoggerFactory.Create(builder => builder
    .AddLogLevelFilter(filter)
    .AddLogBuffer(buffer)
    .AddRollingFile());
```

ファイルは 1 MB を超えるか日付が変わると次のファイルへ移り、内部の保持管理が `MaxTotalBytes` を超えた古いファイルを間引く。

### レベルを切り替える

```csharp
using var filter = new LogLevelFilter();

// 全体の最小レベルは実行時に変えられ、即座に反映される
filter.MinimumLevel = LogLevel.Warning;

// カテゴリ接頭辞ごとの上書きは、接頭辞が一致するカテゴリだけに効く
filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
filter.RemoveCategoryLevel("Example.Audio");
filter.ClearCategoryLevels();
```

上書きは接頭辞が一致するカテゴリへ効き、複数が一致する場合は最も長い接頭辞の上書きが勝つ。全体・カテゴリいずれの変更も即座に反映され、`Changed` で購読できる。

### ホストでの登録

VContainer 向けの登録ヘルパー `RegisterLogging` を使う。

```csharp
// ファクトリとビューアが同じフィルタとバッファを共有する構成で登録される
builder.RegisterLogging();
```

1 回の呼び出しで `LogLevelFilter`、`LogBuffer`、`ILoggerFactory`、オープンジェネリックの `ILogger<>` が Singleton で登録される。ファクトリとビューアはコンテナから同じ `LogLevelFilter` と `LogBuffer` を解決して共有する。設定を変える場合はオプションデリゲートを渡す。

```csharp
// 既定値を変える場合だけオプションデリゲートを渡す
builder.RegisterLogging(options =>
{
    options.MinimumLevel = LogLevel.Information;
    options.BufferCapacity = 1024;
    options.RollingFile.MaxTotalBytes = 64L * 1024 * 1024;
});
```

## 振る舞い

- バッファが容量を超えると、最も古いエントリから落ちる
- 保持管理は合計が上限を超えたときに古いファイルから消す。最新のファイルは消さない。消去で例外が出ても飲み込んで続ける
- ファクトリを渡さない構成では無出力になる。出力の有無はホストが `ILoggerFactory` を差し込むかどうかで決まる

## Logging.UI

リングバッファのログをゲーム内で見るためのビューア。Logging パッケージに含まれている。

名前空間は `UnityKits.Logging.UI`。

- `LogViewerModel` — ビューアのモデル。コンストラクタで `LogBuffer` と `LogLevelFilter` を受け取り、`IDisposable` を実装する
- `LogViewerView` — コードで組み立てる UI Toolkit ビュー。`DefaultSortingOrder` は 2000 で、隠れた状態で始まる。未指定時は `PanelSettings` を自動生成し破棄時に解放する
- `LogViewerViewOptions` — 外部の `PanelSettings`、`StyleSheet`、`FontDefinition`、`SortingOrder` を任意注入するための設定クラス

モデルは `MinimumLevel`、`CategoryFilter`、`Keyword` の各プロパティを持ち、`GetVisibleEntries` でフィルタ済みのエントリを返す。`GetCategories` はバッファにあるカテゴリの一覧、`Clear` はバッファの消去。`Changed` はログの追加・消去や各種フィルタ変更のたびに流れる。`MinimumLevel` への代入は共有の `LogLevelFilter.MinimumLevel` へそのまま届く。`LogViewerView` のレベル循環ボタンは `Trace` から `Critical` までを巡回し、全ログ出力が止まる `LogLevel.None` は選択肢に含めない。

```csharp
// モデルには、コンテナで共有しているバッファとフィルタをそのまま渡す
_model = new LogViewerModel(_buffer, _levelFilter);

// ビューはコードで組み立てるため、シーンへの配置は要らない
_root = new GameObject("LogViewer", typeof(LogViewerView));
UnityEngine.Object.DontDestroyOnLoad(_root);
_root.GetComponent<LogViewerView>().Initialize(_model);
```

ホストの破棄時には `_model.Dispose()` を呼んで購読を解放する。表示の切り替えは `Show`、`Hide`、`Toggle` で行い、キー入力との配線はホスト側で決める。
