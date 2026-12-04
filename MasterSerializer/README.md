# UnityKits.MasterSerializer

マスタデータの管理を担うパッケージ

## 概要

MasterMemory 向けのマスタデータ用ツール。スキーマは C# で定義し、値は Google Sheets や CSV で編集する。取り込むときに検証し、型付きのバイナリを作る。

## 試し方

試すだけなら Google も Unity もいらない。

```bash
dotnet run --project MasterSerializer/samples/CsvQuickstart
```

## 入れ方

NuGet は `UnityKits.MasterSerializer` が必須で、使うストアに合わせて `UnityKits.MasterSerializer.Csv` や `UnityKits.MasterSerializer.GoogleSheets` を足す。`UnityKits.MasterSerializer.SourceGenerator` は `UnityKits.MasterSerializer` に同梱されるため、個別に入れる必要はない。Unity 連携は UPM で入れる。NuGet の DLL が先、UPM は後。

```json
"com.dreamingdog0529.masterserializer": "https://github.com/dreamingdog0529/UnityKits.git?path=/MasterSerializer/Unity"
```

全パッケージのバージョンは 0.3.0 に揃えている。

## スキーマ定義

テーブルはホスト側のレコードとして定義する。付けるのは MasterMemory の MemoryTable と PrimaryKey で、型は partial で宣言する。MessagePackObject は生成側が partial 宣言で補うため、利用側では書かない。列の意味と検証は `UnityKits.MasterSerializer` 名前空間の属性で足す。

```csharp
// partial で宣言し、生成側が同じ型へメンバーを足せる形にしておく
[MemoryTable("item_master")]
public sealed partial record ItemMaster
{
    [PrimaryKey]
    // 説明文はシートのヘッダ注釈にだけ使われ、値そのものの扱いには関わらない
    [MasterDescription("Unique item id", Example = "1001")]
    public int Id { get; init; }

    [MasterRequired]
    [MasterDescription("Display name", Example = "Potion")]
    public string Name { get; init; } = string.Empty;

    [MasterRange(0, 999_999)]
    [MasterDescription("Price in gold", Example = "100")]
    public int Price { get; init; }

    [MasterChoices("Consumable", "Equipment", "Material")]
    [MasterDescription("Item category", Example = "Consumable")]
    public string Category { get; init; } = "Consumable";
}
```

検証用の属性は `MasterDescription`、`MasterRequired`、`MasterRange`、`MasterChoices`、`MasterPattern`、`MasterReference` の 6 つ。入力補助の文言は `MasterDescription` の `Hint` に置く。`MasterReference` は参照先の型を `typeof` で指定する。

シートのヘッダ行はプロパティ名そのものになる。`MasterDescription` の文言はシートのヘッダ注釈にだけ使われるため、説明文を直してもシートや CSV は壊れない。

定義からはソースジェネレータが `Tables` 名前空間に `ItemMasterTable` のような partial クラスを生成する。生成メンバーは `TableName`、`Schema`、`Definition`、`TryParseRow` のみで、MasterMemory が生成するテーブルクラスと同じ型へ合流する。スキーマを作る経路はこの生成だけであり、反射で作る経路は無い。

## 主な型

名前空間は `UnityKits.MasterSerializer` と `UnityKits.MasterSerializer.Schema` を中心に、ストアごとに分かれる。

- `IMasterTableStore` — ストアの受け口。`SyncTemplateAsync` と `ReadTableAsync` を持つ
- `CsvTableStore` — CSV のストア。テーブルごとに `<TableName>.csv` の 1 ファイルを持つ
- `GoogleSheetsTableStore` / `GoogleSheetsWorkspace` — Google Sheets と Drive のストアとワークスペース。`UnityKits.MasterSerializer.GoogleSheets` が担う
- `MasterTableDefinition<TRow>` — スキーマと型付き行パーサを束ねる記述子
- `MasterRegistry` / `MasterRegistry<TBuilder>` / `MasterRegistryBuilder<TBuilder>` — 名前空間ごとの取り込み対象テーブルの登録
- `MasterSyncPipeline` — テンプレート同期・検証・ビルドを担う同期処理。入口は `SyncTemplatesAsync`、`ValidateAsync`、`BuildAsync` で、結果は `MasterBuildResult`
- `ValidationReport` / `ValidationProblem` / `MasterValidationException` — 検証の結果と個別の問題
- `SchemaHeaderDiff` — スキーマとテーブルのヘッダの差分
- `MasterSchemaManifest` — CLI 連携用の `master-schema.json` の読み書き

