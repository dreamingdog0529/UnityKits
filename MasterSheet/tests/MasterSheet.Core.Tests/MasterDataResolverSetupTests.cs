using NUnit.Framework;

namespace MasterSheet.Core.Tests;

public class MasterDataResolverSetupTests
{
    [Test]
    public void EnsureRegisteredResolvers_CalledTwice_DoesNotThrow()
    {
        Assert.DoesNotThrow(() =>
        {
            MasterDataResolverSetup.EnsureRegisteredResolvers(MasterMemoryResolver.Instance);
            MasterDataResolverSetup.EnsureRegisteredResolvers(MasterMemoryResolver.Instance);
        });
    }
}
