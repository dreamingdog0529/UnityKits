using System;

namespace UnityKits.PlayerData.Sessions;

// 戻り値は IDisposable ではなく具象の struct にする。インターフェースを返す形にすると struct がボックス化され、この型がなくそうとしている確保が戻ってしまうため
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