## Unity 連携の主な型

Runtime の名前空間は `UnityKits.MasterSerializer.Unity`。

- `MasterDataProvider<TDatabase>` — Addressables からバイナリを読み込み、構築後にハンドルを解放するローダー
- `MasterDataRuntimeSettings` — Addressables アドレスを保持する ScriptableObject。Create メニューは `MasterSerializer/Runtime Settings`
- `MasterDataLoadException` — 未ロード参照やロード失敗時の例外

Editor の名前空間は `UnityKits.MasterSerializer.Editor`。

- `IMasterTableRegistryProvider` — ホスト側が実装するテーブルレジストリとビルダーの提供口。プロジェクト内に厳密に 1 つだけ配置する
- `MasterDataImporter` — 同期・検証・ビルド・マニフェスト出力を担うインポーター
- `MasterDataImportSettings` — ストア種別や出力先を保持する ScriptableObject。Create メニューは `MasterSerializer/Import Settings`
- `MasterNamespaceEntry` — 名前空間とスプレッドシート ID の対応項目
- `MasterStoreKind` — ストア種別の列挙型

インポーターのウィンドウは `Tools/MasterSerializer/Master Data Importer` から開く。

## 型の関係

```mermaid
classDiagram
    class IMasterTableStore {
        +SyncTemplateAsync(schema, mode)
        +ReadTableAsync(schema)
    }
    class CsvTableStore
    class GoogleSheetsTableStore
    class MasterTableDefinition~TRow~
    class MasterRegistryBuilder~TBuilder~ {
        +Add(definition, append)
        +Build() MasterRegistry~TBuilder~
    }
    class MasterRegistry~TBuilder~
    class MasterSyncPipeline {
        +ValidateAsync(registry) ValidationReport
        +BuildAsync(registry) MasterBuildResult
    }
    class MasterBuildResult
    class ValidationReport
    class ValidationProblem
    IMasterTableStore <|.. CsvTableStore
    IMasterTableStore <|.. GoogleSheetsTableStore
    MasterRegistryBuilder~TBuilder~ ..> MasterRegistry~TBuilder~ : Build
    MasterRegistry~TBuilder~ *-- MasterTableDefinition~TRow~
    MasterSyncPipeline --> IMasterTableStore
    MasterSyncPipeline ..> MasterRegistry~TBuilder~ : 取り込み対象
    MasterSyncPipeline ..> MasterBuildResult : BuildAsync の結果
    MasterSyncPipeline ..> ValidationReport : ValidateAsync の結果
    ValidationReport *-- ValidationProblem
```

取り込みは `MasterSyncPipeline` が担い、読み書きの実体は `IMasterTableStore` の実装へ委譲する。対象テーブルの登録は `MasterRegistry<TBuilder>` へ集約する。

Unity 側は、エディタの取り込みと実行時の読み込みで入口が分かれる。

```mermaid
classDiagram
    class IMasterTableRegistryProvider
    class MasterDataImporter
    class MasterDataImportSettings
    class MasterSyncPipeline
    class MasterDataProvider~TDatabase~ {
        +LoadAsync(cancellationToken) TDatabase
    }
    class MasterDataRuntimeSettings
    MasterDataImporter --> IMasterTableRegistryProvider : TypeCache で探索
    MasterDataImporter --> MasterDataImportSettings
    MasterDataImporter ..> MasterSyncPipeline : 同期とビルド
    MasterDataProvider~TDatabase~ --> MasterDataRuntimeSettings : アドレス参照
```

## 使い方

### CSV で読み書きする

```csharp
var store = new CsvTableStore(mastersDir);

// 読み書きの前にテンプレートを同期し、CSV の列をスキーマの形へ揃える
var syncResult = await store.SyncTemplateAsync(ItemMasterTable.Schema, TemplateSyncMode.AppendMissing);

var table = await store.ReadTableAsync(ItemMasterTable.Schema);

// パースの失敗は例外ではなく問題として貯まるため、全行を走査してからまとめて扱える
var problems = new List<ValidationProblem>();
foreach (var row in table.Rows)
{
    ItemMasterTable.TryParseRow(in row, out var item, problems);
}
```

