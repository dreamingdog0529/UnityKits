using System.Linq;
using NUnit.Framework;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel.Tests;

public sealed class WaitSharedReadTests
{
    private sealed class CountingSampledReader : ISampledSourceReader
    {
        internal int _readCount;

        internal long _producedAt = 100;

        public SampledDocument? Read()
        {
            _readCount++;
            return new SampledDocument(
                new SourceDocument(
                    ValueArray<NamedField>.From(
                        new[] { new NamedField("flag", FieldValue.Of(true)) }
                    )
                ),
                _producedAt
            );
        }
    }

    private static KernelFixture WithSampledSource(out CountingSampledReader reader)
    {
        var fixture = new KernelFixture(start: false);
        reader = new CountingSampledReader();
        fixture.Runtime.Bootstrap.RegisterStateSource(
            new StateSourceRegistration(
                new StateSourceKey("sampled"),
                new StateSourceContractDescriptor(
                    new StateSourceContractRef(
                        new StateSourceContractId("sampled"),
                        new ContractVersion(1, 0)
                    ),
                    ValueArray<SourceFieldSchema>.From(
                        new[]
                        {
                            new SourceFieldSchema("flag", FieldType.Boolean, Sensitivity.Standard),
                        }
                    ),
                    agentVisible: true,
                    recordVisible: true,
                    maxDocumentBytes: 4096
                ),
                StateSourceClass.Sampled,
                reader,
                freshnessBoundLogicalTime: 1_000_000
            )
        );
        fixture.Runtime.Start(fixture.Executor);
        return fixture;
    }

    [Test]
    public void EveryArmedWaitReadsTheSampledSourceFreshlyOnARevisionAdvance()
    {
        var fixture = WithSampledSource(out var reader);
        var observer = new RecordingWaitObserver();
        for (var i = 0; i < 3; i++)
        {
            fixture.Runtime.Control.ArmWait(
                KernelFixture._labelExists,
                KernelFixture._agent,
                long.MaxValue,
                observer
            );
        }

        fixture.PumpUntilIdle();
        var readsAfterArming = reader._readCount;
        Assert.That(readsAfterArming, Is.GreaterThanOrEqualTo(3), "each arm evaluates immediately");

        fixture.PublishInventory(1); // リビジョンが進みます
        fixture.PumpUntilIdle();

        Assert.That(
            reader._readCount - readsAfterArming,
            Is.GreaterThanOrEqualTo(3),
            "sampled sources are read at materialization time: one fresh read per wait, never shared"
        );
        Assert.That(observer.Resolutions, Is.Empty, "the label predicate stays unsatisfied");
    }

    [Test]
    public void SharedReadsAnswerWaitsIdenticallyToPerWaitReads()
    {
        // 共有読み取りの経路の動きの一致です（サンプリングするソースなし）。変更で述語が満たされる
        // ようになった待ちは、進行のときに全部解決します。前とまったく同じです。
        //
        var fixture = new KernelFixture();
        var observer = new RecordingWaitObserver();
        for (var i = 0; i < 8; i++)
        {
            fixture.Runtime.Control.ArmWait(
                KernelFixture._labelExists,
                KernelFixture._agent,
                long.MaxValue,
                observer
            );
        }

        fixture.PumpUntilIdle();
        Assert.That(observer.Resolutions, Is.Empty);

        // labelExists は nodes/save/attributes/label と "Saved" を比べるものです。
        fixture.Runtime.Registry.UpdateAttributes(
            fixture.SaveNode,
            ValueArray<NodeAttribute>.From(
                new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }
            ),
            observer: null
        );
        fixture.PumpUntilIdle();

        Assert.That(
            observer.Resolutions.Count,
            Is.EqualTo(8),
            "every wait saw the satisfying state"
        );
        Assert.That(
            observer.Resolutions.Select(pair => pair.Resolution).Distinct().Single(),
            Is.EqualTo(PredicateResolution.Satisfied)
        );
    }
}
