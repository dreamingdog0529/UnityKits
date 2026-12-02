using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityKits.MasterSheet.Core;
using UnityKits.MasterSheet.Unity;
using YourGame.MasterMemory; // MasterMemoryResolver が生成される名前空間です。自分のものに合わせて変えてください

namespace YourGame.Master;

public sealed class MasterDataBootstrap : MonoBehaviour
{
    [SerializeField]
    MasterDataRuntimeSettings runtimeSettings = null!;

    MasterDataProvider<MemoryDatabase> provider = null!;

    async void Start()
    {
        MasterSyncPipeline.RegisterResolvers(MasterMemoryResolver.Instance);

        provider = new MasterDataProvider<MemoryDatabase>(runtimeSettings, bytes => new MemoryDatabase(bytes));

        await provider.LoadAsync(destroyCancellationToken);

        Debug.Log($"Master data loaded. Address={runtimeSettings.Address}");
    }
}
