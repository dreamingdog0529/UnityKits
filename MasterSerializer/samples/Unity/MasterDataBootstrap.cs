using MasterMemory;
using MessagePack.Resolvers;
using UnityEngine;
using UnityKits.MasterSerializer;
using UnityKits.MasterSerializer.Addressables;
using UnityKits.MasterSerializer.Unity;

namespace YourGame.Master;

public sealed class MasterDataBootstrap : MonoBehaviour
{
    [SerializeField]
    MasterDataRuntimeSettings _runtimeSettings = null!;

    MasterDataProvider<MemoryDatabase>? _provider;

    async void Start()
    {
        var resolver = CompositeResolver.Create(MasterMemoryResolver.Instance, StandardResolver.Instance);
        _provider = MasterDataProvider
            .Create(bytes => new MemoryDatabase(bytes, internString: true, formatterResolver: resolver))
            .WithAddressables(_runtimeSettings)
            .Build();

        await _provider.LoadAsync(destroyCancellationToken);

        Debug.Log($"Master data loaded. Address={_runtimeSettings.Address}");
    }

    void OnDestroy()
    {
        _provider?.Dispose();
    }
}
