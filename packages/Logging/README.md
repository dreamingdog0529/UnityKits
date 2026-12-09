# Logging

ログの出力側を担うパッケージ（Unity 6000.6+）。

## 概要

ログの実装側。ZLogger によるローリングファイル出力、カテゴリ別の動的レベル切り替え、直近ログのリングバッファ、UI Toolkit ベースのログビューアを担う。各ライブラリは Logging に依存せず、Microsoft.Extensions.Logging の `ILogger<T>` をコンストラクタ注入で受け取って直接ログを出す。ホストが `ILoggerFactory` を差し込んだときだけ出力され、何も差し込まなければ無出力になる。

本体 (`UnityKits.Logging`) にログ出力・Unity 既定パス解決・UI Toolkit ログビューアを集約し、R3・VContainer・Debug 連携のみ `versionDefines` で自動有効化される任意アダプタとして提供する。

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.logging": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Logging/Unity"
```

ファイル出力には NuGet の ZLogger などを使うため、導入先では NuGetForUnity で対象パッケージを入れておく前提。対象は `ZLogger` 2.6.2、`Microsoft.Extensions.Logging` 8.0.0、`Microsoft.Extensions.DependencyInjection` 8.0.0、`Microsoft.Bcl.TimeProvider` 8.0.0（および推移依存の `Utf8StringInterpolation`、`Microsoft.Bcl.AsyncInterfaces`）。本体 (`UnityKits.Logging`) では `System.Text.Json` は不要だが、`UnityKits.Logging.Debug` アダプタ有効化時には `System.Text.Json` が必要。

## アセンブリ構成

| アセンブリ | 配置 | 役割 | `defineConstraints` |
| --- | --- | --- | --- |
| `UnityKits.Logging` | `Unity/Runtime/` | 本体（ZLogger + MEL、Unity 既定パス解決、UI Toolkit ログビューア） | なし |
| `UnityKits.Logging.R3` | `Unity/Runtime/R3/` | R3 購読アダプタ（`ObserveAdded` / `ObserveCleared` / `ObserveMinimumLevel` / `ObserveChanged`） | `UNITYKITS_LOGGING_R3` |
| `UnityKits.Logging.VContainer` | `Unity/Runtime/VContainer/` | VContainer 登録アダプタ（`RegisterLogging`、`LoggingOptions`） | `UNITYKITS_LOGGING_VCONTAINER` |
| `UnityKits.Logging.Debug` | `Unity/Runtime/Debug/` | Debug ライブ観測・制御アダプタ（`BindDebug`） | `UNITYKITS_LOGGING_DEBUG` |

## 主な型

### 本体 (`UnityKits.Logging`)

- `UnityKitsLoggingBuilderExtensions` — MEL の `ILoggingBuilder` に対する拡張メソッド群（`AddRollingFile`、`AddLogBuffer`、`AddLogLevelFilter`）。Unity 環境では `AddRollingFile` で `LogDirectory` を省略すると `UnityLoggingPaths.DefaultLogDirectory`（`Application.persistentDataPath/Logs`）が自動補完される。
- `UnityLoggingPaths` — `DefaultLogDirectory`（`Application.persistentDataPath/Logs`）。
- `RollingFileLoggerOptions` — ローリングファイル出力の設定。`WithLogDirectory`、`WithMaxTotalBytes`（既定 32 MiB）、`WithRollingSizeKB`（既定 1024 KB）、`WithRollingInterval`（既定 `Day`）、`WithFileNamePrefix`（既定 `"app"`）、`WithTimeProvider`、`WithZLogger` を Fluent に構成できる。
- `LogLevelFilter` — 実行時のレベルフィルタ。`MinimumLevel` プロパティとドット階層境界一致によるカテゴリ接頭辞ごとの上書き（`SetCategoryLevel` / `RemoveCategoryLevel` / `ClearCategoryLevels` / `GetCategoryLevels`）を管理し、`Changed` / `MinimumLevelChanged` C# イベントをロック外で発火する。一時的な変更には `PushMinimumLevel` / `PushCategoryLevel` スコープ（LIFO 順破棄）を提供。
- `LogBuffer` — 直近ログのリングバッファ（既定容量 512）。`Added` / `Cleared` C# イベント、`GetSnapshot()` / `GetSnapshot(LogLevel)`、`CountByLevel(LogLevel)`、`TryGetLatest`、`FormatSnapshot` / `WriteTo` を提供。
- `LogEntry` — バッファに残る 1 件のログ。`Timestamp`、`Level`、`Category`、`Message`、`Exception`、`EventId` を保持する。
- `UnityKits.Logging.UI.LogViewerModel` / `LogViewerView` / `LogViewerViewOptions` — UI Toolkit ベースのログビューア。

### R3 アダプタ (`UnityKits.Logging.R3`)

未購読コスト 0 で購読中のみ C# `event` へ接続する拡張メソッド群。

- `buffer.ObserveAdded()` / `buffer.ObserveCleared()`
- `filter.ObserveMinimumLevel(replayCurrent: true)` / `filter.ObserveChanged()`

### VContainer アダプタ (`UnityKits.Logging.VContainer`)

- `LoggingOptions` — `WithMinimumLevel`、`WithCategoryLevel`、`WithBufferCapacity`、`WithRollingFile`、`WithoutRollingFile`、`WithTimeProvider`、`WithBuilder` で Fluent に構成可能。
- `builder.RegisterLogging(...)` — `LogLevelFilter`、`LogBuffer`、`ILoggerFactory`、`ILogger<>` を Singleton 登録し、`IContainerBuilder` を返す。

### Debug アダプタ (`UnityKits.Logging.Debug`)

- `filter.BindDebug(hub, buffer)` / `buffer.BindDebug(hub)` / `LoggingDebugExtensions.BindDebug(hub, filter, buffer)` — 最小レベル・カテゴリ上書き・バッファ統計・直近ログを `DebugHub` へ公開する。

## 使い方

```csharp
var filter = new LogLevelFilter(LogLevel.Information);
filter.SetCategoryLevel("UnityKits.Audio", LogLevel.Warning);
var buffer = new LogBuffer(capacity: 512);

using var factory = LoggerFactory.Create(builder => builder
    .AddLogLevelFilter(filter)
    .AddLogBuffer(buffer)
    .AddRollingFile(o => o.WithMaxTotalBytes(64L * 1024 * 1024)));

// VContainer での登録
builder.RegisterLogging(options => options
    .WithMinimumLevel(LogLevel.Information)
    .WithCategoryLevel("UnityKits.Audio", LogLevel.Warning)
    .WithBufferCapacity(1024)
    .WithRollingFile(r => r.WithMaxTotalBytes(64L * 1024 * 1024)));

// 一時的なレベル変更スコープ
using (filter.PushCategoryLevel("App.Network", LogLevel.Trace))
{
    // このスコープ内だけ Trace が有効になり、抜けると自動で元に戻る
}
```
