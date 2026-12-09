using System;

namespace UnityKits.SaveData.Sessions;

public struct SuppressionScope : IDisposable
{
    private SaveSession? _owner;

    internal SuppressionScope(SaveSession owner) => _owner = owner;

    public void Dispose()
    {
        var owner = _owner;
        _owner = null;
        owner?.EndSuppress();
    }
}
