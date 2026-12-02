using NUnit.Framework;

namespace UnityKits.MasterSheet.Core.Tests;

public class ResolverRegistrationTests
{
    [Test]
    public void Build_CalledTwice_DoesNotThrow()
    {
        Assert.DoesNotThrow(() =>
        {
            MasterDataBuilder.Build(new DatabaseBuilder(), builder =>
                ((DatabaseBuilder)builder).Append(
                    new[]
                    {
                        new SampleMaster
                        {
                            Id = 1,
                            Name = "a",
                            Value = 1,
                        },
                    }
                )
            );
            MasterDataBuilder.Build(new DatabaseBuilder(), builder =>
                ((DatabaseBuilder)builder).Append(
                    new[]
                    {
                        new SampleMaster
                        {
                            Id = 2,
                            Name = "b",
                            Value = 2,
                        },
                    }
                )
            );
        });
    }
}
