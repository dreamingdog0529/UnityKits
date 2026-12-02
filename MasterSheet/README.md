# UnityKits.MasterSheet

マスタデータの管理を担うパッケージ

## 概要

MasterMemory 向けのマスタデータ用ツール。スキーマは C# で定義し、値は Google Sheets や CSV で編集する。取り込むときに検証し、型付きのバイナリを作る。

## 試し方

試すだけなら Google も Unity もいらない。

```bash
dotnet run --project MasterSheet/samples/CsvQuickstart
```

## 入れ方

NuGet は `UnityKits.MasterSheet.Core` が必須で、使うストアに合わせて `UnityKits.MasterSheet.Csv` / `UnityKits.MasterSheet.GoogleSync` などを足す。Unity 連携は UPM で入れる。NuGet の DLL が先、UPM は後。

```json
"com.dreamingdog0529.mastersheet": "https://github.com/dreamingdog0529/UnityKits.git?path=/MasterSheet/src/MasterSheet.Unity/Assets/MasterSheet.Unity"
```

NuGet の生成バージョンは 0.1.2。利用側が入れるバージョンはホストごとに異なり、M4U は Core と Csv の 0.1.0 を使っている。

## スキーマ定義

テーブルはホスト側のレコードとして定義する。MemoryTable と MessagePackObject を付け、列の意味と検証は UnityKits.MasterSheet の属性で足す。

```csharp
[MemoryTable("item_master"), MessagePackObject(true)]
public record ItemMaster
{
    [PrimaryKey]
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

検証用の属性は MasterDescription、MasterRequired、MasterRange、MasterChoices、MasterPattern、MasterHint、MasterReference。シートのヘッダ行になるのはプロパティ名ではなく MasterDescription の文言になる。

定義からはソースジェネレータが ItemMasterSheet のような静的ヘルパーを生成する。ヘルパーは Schema、行の解析をする TryParseRow と ParseAll、レジストリへの登録を作る CreateBinding を持つ。

## 主な型

名前空間は UnityKits.MasterSheet.Core を中心に、ストアごとに分かれる。

- IMasterSheetStore — ストアの受け口。EnsureTemplateAsync と DownloadAsync を持つ
- CsvMasterSheetStore — CSV のストア。テーブルごとに <TableName>.csv の1ファイルを持つ
- GoogleSheetsStore / GoogleMasterWorkspace — Google Sheets 側のストアとワークスペース。UnityKits.MasterSheet.GoogleSync と UnityKits.MasterSheet.GoogleSync が担う
- MasterRegistry / MasterRegistryBuilder — 取り込み対象テーブルの登録
- MasterSyncPipeline — ストアから引いて検証し、バイナリまで作る同期処理。PullAndBuildAsync が入口で、結果は MasterBuildResult
- ValidationReport / ValidationProblem — 検証の結果と、個別の問題
- SchemaHeaderDiff — スキーマとシートのヘッダの差分

## 使い方

### CSV で読み書きする

```csharp
var store = new CsvMasterSheetStore(mastersDir);
await store.EnsureTemplateAsync(ItemMasterSheet.Schema, EnsureTemplateOptions.Headers);

var sheet = await store.DownloadAsync(ItemMasterSheet.Schema);
var result = ItemMasterSheet.TryParseAll(sheet);
if (!result.Report.IsValid)
{
    foreach (var problem in result.Report.Problems)
    {
        Console.Error.WriteLine(problem);
    }
}
```

### 同期してバイナリを作る

```csharp
var registry = MasterRegistry.CreateBuilder()
    .Add(SampleMasterSheet.CreateBinding((builder, rows) => ((DatabaseBuilder)builder).Append(rows)))
    .Build();
var pipeline = new MasterSyncPipeline(store, () => new DatabaseBuilder());
var result = await pipeline.PullAndBuildAsync(registry);

var database = new MemoryDatabase(result.Binary);
```

検証で問題が出た場合はバイナリを作らず、結果は無効として返る。

### CLI で扱う

CLI は dotnet ツールとして入る。CSV 向けの動詞は ensure、diff、validate。

```bash
mastersheet csv validate
```

### Unity で読み込む

実行時の型付き読み取りはホスト側の MemoryDatabase 経由になる。パッケージが担うのは、バイナリの読み込みと MemoryDatabase への橋渡し。

```csharp
MasterDataResolverSetup.EnsureRegisteredResolvers(MasterMemoryResolver.Instance);

provider = new MasterDataProvider<MemoryDatabase>();
var initializer = new MasterDataInitializer<MemoryDatabase>(provider, runtimeSettings, bytes => new MemoryDatabase(bytes));
await initializer.LoadAsync(destroyCancellationToken);
```

MasterDataRuntimeSettings が読み込み先のアドレスを持ち、既定は "MasterData"。バイナリは Addressables 経由で TextAsset として読まれる。

## 振る舞い

- 型の不一致、主キーの重複、ヘッダの不一致は、例外ではなく検証の問題として返る
- 参照の検証では、空欄は対象から外れ、存在しない参照先は問題になる
- CSV の EnsureHeaders は末尾への列追加だけを行う。列の付け替えは Rebuild が列名基準で行う
- ヘッダの差分は完全一致だけが取り込み可能で、それ以外は無効になる
- Google 側で、既に存在する対象への CreateOnly は例外になる

## ホスト側の作業

エディタ連携には、IMasterTableRegistryProvider の実装をホスト側にちょうど1つ置く必要がある。エディタは TypeCache でこの実装を探す。実装が無い、あるいは複数ある状態では連携は動かない。

GoogleSync のエディタアセンブリは、シンボル MASTERSHEET_GOOGLE_SYNC をホスト側で定義したときだけ有効になる。
