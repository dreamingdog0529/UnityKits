using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.LitMotionExtensions.Tests
{
    public class MotionSlotRegistryTests
    {
        private FakeMotionEngine _engine = null!;
        private MotionSlotRegistry<int, FakeHandle, FakeHandleAdapter> _registry = null!;

        [SetUp]
        public void SetUp()
        {
            _engine = new FakeMotionEngine();
            _registry = MotionSlotRegistry
                .Create<int, FakeHandle, FakeHandleAdapter>(new FakeHandleAdapter(_engine))
                .Build();
        }

        [Test]
        public void ClaimReplacesPreviousWithCancelByDefault()
        {
            FakeHandle first = _engine.Start();
            FakeHandle second = _engine.Start();

            Assert.That(_registry.Claim(1, MotionProperty.Position, first), Is.True);
            Assert.That(_registry.Claim(1, MotionProperty.Position, second), Is.True);

            Assert.That(_engine.IsActive(first), Is.False);
            Assert.That(_engine.GetState(first).CancelCount, Is.EqualTo(1));
            Assert.That(_engine.GetState(first).CompleteCount, Is.EqualTo(0));
            Assert.That(_engine.IsActive(second), Is.True);
            Assert.That(_registry.TryGet(1, MotionProperty.Position, out FakeHandle current), Is.True);
            Assert.That(current, Is.EqualTo(second));
            Assert.That(_registry.TotalRegisteredCount, Is.EqualTo(2));
            Assert.That(_registry.TotalReplacedCount, Is.EqualTo(1));
            Assert.That(_registry.TotalCanceledCount, Is.EqualTo(1));
        }

        [Test]
        public void ClaimWithCompleteBehaviorCompletesPreviousInsteadOfCanceling()
        {
            FakeHandle first = _engine.Start();
            FakeHandle second = _engine.Start();

            _registry.Claim(1, MotionProperty.Alpha, first);
            _registry.Claim(1, MotionProperty.Alpha, second, ReplaceBehavior.Complete);

            Assert.That(_engine.IsActive(first), Is.False);
            Assert.That(_engine.GetState(first).CancelCount, Is.EqualTo(0));
            Assert.That(_engine.GetState(first).CompleteCount, Is.EqualTo(1));
            Assert.That(_engine.IsActive(second), Is.True);
            Assert.That(_registry.TotalReplacedCount, Is.EqualTo(1));
            Assert.That(_registry.TotalCompletedCount, Is.EqualTo(1));
        }

        [Test]
        public void SameTargetDifferentPropertiesAndDifferentTargetsRunInParallel()
        {
            FakeHandle pos = _engine.Start();
            FakeHandle scale = _engine.Start();
            FakeHandle otherPos = _engine.Start();

            _registry.Claim(1, MotionProperty.Position, pos);
            _registry.Claim(1, MotionProperty.LocalScale, scale);
            _registry.Claim(2, MotionProperty.Position, otherPos);

            Assert.That(_engine.IsActive(pos), Is.True);
            Assert.That(_engine.IsActive(scale), Is.True);
            Assert.That(_engine.IsActive(otherPos), Is.True);
            Assert.That(_registry.ActiveEntryCount, Is.EqualTo(3));
        }

        [Test]
        public void RegisteringSameHandleTwiceIsIdempotent()
        {
            FakeHandle handle = _engine.Start();

            Assert.That(_registry.Claim(1, MotionProperty.Position, handle), Is.True);
            Assert.That(_registry.Claim(1, MotionProperty.Position, handle), Is.True);

            Assert.That(_engine.IsActive(handle), Is.True);
            Assert.That(_engine.GetState(handle).CancelCount, Is.EqualTo(0));
            Assert.That(_registry.EntryCount, Is.EqualTo(1));
            Assert.That(_registry.TotalRegisteredCount, Is.EqualTo(1));
        }

        [Test]
        public void InactiveHandleOrDeadTargetStopsExistingAndDoesNotRegister()
        {
            FakeHandle existing = _engine.Start();
            _registry.Claim(1, MotionProperty.Position, existing);

            bool registered = _registry.Claim(1, MotionProperty.Position, default);
            Assert.That(registered, Is.False);
            Assert.That(_engine.IsActive(existing), Is.False);
            Assert.That(_registry.EntryCount, Is.EqualTo(0));

            FakeHandle second = _engine.Start();
            _registry.Claim(1, MotionProperty.Position, second);
            FakeHandle third = _engine.Start();
            bool registeredDead = _registry.Claim(1, MotionProperty.Position, third, isTargetAlive: false);

            Assert.That(registeredDead, Is.False);
            Assert.That(_engine.IsActive(second), Is.False);
            Assert.That(_engine.IsActive(third), Is.True);
            Assert.That(_registry.EntryCount, Is.EqualTo(0));
        }

        [Test]
        public void ReentrantClaimFromOnCancelIsReplacedByOutermostClaim()
        {
            FakeHandle reentrant = default;
            FakeHandle first = _engine.Start(onCancel: () =>
            {
                reentrant = _engine.Start();
                _registry.Claim(1, MotionProperty.Position, reentrant);
            });
            _registry.Claim(1, MotionProperty.Position, first);

            FakeHandle second = _engine.Start();
            _registry.Claim(1, MotionProperty.Position, second);

            Assert.That(_engine.IsActive(first), Is.False);
            Assert.That(_engine.IsActive(reentrant), Is.False);
            Assert.That(_engine.IsActive(second), Is.True);
            Assert.That(_registry.TryGet(1, MotionProperty.Position, out FakeHandle active), Is.True);
            Assert.That(active, Is.EqualTo(second));
        }

        [Test]
        public void InfiniteReentrancyThrowsInvalidOperationException()
        {
            MotionSlotRegistry<int, FakeHandle, FakeHandleAdapter> custom = MotionSlotRegistry
                .Create<int, FakeHandle, FakeHandleAdapter>(new FakeHandleAdapter(_engine))
                .WithMaxReentrancyDepth(4)
                .Build();

            void StartRecursive()
            {
                FakeHandle handle = _engine.Start(onCancel: StartRecursive);
                custom.Claim(1, MotionProperty.Position, handle);
            }

            StartRecursive();

            Assert.That(
                () => custom.Claim(1, MotionProperty.Position, _engine.Start()),
                Throws.TypeOf<InvalidOperationException>()
            );
        }

        [Test]
        public void CancelAndCompleteOperationsStopTargetOrAllMotions()
        {
            FakeHandle t1Pos = _engine.Start();
            FakeHandle t1Scale = _engine.Start();
            FakeHandle t2Pos = _engine.Start();
            FakeHandle t2Alpha = _engine.Start();

            _registry.Claim(1, MotionProperty.Position, t1Pos);
            _registry.Claim(1, MotionProperty.LocalScale, t1Scale);
            _registry.Claim(2, MotionProperty.Position, t2Pos);
            _registry.Claim(2, MotionProperty.Alpha, t2Alpha);

            Assert.That(_registry.Cancel(1, MotionProperty.Position), Is.True);
            Assert.That(_registry.Cancel(1, MotionProperty.Position), Is.False);
            Assert.That(_engine.GetState(t1Pos).CancelCount, Is.EqualTo(1));

            Assert.That(_registry.CompleteAll(1), Is.EqualTo(1));
            Assert.That(_engine.GetState(t1Scale).CompleteCount, Is.EqualTo(1));
            Assert.That(_engine.IsActive(t2Pos), Is.True);

            Assert.That(_registry.CancelAll(), Is.EqualTo(2));
            Assert.That(_registry.EntryCount, Is.EqualTo(0));
            Assert.That(_engine.GetState(t2Pos).CancelCount, Is.EqualTo(1));
            Assert.That(_engine.GetState(t2Alpha).CancelCount, Is.EqualTo(1));
        }

        [Test]
        public void EventsFireForRegisterReplaceStopAndEntryCountChanged()
        {
            var registered = new List<MotionSlotEvent<int, FakeHandle>>();
            var replaced = new List<MotionSlotEvent<int, FakeHandle>>();
            var stopped = new List<MotionSlotEvent<int, FakeHandle>>();
            var counts = new List<int>();

            _registry.MotionRegistered += e => registered.Add(e);
            _registry.MotionReplaced += e => replaced.Add(e);
            _registry.MotionStopped += e => stopped.Add(e);
            _registry.EntryCountChanged += c => counts.Add(c);

            FakeHandle first = _engine.Start();
            FakeHandle second = _engine.Start();

            _registry.Claim(10, MotionProperty.Color, first);
            _registry.Claim(10, MotionProperty.Color, second, ReplaceBehavior.Complete);
            _registry.Cancel(10, MotionProperty.Color);

            Assert.That(registered, Has.Count.EqualTo(2));
            Assert.That(replaced, Has.Count.EqualTo(1));
            Assert.That(replaced[0].Handle, Is.EqualTo(second));
            Assert.That(replaced[0].PreviousHandle, Is.EqualTo(first));
            Assert.That(replaced[0].StopReason, Is.EqualTo(MotionStopReason.ReplacedByComplete));

            Assert.That(stopped, Has.Count.EqualTo(2));
            Assert.That(stopped[0].StopReason, Is.EqualTo(MotionStopReason.ReplacedByComplete));
            Assert.That(stopped[1].StopReason, Is.EqualTo(MotionStopReason.Canceled));
            Assert.That(counts[counts.Count - 1], Is.EqualTo(0));
        }

        [Test]
        public void AdaptiveSweepRemovesInactiveEntriesAndRescalesThreshold()
        {
            MotionSlotRegistry<int, FakeHandle, FakeHandleAdapter> custom = MotionSlotRegistry
                .Create<int, FakeHandle, FakeHandleAdapter>(new FakeHandleAdapter(_engine))
                .WithInitialSweepThreshold(4)
                .Build();

            var handles = new FakeHandle[4];
            for (int i = 0; i < 4; i++)
            {
                handles[i] = _engine.Start();
                custom.Claim(i, MotionProperty.Position, handles[i]);
            }

            Assert.That(custom.SweepThreshold, Is.GreaterThan(4));

            for (int i = 0; i < 4; i++)
            {
                _engine.MarkFinished(handles[i]);
            }

            int removed = custom.Sweep();
            Assert.That(removed, Is.EqualTo(4));
            Assert.That(custom.EntryCount, Is.EqualTo(0));
            Assert.That(custom.SweepThreshold, Is.EqualTo(4));
        }

        [Test]
        public async Task WaitUntilSlotStoppedAsyncCompletesOnStopOrReturnsImmediatelyIfInactive()
        {
            ValueTask immediate = _registry.WaitUntilSlotStoppedAsync(1, MotionProperty.Position);
            Assert.That(immediate.IsCompletedSuccessfully, Is.True);

            FakeHandle handle = _engine.Start();
            _registry.Claim(1, MotionProperty.Position, handle);

            ValueTask waiting = _registry.WaitUntilSlotStoppedAsync(1, MotionProperty.Position);
            Assert.That(waiting.IsCompleted, Is.False);

            _registry.Cancel(1, MotionProperty.Position);
            await waiting;
        }

        [Test]
        public void WaitUntilSlotStoppedAsyncHonorsCancellationToken()
        {
            FakeHandle handle = _engine.Start();
            _registry.Claim(1, MotionProperty.Position, handle);

            using var cts = new CancellationTokenSource();
            ValueTask waiting = _registry.WaitUntilSlotStoppedAsync(1, MotionProperty.Position, cts.Token);
            cts.Cancel();

            Assert.That(async () => await waiting, Throws.InstanceOf<OperationCanceledException>());
        }

        [Test]
        public void DisposeCancelsAllActiveMotionsAndClearsRegistry()
        {
            FakeHandle a = _engine.Start();
            FakeHandle b = _engine.Start();
            _registry.Claim(1, MotionProperty.Position, a);
            _registry.Claim(2, MotionProperty.Alpha, b);

            _registry.Dispose();

            Assert.That(_engine.IsActive(a), Is.False);
            Assert.That(_engine.IsActive(b), Is.False);
            Assert.That(_registry.EntryCount, Is.EqualTo(0));
        }

        [Test]
        public void ValidationThrowsOnInvalidArguments()
        {
            Assert.That(() => _registry.Claim(1, default, _engine.Start()), Throws.TypeOf<ArgumentException>());
            Assert.That(
                () => _registry.Claim(1, MotionProperty.Position, _engine.Start(), (ReplaceBehavior)99),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () =>
                    MotionSlotRegistry
                        .Create<int, FakeHandle, FakeHandleAdapter>(new FakeHandleAdapter(_engine))
                        .WithInitialSweepThreshold(0),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () =>
                    MotionSlotRegistry
                        .Create<int, FakeHandle, FakeHandleAdapter>(new FakeHandleAdapter(_engine))
                        .WithMaxReentrancyDepth(0),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }
    }
}
