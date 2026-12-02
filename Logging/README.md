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
"com.dreamingdog0529.logging": "https://github.com/dreamingdog0529/UnityKits.git?path=/Logging/src/Logging.Unity/Assets/Logging"
```

ファイル出力には NuGet の ZLogger などを使うため、導入先では NuGetForUnity で対象パッケージを入れておく前提。対象は ZLogger 2.6.2、Microsoft.Extensions.Logging 8.0.0、Microsoft.Extensions.DependencyInjection 8.0.0 など。Unity コンソールへの出力は ZLogger の UPM パッケージがある環境でのみ有効になり、その場合は UnityKitsLoggerFactoryWithUnityDebug を使う。

## 主な型

名前空間は UnityKits.Logging。

- UnityKitsLoggerFactory — ILoggerFactory の生成。CreateDefault と Create を持ち、出力先の組み立てを担う
- UnityKitsLoggerFactoryWithUnityDebug — Unity コンソールへの出力を足した生成。ZLogger の UPM パッケージがある環境でのみアセンブリが有効になる
- LogLevelController — レベルの管理。MinimumLevel をリアクティブに持ち、カテゴリ接頭辞ごとの上書きを適用する
- LogBuffer — 直近ログのリングバッファ。容量の既定は DefaultCapacity の 512
- LogBufferProvider — ログを LogBuffer へ流すプロバイダ
- LogEntry — バッファに残る1件のログ
- LogEntryFilter — レベルとカテゴリとキーワードで LogEntry を絞る
- LogFileRetention — ログファイルの保持管理。合計の上限は MaxTotalBytes の 32MiB

## 使い方

### ファクトリを作る

既定の構成でよければ CreateDefault を使う。出力先は Application.persistentDataPath 配下の Logs フォルダで、ファイル名は app-{date}_{seq}.log の形になる。

```csharp
using var factory = UnityKitsLoggerFactoryWithUnityDebug.CreateDefault(levelController, buffer);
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
var controller = new LogLevelController();
controller.SetMinimumLevel(LogLevel.Warning);
controller.SetCategoryMinimumLevel("Example.Audio", LogLevel.Error);
```

上書きは接頭辞が一致するカテゴリへ効き、複数が一致する場合は最も長い接頭辞の上書きが勝つ。null を渡すと上書きが外れる。切り替えは即座に反映され、MinimumLevel は購読して読める。

### ホストでの登録

ファクトリと、レベル管理とバッファは同じインスタンスを共有する。次は M4U の登録例で、ビューアも同じインスタンスを受け取る。

```csharp
builder.Register<LogLevelController>(_ => new LogLevelController(), Lifetime.Singleton);
builder.Register<LogBuffer>(_ => new LogBuffer(), Lifetime.Singleton);
builder.Register<ILoggerFactory>(resolver => UnityKitsLoggerFactoryWithUnityDebug.CreateDefault(
    resolver.Resolve<LogLevelController>(),
    resolver.Resolve<LogBuffer>()), Lifetime.Singleton);
```

## 振る舞い

- バッファが容量を超えると、最も古いエントリから落ちる
- 保持管理は合計が上限を超えたときに古いファイルから消す。最新のファイルは消さない。消去で例外が出ても飲み込んで続ける
- ファクトリを渡さない構成では無出力になる。これは設計上の形で、利用側が ILoggerFactory を差し込むかどうかで決まる

## Logging.UI

リングバッファのログをゲーム内で見るためのビューア。別パッケージで入れる。

```json
"com.dreamingdog0529.logging.ui": "https://github.com/dreamingdog0529/UnityKits.git?path=/Logging/src/Logging.Unity/Assets/Logging.UI"
```

名前空間は UnityKits.Logging.UI。

- LogViewerModel — ビューアのモデル。コンストラクタで LogBuffer と LogLevelController を受け取る
- LogViewerView — コードで組み立てるビュー。Canvas の並び順は 2000 で、隠れた状態で始まる

モデルは MinimumLevel、CategoryFilter、Keyword を持ち、GetVisibleEntries で絞り込み済みのエントリを返す。GetCategories はバッファにあるカテゴリの一覧、Clear はバッファの消去。Changed は表示が変わるたびに流れる。最小レベルの変更は SetMinimumLevel で行い、ファクトリ側の LogLevelController へそのまま届く。

```csharp
_model = new LogViewerModel(_buffer, _levelController);
_root = new GameObject("LogViewer", typeof(LogViewerView));
UnityEngine.Object.DontDestroyOnLoad(_root);
_root.GetComponent<LogViewerView>().Initialize(_model);
```

ファクトリとビューアで同じ LogBuffer と LogLevelController を共有しないと、ビューアには何も流れてこない。表示の切り替えは Show、Hide、Toggle で行う。キーを押して切り替える配線はホスト側の選択になる。M4U では F9 で切り替えている。
