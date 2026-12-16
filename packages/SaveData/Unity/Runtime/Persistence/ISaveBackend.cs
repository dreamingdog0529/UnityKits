using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SaveData.Persistence;

/// <summary>
/// 永続化バックエンドの最小契約。
/// ReadAsync は保存先が真に不在のときのみ null を返し、取得不能や破損は例外で通知する。
/// </summary>
public interface ISaveBackend
{
    ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default);

    ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default);
}

/// <summary>
/// バックエンドが発行・所有する世代スタンプ。呼び出し側が任意に偽造せず、
/// バックエンドから受け取った値を認証タグや楽観ロックの照合にそのまま使用する。
/// </summary>
public readonly struct SaveStamp : IEquatable<SaveStamp>
{
    public SaveStamp(int? slot, long generation, bool legacy, bool isSealed)
    {
        Slot = slot;
        Generation = generation;
        Legacy = legacy;
        Sealed = isSealed;
    }

    public int? Slot { get; }

    public long Generation { get; }

    public bool Legacy { get; }

    public bool Sealed { get; }

    public bool Equals(SaveStamp other) =>
        Slot == other.Slot && Generation == other.Generation && Legacy == other.Legacy && Sealed == other.Sealed;

    public override bool Equals(object? obj) => obj is SaveStamp other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Slot, Generation, Legacy, Sealed);

    public static bool operator ==(SaveStamp left, SaveStamp right) => left.Equals(right);

    public static bool operator !=(SaveStamp left, SaveStamp right) => !left.Equals(right);

    public override string ToString() =>
        string.Format(
            CultureInfo.InvariantCulture,
            "SaveStamp {{ Slot = {0}, Generation = {1}, Legacy = {2}, Sealed = {3} }}",
            Slot,
            Generation,
            Legacy,
            Sealed
        );
}

public enum SaveReadOutcome
{
    NotFound = 0,
    Loaded = 1,
    LoadedFallback = 2,
}

public enum SaveRootSealState
{
    Unsealed = 0,
    Sealed = 1,
    Indeterminate = 2,
}

public sealed class SaveGenerationMetadata
{
    public SaveGenerationMetadata(SaveStamp stamp, bool fellBack, IReadOnlyList<long> skippedGenerations)
    {
        Stamp = stamp;
        FellBack = fellBack;
        SkippedGenerations = skippedGenerations ?? throw new ArgumentNullException(nameof(skippedGenerations));
    }

    public SaveStamp Stamp { get; }

    public long Generation => Stamp.Generation;

    public bool IsLegacy => Stamp.Legacy;

    public bool IsSealed => Stamp.Sealed;

    public bool FellBack { get; }

    public IReadOnlyList<long> SkippedGenerations { get; }
}

public sealed class SaveReadResult
{
    public static SaveReadResult NotFound { get; } = new(SaveReadOutcome.NotFound, null, null);

    public SaveReadResult(SaveReadOutcome outcome, SaveBundle? bundle, SaveGenerationMetadata? metadata)
    {
        Outcome = outcome;
        Bundle = bundle;
        Metadata = metadata;
    }

    public SaveReadOutcome Outcome { get; }

    public SaveBundle? Bundle { get; }

    public SaveGenerationMetadata? Metadata { get; }

    public bool Found => Bundle is not null;

    public static SaveReadResult Loaded(SaveBundle bundle, SaveStamp stamp)
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        return new SaveReadResult(
            SaveReadOutcome.Loaded,
            bundle,
            new SaveGenerationMetadata(stamp, fellBack: false, Array.Empty<long>())
        );
    }

    public static SaveReadResult Fallback(SaveBundle bundle, SaveStamp stamp, IReadOnlyList<long> skippedGenerations)
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        return new SaveReadResult(
            SaveReadOutcome.LoadedFallback,
            bundle,
            new SaveGenerationMetadata(stamp, fellBack: true, skippedGenerations)
        );
    }
}

public sealed class SaveWriteResult
{
    public SaveWriteResult(SaveStamp stamp)
    {
        Stamp = stamp;
    }

    public SaveStamp Stamp { get; }
}

/// <summary>
/// 世代番号と封印状態を伴う物理バックエンド契約。
/// prepare と verify はバックエンドの排他制御内で呼ばれる純変換コールバックであり、
/// 同一バックエンドへの再入や外部 I/O を行ってはならない。
/// stamp の採番と seal 属性の所有はバックエンド側に属し、seal: true は検証コールバックによる
/// 真正性検査を伴う呼び出し元のみが指定できる。
/// </summary>
public interface IGenerationBackend : ISaveBackend
{
    ValueTask<SaveBundle?> ReadVerifiedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    );

    ValueTask WritePreparedAsync(
        bool seal,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    );
}

/// <summary>
/// 採用世代の観測と期待世代による楽観排他を提供する拡張バックエンド契約。
/// </summary>
public interface IVersionedSaveBackend : ISaveBackend
{
    ValueTask<SaveReadResult> ReadDetailedAsync(CancellationToken cancellationToken = default);

    ValueTask<SaveWriteResult> WriteConditionalAsync(
        SaveBundle bundle,
        long? expectedGeneration,
        CancellationToken cancellationToken = default
    );
}

/// <summary>
/// 世代スタンプ付き検証読取と楽観排他書込を統合した拡張契約。
/// </summary>
public interface IVersionedGenerationBackend : IGenerationBackend, IVersionedSaveBackend
{
    ValueTask<SaveReadResult> ReadVerifiedDetailedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    );

    ValueTask<SaveWriteResult> WritePreparedConditionalAsync(
        bool seal,
        long? expectedGeneration,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    );
}
