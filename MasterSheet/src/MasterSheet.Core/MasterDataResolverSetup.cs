using System;
using System.Threading;
using MessagePack;
using MessagePack.Resolvers;

namespace UnityKits.MasterSheet.Core;

internal static class MasterDataResolverSetup
{
    static int _registered;

    public static void EnsureRegisteredResolvers(IFormatterResolver masterMemoryResolver)
    {
        if (masterMemoryResolver == null)
        {
            throw new ArgumentNullException(nameof(masterMemoryResolver));
        }

        if (Interlocked.Exchange(ref _registered, 1) != 0)
        {
            return;
        }

        StaticCompositeResolver.Instance.Register(masterMemoryResolver, StandardResolver.Instance);

        MessagePackSerializer.DefaultOptions = MessagePackSerializer.DefaultOptions.WithResolver(StaticCompositeResolver.Instance);
    }
}
