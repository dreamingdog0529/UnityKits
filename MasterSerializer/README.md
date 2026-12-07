# UnityKits.MasterSerializer (0.4.0)

スキーマファーストなマスタデータ管理・検証・MasterMemory バイナリ構築、および外部依存最小の Pure C# ランタイムプロバイダを提供するパッケージです（Unity `6000.6` 対応、v2 + Fluent 標準形）。

## パッケージ構成

- **Pure C# コア (`UnityKits.MasterSerializer`, `Unity/Runtime/`)**:
  - 属性 (`[MasterRequired]`, `[MasterRange]`, `[MasterChoices]`, `[MasterPattern]`, `[MasterReference]`, `[MasterDescription]`)
  - スキーマ・マニフェスト (`MasterSchema`, `MasterSchemaManifest`, `SchemaHeaderDiff`)
  - 検証・インポート・同期パイプライン (`MasterSyncPipeline`, `MasterSyncPipeline.Create()` Fluent Builder、C# イベント `TemplateSynced` / `ValidationCompleted` / `BuildCompleted`)
  - Pure C# ランタイムプロバイダ (`IMasterDataBinaryLoader`, `IMasterDataProvider`, `IMasterDataProvider<TDatabase>`, `MasterDataProvider.Create<TDatabase>(...)`, `InMemoryMasterDataBinaryLoader`, `FileMasterDataBinaryLoader`, `DelegateMasterDataBinaryLoader`)
  - Roslyn Source Generator (`Unity/Analyzers/UnityKits.MasterSerializer.SourceGenerator.dll`)
- **Unity 層 (`UnityKits.MasterSerializer.Unity`, `Unity/Runtime/Unity/`)**:
  - `MasterDataRuntimeSettings`、`TextAssetMasterDataBinaryLoader`、`ResourcesMasterDataBinaryLoader`、`WithRuntimeSettings` / `WithTextAsset` / `WithResources`
- **任意アダプタ (`versionDefines` で自動有効化)**:
  - `UnityKits.MasterSerializer.Addressables` (`UNITYKITS_MASTERSERIALIZER_ADDRESSABLES`): `AddressablesMasterDataBinaryLoader` / `WithAddressables(...)`（`UniTask` 非依存・Pure `ValueTask<byte[]>`）
  - `UnityKits.MasterSerializer.R3` (`UNITYKITS_MASTERSERIALIZER_R3`): `ObserveIsLoaded` / `ObserveDatabase` / `ObserveLoaded` / `ObserveLoadFailed` / `ObserveUnloaded`
  - `UnityKits.MasterSerializer.VContainer` (`UNITYKITS_MASTERSERIALIZER_VCONTAINER`): `builder.RegisterMasterData<TDatabase>(...)` Fluent 登録ビルダー
  - `UnityKits.MasterSerializer.Debug` (`UNITYKITS_MASTERSERIALIZER_DEBUG`): `provider.BindDebug(hub)`（状態スナップショット＋`reload` / `unload` 操作）
- **Editor / CLI / 外部ストア**:
  - `UnityKits.MasterSerializer.Editor`: CSV ストア (`Unity/Editor/Csv/`)、Importers (`MasterDataImporter.Create(settings)`), Import Window、Addressables 自動登録（任意）
  - `UnityKits.MasterSerializer.Editor.GoogleSheets` (`UNITYKITS_MASTERSERIALIZER_GOOGLE_SHEETS`): Google Sheets / Drive 連携
  - `UnityKits.MasterSerializer.Cli`: ヘッドレス CLI (`masterserializer`)

## クイックスタート（ランタイム）

```csharp
using MasterMemory;
using MessagePack.Resolvers;
using UnityKits.MasterSerializer;
using UnityKits.MasterSerializer.Addressables;

var resolver = CompositeResolver.Create(MasterMemoryResolver.Instance, StandardResolver.Instance);

using var provider = MasterDataProvider
    .Create(bytes => new MemoryDatabase(bytes, internString: true, formatterResolver: resolver))
    .WithAddressables("MasterData")
    .Build();

var db = await provider.LoadAsync(cancellationToken);

// 安全なホットリロード（失敗時は既存キャッシュを保持）
db = await provider.ReloadAsync(cancellationToken);
```

### VContainer / R3 / Debug 連携

```csharp
// VContainer
builder.RegisterMasterData(bytes => new MemoryDatabase(bytes))
    .WithAddress("MasterData")
    .WithLoader<AddressablesMasterDataBinaryLoader>();

// R3
provider.ObserveDatabase()
    .Subscribe(db => OnMasterUpdated(db))
    .AddTo(disposables);

// Debug
provider.BindDebug(debugHub).AddTo(disposables);
```

## テスト実行

```bash
# .NET 10 単体テスト（Core / R3 / Csv / GoogleSheets / SourceGenerator / Integration）
dotnet test MasterSerializer/MasterSerializer.slnx
```
