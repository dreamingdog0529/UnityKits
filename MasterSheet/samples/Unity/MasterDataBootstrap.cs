using System;
using Cysharp.Threading.Tasks;
using MasterSheet.Core;
using MasterSheet.Unity;
using UnityEngine;
using YourGame.MasterMemory; // MasterMemoryResolver が生成される名前空間です。自分のものに合わせて変えてください

namespace YourGame.Master;

public sealed class MasterDataBootstrap : MonoBehaviour
{
    [SerializeField]
    MasterDataRuntimeSettings runtimeSettings = null!;

    MasterDataProvider<MemoryDatabase> provider = null!;

    async void Start()
    {
        MasterDataResolverSetup.EnsureRegisteredResolvers(MasterMemoryResolver.Instance);

        provider = new MasterDataProvider<MemoryDatabase>();
        var initializer = new MasterDataInitializer<MemoryDatabase>(
            provider,
            runtimeSettings,
            bytes => new MemoryDatabase(bytes)
        );

        await initializer.LoadAsync(destroyCancellationToken);

        Debug.Log($"Master data loaded. Address={runtimeSettings.Address}");
    }
}
