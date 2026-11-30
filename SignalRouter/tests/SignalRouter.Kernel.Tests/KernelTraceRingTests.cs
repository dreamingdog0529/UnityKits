using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel.Tests;

public sealed class KernelTraceRingTests
{
    private static readonly RuntimeIncarnationId Incarnation = new("inc-1");

    private static SemanticEvent Event(string code) =>
        new(new EventKind("StateTransition"), Incarnation, EventCausation.None, detailCode: code);

    private static List<string> Rendered(KernelTraceRing ring) =>
        ring.Snapshot().Select(e => e.Kind.Value + ":" + (e.DetailCode ?? "-")).ToList();

    [Test]
    public void EventsAreRetainedInEmissionOrderUnderCapacity()
    {
        var ring = new KernelTraceRing(capacity: 8, byteCapacity: 1024 * 1024);
        for (var i = 0; i < 5; i++)
        {
            ring.Emit(Event("E" + i));
        }

        Assert.That(
            Rendered(ring),
            Is.EqualTo(
                new[]
                {
                    "StateTransition:E0",
                    "StateTransition:E1",
                    "StateTransition:E2",
                    "StateTransition:E3",
                    "StateTransition:E4",
                }
            )
        );
        Assert.That(ring.TotalDropped, Is.EqualTo(0));
    }

    [Test]
    public void CountOverflowDropsOldestAndStandsAGapAtTheLossPoint()
    {
        var ring = new KernelTraceRing(capacity: 4, byteCapacity: 1024 * 1024);
        for (var i = 0; i < 5; i++)
        {
            ring.Emit(Event("E" + i));
        }

        // 容量は 4 です。5つ目の emit で E0 と E1 が追い出されて（容量 - 1 まで。1枠は
        // マーカー用に空けてあります）、ギャップが末尾の前に立ちます。
        Assert.That(
            Rendered(ring),
            Is.EqualTo(
                new[]
                {
                    "TraceGap:Dropped2",
                    "StateTransition:E2",
                    "StateTransition:E3",
                    "StateTransition:E4",
                }
            )
        );
        Assert.That(ring.TotalDropped, Is.EqualTo(2));
    }

    [Test]
    public void AnEvictedGapMarkerIsReplacedAndNeverCountedAsALostEvent()
    {
        var ring = new KernelTraceRing(capacity: 4, byteCapacity: 1024 * 1024);
        for (var i = 0; i < 5; i++)
        {
            ring.Emit(Event("E" + i));
        }

        Assert.That(ring.TotalDropped, Is.EqualTo(2), "sanity: the first overflow dropped E0, E1");

        // 次の emit では古いマーカー（帳簿上のもので、失われたイベントとしては数えません）と
        // E2（こちらは数えます）が追い出されて、新しいまとまりの件数を持った新しいマーカーが
        // 失われた場所に立ちます。
        ring.Emit(Event("E5"));

        Assert.That(
            Rendered(ring),
            Is.EqualTo(
                new[]
                {
                    "TraceGap:Dropped1",
                    "StateTransition:E3",
                    "StateTransition:E4",
                    "StateTransition:E5",
                }
            )
        );
        Assert.That(ring.TotalDropped, Is.EqualTo(3), "the marker itself never inflates the count");
    }

    [Test]
    public void SustainedOverflowKeepsExactlyOneLeadingGapWithTheLatestBatchCount()
    {
        var ring = new KernelTraceRing(capacity: 4, byteCapacity: 1024 * 1024);
        for (var i = 0; i < 12; i++)
        {
            ring.Emit(Event("E" + i));
        }

        var rendered = Rendered(ring);
        Assert.That(rendered.Count(line => line.StartsWith("TraceGap")), Is.LessThanOrEqualTo(1));
        Assert.That(
            rendered[^1],
            Is.EqualTo("StateTransition:E11"),
            "the newest event always survives"
        );
        Assert.That(
            ring.TotalDropped + rendered.Count(line => !line.StartsWith("TraceGap")),
            Is.EqualTo(12),
            "every emitted event is either retained or counted as dropped"
        );
    }

    [Test]
    public void ByteOverflowEvictsUntilTheBudgetHoldsAndMarksTheGap()
    {
        // 各イベントの見積もりは 64 + kind + incarnation + detail です。バイト数の上限を
        // きつくすると、件数が容量よりずっと少なくても追い出しが起きます。
        var ring = new KernelTraceRing(capacity: 64, byteCapacity: 600);
        for (var i = 0; i < 6; i++)
        {
            ring.Emit(Event("E" + i));
        }

        var rendered = Rendered(ring);
        Assert.That(ring.TotalDropped, Is.GreaterThan(0));
        Assert.That(rendered[0], Does.StartWith("TraceGap:Dropped"));
        Assert.That(rendered[^1], Is.EqualTo("StateTransition:E5"));
    }

    [Test]
    public void ACallerEmittedGapKindIsBookkeepingNotACountedLoss()
    {
        // 公開 API は TraceGap 種別のイベントも受け付けます。それを追い出しても
        // TotalDropped が膨らんではいけません（いつもどおり、種別ベースで数えます）。
        var ring = new KernelTraceRing(capacity: 4, byteCapacity: 1024 * 1024);
        ring.Emit(
            new SemanticEvent(
                new EventKind("TraceGap"),
                Incarnation,
                EventCausation.None,
                detailCode: "Dropped9"
            )
        );
        for (var i = 0; i < 4; i++)
        {
            ring.Emit(Event("E" + i));
        }

        Assert.That(ring.TotalDropped, Is.EqualTo(1), "only E0 was a real loss");
        Assert.That(
            Rendered(ring),
            Is.EqualTo(
                new[]
                {
                    "TraceGap:Dropped1",
                    "StateTransition:E1",
                    "StateTransition:E2",
                    "StateTransition:E3",
                }
            )
        );
    }

    [Test]
    public void SnapshotIsAPointInTimeCopy()
    {
        var ring = new KernelTraceRing(capacity: 8, byteCapacity: 1024 * 1024);
        ring.Emit(Event("E0"));
        var before = ring.Snapshot();
        ring.Emit(Event("E1"));

        Assert.That(before.Count, Is.EqualTo(1), "a snapshot never observes later emissions");
        Assert.That(ring.Snapshot().Count, Is.EqualTo(2));
    }
}
