using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class WaitSharedReadTests
{
    private sealed class CountingSampledReader : ISampledSourceReader
    {
        internal int _readCount;

        internal long _producedAt = 100;

        public SampledDocument? Read()
        {
            _readCount++;
            return new SampledDocument(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("flag", FieldValue.Of(true)) })), _producedAt);
        }
    }

    private static KernelFixture WithSampledSource(out CountingSampledReader reader)
    {
        var fixture = new KernelFixture(start: false);
        reader = new CountingSampledReader();
        fixture.Runtime.Bootstrap.RegisterStateSource(new StateSourceRegistration(new StateSourceKey("sampled"), new StateSourceContractDescriptor(new StateSourceContractRef(new StateSourceContractId("sampled"), new ContractVersion(1, 0)), ImmutableArray.CreateRange(new[] { new SourceFieldSchema("flag", FieldType.Boolean, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.Sampled, reader, freshnessBoundLogicalTime: 1_000_000));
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
            fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture.LabelExistsDefinition, KernelFixture._agent, long.MaxValue, observer);
        }

        fixture.AdvanceUntilIdle();
        var readsAfterArming = reader._readCount;
        Assert.That(readsAfterArming, Is.GreaterThanOrEqualTo(3), "each arm evaluates immediately");

        fixture.PublishInventory(1); // リビジョンが進みます
        fixture.AdvanceUntilIdle();

        Assert.That(reader._readCount - readsAfterArming, Is.GreaterThanOrEqualTo(3), "sampled sources are read at materialization time: one fresh read per wait, never shared");
        Assert.That(observer.Resolutions, Is.Empty, "the label predicate stays unsatisfied");
    }

    [Test]
    public void SharedReadsAnswerWaitsIdenticallyToPerWaitReads()
    {
        var fixture = new KernelFixture();
        var observer = new RecordingWaitObserver();
        for (var i = 0; i < 8; i++)
        {
            fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture.LabelExistsDefinition, KernelFixture._agent, long.MaxValue, observer);
        }

        fixture.AdvanceUntilIdle();
        Assert.That(observer.Resolutions, Is.Empty);

        fixture.Runtime.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Saved"), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Resolutions.Count, Is.EqualTo(8), "every wait saw the satisfying state");
        Assert.That(observer.Resolutions.Select(pair => pair.Resolution).Distinct().Single(), Is.EqualTo(PredicateResolution.Satisfied));
    }
}
