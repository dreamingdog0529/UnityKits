# UnityKits.SaveData

セッション中心のスレッドセーフなプレイヤーセーブデータ基盤。Pure C# コア、Unity 6000.6 アダプタ、Godot 4 .NET アダプタで構成する。

## パッケージ構成

### レイヤ構成

| レイヤ | プロジェクト / パッケージ | 役割 |
| --- | --- | --- |
| Pure C# コア | `packages/SaveData/src/UnityKits.SaveData/UnityKits.SaveData.csproj` | `IDoc<T>`・`IBag<TKey, T>`・`SaveSession`・`ISaveBackend` 群・Fluent パイプライン・マイグレーション・バリデーションを提供 |
| Source Generator | `packages/SaveData/src/UnityKits.SaveData.SourceGenerator/UnityKits.SaveData.SourceGenerator.csproj` | `[PlayerDataSession]`・`[PlayerDataSingle]`・`[PlayerDataCollection]`・`[PlayerDataKey]` から型安全なセッションクラスを自動生成 |
| R3 アダプタ | `packages/SaveData/src/UnityKits.SaveData.R3/UnityKits.SaveData.R3.csproj` | Pure C# 向けの R3 購読アダプタ |
| Unity アダプタ | `packages/SaveData/Unity/` | コア統合ランタイムと `UnitySaveBackend`・`PlayerDataAutoSave`・`LiveSessionRegistry`、任意アダプタ、Analyzer DLL を同梱 |
| Unity エディタ拡張 | `packages/SaveData/Unity.Editor/` | `com.dreamingdog0529.savedata.editor` としてセーブデータビューアとライブ編集機能を提供 |
| Godot アダプタ | `packages/SaveData/Godot/UnityKits.SaveData.Godot.csproj` | `user://` パス解決とトラバーサル防止を担う `GodotSavePaths` および `GodotSaveBackend` を提供 |

### Unity アセンブリ構成

- `UnityKits.SaveData`: `Unity/Runtime/` 配置。コアおよび Unity 機能統合アセンブリ
- `UnityKits.SaveData.SourceGenerator`: `Unity/Analyzers/` 配置の Roslyn Analyzer
- `UnityKits.SaveData.R3`: `Unity/Runtime/R3/` 配置、`UNITYKITS_SAVEDATA_R3` 有効化。未購読コスト 0 の `ObserveValue`・`ObserveChanged`・`ObserveCount`・`ObserveIsDirty`・`ObserveLoaded`・`ObserveCommitted` を提供
- `UnityKits.SaveData.VContainer`: `Unity/Runtime/VContainer/` 配置、`UNITYKITS_SAVEDATA_VCONTAINER` 有効化。`UniTask` 非依存の Fluent 登録 `builder.RegisterSaveData<TSession>()` を提供
- `UnityKits.SaveData.Debug`: `Unity/Runtime/Debug/` 配置、`UNITYKITS_SAVEDATA_DEBUG` 有効化。`session.BindDebug(host)` によるライブスナップショットと `commit`・`reload`・`resetToDefaults` コントロールを提供
- `UnityKits.SaveData.Editor`: `packages/SaveData/Unity.Editor/` 配置。セーブデータビューアとライブ編集エディタ拡張

## 導入

### Unity UPM

`Packages/manifest.json` にランタイムおよび必要に応じたエディタ拡張の Git URL を追加する。

```json
"com.dreamingdog0529.savedata": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/SaveData/Unity",
"com.dreamingdog0529.savedata.editor": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/SaveData/Unity.Editor"
```

### Godot 4 .NET

Godot プロジェクトの `.csproj` から `UnityKits.SaveData.Godot.csproj` と Source Generator を参照する。ビルド時にリポジトリ直下の `.local-feed` へ NuGet パッケージも生成されるため、ローカルフィード経由でも導入できる。

