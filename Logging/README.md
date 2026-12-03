# Logging

ログの出力側を担うパッケージ

## 概要

ログの実装側。ZLogger によるファイルとコンソールへの出力、カテゴリ別のレベル切り替え、直近ログのリングバッファを担う。各ライブラリは Logging に依存せず、Microsoft.Extensions.Logging の `ILogger` / `ILoggerFactory` で直接ログを出す。ホストが `ILoggerFactory` を渡したときだけ出力され、渡さなければ Unity 側も .NET 側も無出力になる。

## できること

- ローリングファイルとコンソールへのログ出力
- 全体の最小レベルと、カテゴリ接頭辞ごとの上書きによる絞り込み
- 直近ログをリングバッファに保持し、後から読み返す
- ログファイルの保持量を上限で管理する

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.logging": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/Logging"
```

ファイル出力には NuGet の ZLogger などを使うため、導入先では NuGetForUnity で対象パッケージを入れておく前提。対象は ZLogger 2.6.2、Microsoft.Extensions.Logging 8.0.0、Microsoft.Extensions.DependencyInjection 8.0.0 など。Unity コンソールへの出力を足す場合は、Create の構成コールバックで AddZLoggerUnityDebug を渡す。

## 主な型

名前空間は UnityKits.Logging。

- UnityKitsLoggerFactory — ILoggerFactory の生成。CreateDefault と Create を持ち、出力先の組み立てを担う
- RuntimeLogLevelFilter — レベルの管理。MinimumLevel をリアクティブに持ち、カテゴリ接頭辞ごとの上書きを適用する
- LogBuffer — 直近ログのリングバッファ。容量の既定は DefaultCapacity の 512
- LogBufferProvider — ログを LogBuffer へ流すプロバイダ
- LogEntry — バッファに残る1件のログ
- LogEntryDisplayFilter — レベルとカテゴリとキーワードで LogEntry を絞る
- LogFileRetention — ログファイルの保持管理。合計の上限は MaxTotalBytes の 32MiB

### MEL との対応

土台は Microsoft.Extensions.Logging で、自前型は MEL に無い役割だけを担う。

- UnityKitsLoggerFactory は MEL の LoggerFactory.Create の組み立て役で、名前の LoggerFactory がその対応を示す
- LogBufferProvider は MEL の ILoggerProvider の実装で、名前の Provider がその対応を示す
- RuntimeLogLevelFilter は MEL の LoggerFilterOptions とは別物である。LoggerFilterOptions は生成時に決まる静的な設定で、RuntimeLogLevelFilter は実行時に変更でき、現在値を R3 で購読でき、カテゴリ接頭辞は最も長く一致する上書きが勝つ。名前の Runtime がこの違いを示す
- LogEntryDisplayFilter は出力側の絞り込みではなく、ビューアの表示側の絞り込みである。名前の Display が、MEL のフィルタとも RuntimeLogLevelFilter とも別系統であることを示す
- LogBuffer と LogEntry と LogFileRetention は MEL に対応物が無い独自概念で、直近ログの保持とビューア表示のために残す

## 使い方

### ファクトリを作る

既定の構成でよければ CreateDefault を使う。出力先は Application.persistentDataPath 配下の Logs フォルダで、ファイル名は app-{date}_{seq}.log の形になる。

```csharp
using var factory = UnityKitsLoggerFactory.CreateDefault(filter, buffer);
var logger = factory.CreateLogger<Program>();
```

出力先を細かく組み立てる場合は Create に ILoggingBuilder の構成を渡す。

```csharp
using var factory = UnityKitsLoggerFactory.Create(builder =>
{
    builder.SetMinimumLevel(LogLevel.Trace);
    builder.AddZLoggerInMemory(p => processor = p);
});
```

ファイルは1MBを超えるか日付が変わると次のファイルへ移り、保持管理が古いファイルを間引く。

### レベルを切り替える

```csharp
var filter = new RuntimeLogLevelFilter();
filter.SetMinimumLevel(LogLevel.Warning);
filter.SetCategoryMinimumLevel("Example.Audio", LogLevel.Error);
```

上書きは接頭辞が一致するカテゴリへ効き、複数が一致する場合は最も長い接頭辞の上書きが勝つ。null を渡すと上書きが外れる。切り替えは即座に反映され、MinimumLevel は購読して読める。

### ホストでの登録

VContainer 向けの登録ヘルパー RegisterLogging を使う。ファクトリとフィルタとバッファは同じインスタンスを共有し、ビューアも同じインスタンスを受け取る。

```csharp
builder.RegisterLogging();
```

1回の呼び出しで RuntimeLogLevelFilter と LogBuffer と ILoggerFactory が Singleton で入り、ILogger<T> はどのカテゴリでも ILoggerFactory から作られて注入できる。初期の最小レベルを変える場合は RegisterLogging(LogLevel.Warning) のように渡す。登録ヘルパーは VContainer がある場合だけ有効になる任意アダプタで、Logging 本体は VContainer に依存しない。

## 振る舞い

- バッファが容量を超えると、最も古いエントリから落ちる
- 保持管理は合計が上限を超えたときに古いファイルから消す。最新のファイルは消さない。消去で例外が出ても飲み込んで続ける
- ファクトリを渡さない構成では無出力になる。これは設計上の形で、利用側が ILoggerFactory を差し込むかどうかで決まる

## Logging.UI

リングバッファのログをゲーム内で見るためのビューア。Logging パッケージに含まれている。

名前空間は UnityKits.Logging.UI。

- LogViewerModel — ビューアのモデル。コンストラクタで LogBuffer と RuntimeLogLevelFilter を受け取る
- LogViewerView — コードで組み立てるビュー。Canvas の並び順は 2000 で、隠れた状態で始まる

モデルは MinimumLevel、CategoryFilter、Keyword を持ち、GetVisibleEntries で絞り込み済みのエントリを返す。GetCategories はバッファにあるカテゴリの一覧、Clear はバッファの消去。Changed は表示が変わるたびに流れる。最小レベルの変更は SetMinimumLevel で行い、ファクトリ側の RuntimeLogLevelFilter へそのまま届く。

```csharp
_model = new LogViewerModel(_buffer, _levelFilter);
_root = new GameObject("LogViewer", typeof(LogViewerView));
UnityEngine.Object.DontDestroyOnLoad(_root);
_root.GetComponent<LogViewerView>().Initialize(_model);
```

ファクトリとビューアで同じ LogBuffer と RuntimeLogLevelFilter を共有しないと、ビューアには何も流れてこない。表示の切り替えは Show、Hide、Toggle で行う。キーを押して切り替える配線はホスト側の選択になる。M4U では F9 で切り替えている。
