using MemoryPack;
using UnityKits.SaveData.Schema;

namespace UnityKits.SaveData.Editor.Tests
{
    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class SampleItem
    {
        [PlayerDataKey]
        [MemoryPackOrder(0)]
        public string ItemId { get; set; } = string.Empty;

        [MemoryPackOrder(1)]
        public int Count { get; set; }
    }

    [PlayerDataSession]
    [PlayerDataSingle(typeof(SampleProfile))]
    [PlayerDataSingle(typeof(SampleStats), "Stats")]
    [PlayerDataCollection(typeof(SampleItem), "Items", Key = "items-v1")]
    public sealed partial class SampleEditorSession { }

    // 以下の宣言には [PlayerDataSession] を付けない。付けるとソースジェネレータの診断がコンパイルエラーになるため

    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class SampleKeyless
    {
        [MemoryPackOrder(0)]
        public int Value { get; set; }
    }

    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class SampleDoubleKeyed
    {
        [PlayerDataKey]
        [MemoryPackOrder(0)]
        public string A { get; set; } = string.Empty;

        [PlayerDataKey]
        [MemoryPackOrder(1)]
        public string B { get; set; } = string.Empty;
    }

    public class SamplePlainDoc
    {
        public int Value { get; set; }
    }

    [PlayerDataCollection(typeof(SampleKeyless))]
    public sealed class SessionWithKeylessCollection { }

    [PlayerDataCollection(typeof(SampleDoubleKeyed))]
    public sealed class SessionWithDoubleKeyedCollection { }

    [PlayerDataSingle(typeof(SampleProfile), "First", Key = "dup")]
    [PlayerDataSingle(typeof(SampleStats), "Second", Key = "dup")]
    public sealed class SessionWithDuplicateStorageKey { }

    [PlayerDataSingle(typeof(SamplePlainDoc))]
    public sealed class SessionWithNonMemoryPackableDocument { }

    [PlayerDataSingle(typeof(SampleProfile), "LastLoadedFormatVersion")]
    [PlayerDataSingle(typeof(SampleStats), "IsDirty")]
    [PlayerDataSingle(typeof(SampleProfile), "DocumentKeys")]
    [PlayerDataSingle(typeof(SampleStats), "ResetToDefaults")]
    [PlayerDataSingle(typeof(SampleProfile), "CurrentFormatVersion")]
    public sealed class SessionWithReservedNames { }

    [PlayerDataSingle(typeof(SampleWideDocV1), "Wide")]
    public sealed class SessionWithWideDoc { }
}
