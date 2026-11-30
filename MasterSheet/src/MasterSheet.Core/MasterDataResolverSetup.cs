using System;
using System.Threading;
using MessagePack;
using MessagePack.Resolvers;

namespace MasterSheet.Core;

public static class MasterDataResolverSetup
{
    static int _registered;

    /// <summary>
    /// MasterMemory のリゾルバーを、MessagePack の静的な合成リゾルバーに登録します。
    /// 必要なときだけ呼んでください。全体で共有される <see cref="MessagePackSerializer.DefaultOptions"/> を書き換えます。
    /// </summary>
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

        StaticCompositeResolver.Instance.Register(
            masterMemoryResolver,
            StandardResolver.Instance);

        MessagePackSerializer.DefaultOptions =
            MessagePackSerializer.DefaultOptions.WithResolver(StaticCompositeResolver.Instance);
    }
}
