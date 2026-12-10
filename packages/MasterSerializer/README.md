# UnityKits.MasterSerializer

スキーマファーストなマスタデータ管理・検証・MasterMemory バイナリ構築および外部依存最小の Pure C# ランタイムプロバイダを提供するパッケージ。バージョンは `0.4.0`、Unity `6000.6` 対応。

## パッケージ構成

### Pure C# コア・独立プロジェクト

| プロジェクト | 配置 | 役割 |
| --- | --- | --- |
| `UnityKits.MasterSerializer` | `src/UnityKits.MasterSerializer/` | 検証属性・スキーマとマニフェスト・同期パイプライン・ランタイムプロバイダを提供するコア |
| `UnityKits.MasterSerializer.SourceGenerator` | `src/UnityKits.MasterSerializer.SourceGenerator/` | Roslyn Source Generator。Unity 向けには `Unity/Analyzers/UnityKits.MasterSerializer.SourceGenerator.dll` として配置 |
| `UnityKits.MasterSerializer.R3` | `src/UnityKits.MasterSerializer.R3/` | Pure C# 向けの R3 拡張 |
| `UnityKits.MasterSerializer.Csv` | `src/UnityKits.MasterSerializer.Csv/` | CSV テーブルストアアダプタ。テンプレート同期・テーブル読み書きを提供 |
| `UnityKits.MasterSerializer.GoogleSheets` | `src/UnityKits.MasterSerializer.GoogleSheets/` | Google Sheets / Drive 連携テーブルストアとワークスペース管理アダプタ |
| `UnityKits.MasterSerializer.Cli` | `src/UnityKits.MasterSerializer.Cli/` | ヘッドレス CLI `masterserializer` |

### Unity アセンブリ構成

- `UnityKits.MasterSerializer`: `Unity/Runtime/` 配置。Pure C# コアに Unity 機能および Addressables 連携を統合したランタイムアセンブリ
- `UnityKits.MasterSerializer.R3`: `Unity/Runtime/R3/` 配置、`UNITYKITS_MASTERSERIALIZER_R3` で自動有効化。`ObserveIsLoaded`・`ObserveDatabase`・`ObserveLoaded`・`ObserveLoadFailed`・`ObserveUnloaded` を提供
- `UnityKits.MasterSerializer.VContainer`: `Unity/Runtime/VContainer/` 配置、`UNITYKITS_MASTERSERIALIZER_VCONTAINER` で自動有効化。`builder.RegisterMasterData<TDatabase>(...)` の Fluent 登録ビルダーを提供
- `UnityKits.MasterSerializer.Debug`: `Unity/Runtime/Debug/` 配置、`UNITYKITS_MASTERSERIALIZER_DEBUG` で自動有効化。`provider.BindDebug(host)` による状態スナップショットと `reload`・`unload` 操作を提供
- `UnityKits.MasterSerializer.Editor`: `Unity/Editor/` 配置。CSV ストア、`MasterDataImporter`、Import Window、Addressables 自動登録を提供
- `UnityKits.MasterSerializer.Editor.GoogleSheets`: `UNITYKITS_MASTERSERIALIZER_GOOGLE_SHEETS` で自動有効化。Unity エディタ向けの Google Sheets / Drive 連携を提供

## 導入

### Unity UPM

`Packages/manifest.json` に Git URL を追加する。

```json
"com.dreamingdog0529.masterserializer": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/MasterSerializer/Unity"
```

## クイックスタート

### ランタイム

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
using R3;
using UnityKits.Debug;
using UnityKits.MasterSerializer;
using UnityKits.MasterSerializer.Addressables;
using UnityKits.MasterSerializer.Debug;
using VContainer;

// VContainer
builder.RegisterMasterData(bytes => new MemoryDatabase(bytes))
    .WithAddressables("MasterData");

// R3
provider.ObserveDatabase()
    .Subscribe(db => OnMasterUpdated(db))
    .AddTo(disposables);

// Debug
provider.BindDebug(signalHost).AddTo(disposables);
```

## テスト実行

```bash
dotnet test packages/MasterSerializer/MasterSerializer.slnx
```
