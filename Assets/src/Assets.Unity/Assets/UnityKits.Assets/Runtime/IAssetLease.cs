#nullable enable
using System;
using UnityEngine;

namespace UnityKits.Assets
{
    /// <summary>
    /// アセットのリース。取得した側の所有権（参照）を表す。
    /// リースを保持している間、そのアセットは解放されない。リースを破棄すると参照が減り、
    /// 最後のリースとローダ自身の保持が無くなった時点で実アセットが解放される。
    /// 発行したローダが破棄されるとリースは無効になり、<see cref="Asset"/> へのアクセスは例外になる。
    /// </summary>
    public interface IAssetLease<out T> : IDisposable
        where T : UnityEngine.Object
    {
        /// <summary>リースが保持するアセット</summary>
        T Asset { get; }
    }
}
