#nullable enable
using System;
using UnityEngine;

namespace UnityKits.Assets
{
    public interface IAssetLease<out T> : IDisposable
        where T : UnityEngine.Object
    {
        T Asset { get; }
    }
}
