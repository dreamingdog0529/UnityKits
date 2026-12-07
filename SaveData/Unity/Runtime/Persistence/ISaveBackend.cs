using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SaveData.Persistence;

public interface ISaveBackend
{
    ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default);

    ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default);
}