### 同期してバイナリを作る

```csharp
// グローバルなリゾルバは書き換えず、合成したものを各所へ直接渡す
var resolver = CompositeResolver.Create(
    MasterMemoryResolver.Instance,
    StandardResolver.Instance);

var registry = MasterRegistry.CreateBuilder<DatabaseBuilder>("Game")
    .Add(ItemMasterTable.Definition, static (b, rows) => b.Append(rows))
    .Build();

// ビルドは検証込みで行われ、失敗の場合は GetBinaryOrThrow が例外にする
var pipeline = new MasterSyncPipeline(store);
var result = await pipeline.BuildAsync(registry, () => new DatabaseBuilder(resolver));
var binary = result.GetBinaryOrThrow();

// 実行時の読み取りはホスト側の MemoryDatabase 経由になる
var database = new MemoryDatabase(binary.ToArray(), internString: true, formatterResolver: resolver);
```

検証だけを先に行う場合は `ValidateAsync` を使う。検証で問題が出た場合はバイナリを作らず、`IsSuccess` が `false` の結果が返る。複数の名前空間を横断して検証・ビルドするときは `MasterNamespaceSource` の一覧を渡す。

### CLI で扱う

CLI は `masterserializer` コマンドとして `UnityKits.MasterSerializer.Cli` から提供する。入力は `master-schema.json` マニフェストを正とする。

```bash
masterserializer csv sync --schema master-schema.json --dir ./masters --mode append-missing
masterserializer csv diff --schema master-schema.json --dir ./masters
masterserializer csv validate --schema master-schema.json --dir ./masters
masterserializer sheets sync --schema master-schema.json --spreadsheet-id <id> --auth client-secret.json
masterserializer sheets pull --schema master-schema.json --spreadsheet-id <id> --out ./masters --auth client-secret.json
masterserializer sheets validate --schema master-schema.json --spreadsheet-id <id> --auth client-secret.json
masterserializer schema export --assembly MySchema.dll --out master-schema.json
masterserializer build --assembly MySchema.dll --source csv --dir ./masters --out MasterData.bytes
```

終了コードは成功が 0、検証または差分エラーが 1、引数・設定・認証エラーが 2。

### Unity で読み込む

実行時の型付き読み取りはホスト側の `MemoryDatabase` 経由になる。パッケージが担うのは、Addressables からのバイナリ読み込みと `MemoryDatabase` への橋渡し。グローバルな MessagePack リゾルバは書き換えず、`CompositeResolver.Create` で作ったリゾルバを直接渡す。

```csharp
var resolver = CompositeResolver.Create(
    MasterMemoryResolver.Instance,
    StandardResolver.Instance);

// パッケージ側はバイナリの読み込みまでを担い、MemoryDatabase の構築は渡した関数へ委ねる
var provider = new MasterDataProvider<MemoryDatabase>(
    runtimeSettings,
    bytes => new MemoryDatabase(bytes, internString: true, formatterResolver: resolver),
    logger);

// 構築が終わると Addressables のハンドルは解放されるため、保持するのは database だけでよい
var database = await provider.LoadAsync(destroyCancellationToken);
```

`MasterDataRuntimeSettings` が読み込み先のアドレスを持ち、既定は `"MasterData"`。`LoadAsync` は `MemoryDatabase` の構築が終わると Addressables ハンドルを即座に解放する。

## 振る舞い

- 型の不一致、主キーの重複、ヘッダの不一致は、例外ではなく検証の問題として返る
- 参照の検証では、空欄は対象から外れ、存在しない参照先は問題になる
- CSV の `AppendMissing` は末尾への列追加だけを行う。列の付け替えは `Rebuild` が列名基準で行う
- ヘッダの差分は完全一致だけが取り込み可能で、それ以外は無効になる
- Google Sheets で、既に存在するシートへの `CreateOnly` は例外になる

## ホスト側の作業

エディタ連携には、`IMasterTableRegistryProvider` の実装をホスト側に 1 つだけ置く必要がある。エディタは TypeCache でこの実装を探し、0 件または 2 件以上のときはエラーになる。サンプルは `MasterSerializer/samples/Unity` の `GameMasterTableRegistryProvider`。

Google Sheets のエディタブリッジアセンブリは、シンボル `MASTERSERIALIZER_GOOGLE_SHEETS` をホスト側で定義したときだけ有効になる。
