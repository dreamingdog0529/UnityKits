using System;
using Cysharp.Threading.Tasks;
using MasterMemory;
using UnityEngine;
using UnityKits.MasterSheet.Core;
using UnityKits.MasterSheet.Unity;

namespace YourGame.Master;

public sealed class MasterDataBootstrap : MonoBehaviour
{
    [SerializeField]
    MasterDataRuntimeSettings runtimeSettings = null!;

    MasterDataProvider<MemoryDatabase> provider = null!;

    async void Start()
    {
        MasterDataResolverSetup.EnsureRegisteredResolvers(MasterMemoryResolver.Instance);

        provider = new MasterDataProvider<MemoryDatabase>(runtimeSettings, bytes => new MemoryDatabase(bytes));

        await provider.LoadAsync(destroyCancellationToken);

        Debug.Log($"Master data loaded. Address={runtimeSettings.Address}");
    }
}
