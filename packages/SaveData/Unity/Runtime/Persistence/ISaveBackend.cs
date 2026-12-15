using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SaveData.Persistence;

public interface ISaveBackend
{
    ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default);

    ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default);
}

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