```xml
<ItemGroup>
  <ProjectReference Include="path/to/packages/SaveData/Godot/UnityKits.SaveData.Godot.csproj" />
  <ProjectReference
    Include="path/to/packages/SaveData/src/UnityKits.SaveData.SourceGenerator/UnityKits.SaveData.SourceGenerator.csproj"
    OutputItemType="Analyzer"
    ReferenceOutputAssembly="false"
  />
</ItemGroup>
```

## クイックスタート

```csharp
using MemoryPack;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Schema;

[MemoryPackable(GenerateType.VersionTolerant)]
public partial class PlayerProfile
{
    [MemoryPackOrder(0)]
    public string Name { get; set; } = "Hero";

    [MemoryPackOrder(1)]
    public int Level { get; set; } = 1;
}

[MemoryPackable(GenerateType.VersionTolerant)]
public partial class InventoryItem
{
    [PlayerDataKey]
    [MemoryPackOrder(0)]
    public string ItemId { get; set; } = string.Empty;

    [MemoryPackOrder(1)]
    public int Count { get; set; }
}

[PlayerDataSession]
[PlayerDataSingle(typeof(PlayerProfile), "Profile")]
[PlayerDataCollection(typeof(InventoryItem), "Items")]
public sealed partial class GameSaveSession { }

// Fluent バックエンド構成
using var backend = SaveBackend
    .Directory(saveDir)
    .WithSlot(0)
    .WithCompression()
    .WithEncryption(passphrase);

await using var session = await GameSaveSession.OpenAsync(backend);
session.Profile.Replace(new PlayerProfile { Name = "Alice", Level = 10 });
session.Items.Upsert(new InventoryItem { ItemId = "potion", Count = 3 });
await session.CommitAsync();
```

### Godot での使い方

`GodotSaveBackend` は Godot の `user://` パスを安全に解決し、スロット保存や圧縮・暗号化パイプラインと組み合わせて利用できる。

```csharp
using UnityKits.SaveData.Persistence;

var backend = GodotSaveBackend
    .Create("user://PlayerData")
    .WithSlot(0);

await using var session = await GameSaveSession.OpenAsync(backend);
session.Profile.Replace(new PlayerProfile { Name = "Alice", Level = 10 });
await session.CommitAsync();
```

## 任意アダプタ

```csharp
// R3
session.Profile.ObserveValue().Subscribe(p => UpdateHud(p)).AddTo(disposables);
session.Items.ObserveCount().Subscribe(c => UpdateBadge(c)).AddTo(disposables);
session.ObserveIsDirty().Subscribe(d => UpdateIndicator(d)).AddTo(disposables);

// VContainer
builder
    .RegisterSaveData<GameSaveSession>()
    .WithRelativeFolder("PlayerData")
    .WithSlot(0)
    .WithCompression()
    .WithEncryption(passphrase)
    .WithValidator(s => { /* ... */ });

// Debug
session.BindDebug(signalHost).AddTo(disposables);
```

## 暗号化と集合認証

`EncryptedSaveBackend` は各文書の暗号化および MAC 検証に加えて、保存束全体を対象とする集合認証レコード `~seal` を生成・検証する。集合タグにはスロット番号、世代番号、物理保護フラグ、`formatVersion`、全論理キーと格納暗号文が織り込まれるため、文書の部分差替え・欠落・追加、別スロットからの丸ごと移植、世代や `formatVersion` の書き換え、`~seal` の除去はすべて `SaveTamperDetectedException` として検知される。

`CompressedSaveBackend` と `EncryptedSaveBackend` はどちらも `IGenerationBackend` を透過転送するため、圧縮を内側にして暗号化を外側にする構成と、暗号化を内側にして圧縮を外側にする構成のどちらでも集合認証が機能する。圧縮効率の観点では `WithCompression().WithEncryption(...)` の順を基本とする。

なお、同一スロットのディレクトリ全体を過去の正当な世代へ丸ごと巻き戻すリプレイ攻撃は、ローカルの MAC 検証単独では検知できない。巻戻し対策が必要な場合は、サーバー側の世代管理や外部の単調増加カウンタと併用する。

## テスト実行

```bash
dotnet test packages/SaveData/SaveData.slnx --nologo -warnaserror
```
