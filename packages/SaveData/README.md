# UnityKits.SaveData

セッション中心のスレッドセーフなプレイヤーセーブデータ基盤（Unity 6000.6）。

## パッケージ構成（v0.10.0）

- **`UnityKits.SaveData`**（`Unity/Runtime/`）: コアおよび Unity 機能統合アセンブリ。`IDoc<T>` / `IBag<TKey, T>` / `SaveSession` / `ISaveBackend` / `DirectorySaveBackend` / `SlotSaveBackend` / `InMemorySaveBackend` / `CompressedSaveBackend` / `EncryptedSaveBackend` / `SaveBackend` Fluent パイプライン / `SaveMigration` / `Validation` / `UnitySaveBackend` / `PlayerDataAutoSave` / `LiveSessionRegistry`。
- **`UnityKits.SaveData.SourceGenerator`**（`Unity/Analyzers/`、`RoslynAnalyzer`）: `[PlayerDataSession]` / `[PlayerDataSingle]` / `[PlayerDataCollection]` / `[PlayerDataKey]` から型安全なセッションクラスを自動生成。
- **`UnityKits.SaveData.R3`**（`Unity/Runtime/R3/`、`UNITYKITS_SAVEDATA_R3`）: 未購読コスト 0 の `ObserveValue` / `ObserveChanged` / `ObserveCount` / `ObserveIsDirty` / `ObserveLoaded` / `ObserveCommitted`。
- **`UnityKits.SaveData.VContainer`**（`Unity/Runtime/VContainer/`、`UNITYKITS_SAVEDATA_VCONTAINER`）: `UniTask` 非依存の Fluent 登録 `builder.RegisterSaveData<TSession>()`。
- **`UnityKits.SaveData.Debug`**（`Unity/Runtime/Debug/`、`UNITYKITS_SAVEDATA_DEBUG`）: `session.BindDebug(host)` によるライブスナップショットと `commit` / `reload` / `resetToDefaults` コントロール。
- **`UnityKits.SaveData.Editor`**（`packages/SaveData/Unity.Editor/`、`com.dreamingdog0529.savedata.editor`）: セーブデータビューアおよびライブ編集エディタ拡張。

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

## テスト実行

```bash
dotnet test packages/SaveData/SaveData.slnx --nologo -warnaserror
```
