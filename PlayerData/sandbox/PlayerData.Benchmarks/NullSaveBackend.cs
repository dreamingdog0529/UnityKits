using System.Threading;
using System.Threading.Tasks;
using UnityKits.PlayerData.Persistence;

namespace UnityKits.PlayerData.Benchmarks;

internal sealed class NullSaveBackend : ISaveBackend
{
    public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) => new((SaveBundle?)null);

    public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) => default;
}
