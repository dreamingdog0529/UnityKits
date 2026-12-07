using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.LitMotionExtensions.R3.Tests
{
    public class MotionSlotRegistryR3Tests
    {
        private static readonly int[] _expectedZero = { 0 };
        private static readonly int[] _expectedZeroOne = { 0, 1 };
        private static readonly int[] _expectedOne = { 1 };

        private readonly struct StubHandle : IEquatable<StubHandle>
        {
            public readonly int Id;

            public StubHandle(int id) => Id = id;

            public bool Equals(StubHandle other) => Id == other.Id;

            public override bool Equals(object? obj) => obj is StubHandle other && Equals(other);

            public override int GetHashCode() => Id;
        }

        private sealed class StubEngine
        {
            private readonly HashSet<int> _active = new();
            private int _nextId;

            public StubHandle Start()
            {
                int id = ++_nextId;
                _active.Add(id);
                return new StubHandle(id);
            }

            public bool IsActive(StubHandle handle) => _active.Contains(handle.Id);

            public void Stop(StubHandle handle) => _active.Remove(handle.Id);
        }

        private readonly struct StubAdapter : IMotionHandleAdapter<StubHandle>
        {
            private readonly StubEngine _engine;

            public StubAdapter(StubEngine engine) => _engine = engine;

            public bool IsActive(StubHandle handle) => _engine.IsActive(handle);

            public void Cancel(StubHandle handle) => _engine.Stop(handle);

            public void Complete(StubHandle handle) => _engine.Stop(handle);
        }

        [Test]
        public void ObserveEntryCountReplaysCurrentWhenRequestedAndUnsubscribesCleanly()
        {
            var engine = new StubEngine();
            var registry = MotionSlotRegistry.Create<int, StubHandle, StubAdapter>(new StubAdapter(engine)).Build();

            var withReplay = new List<int>();
            var withoutReplay = new List<int>();

            IDisposable sub1 = registry.ObserveEntryCount(replayCurrent: true).Subscribe(withReplay.Add);
            IDisposable sub2 = registry.ObserveEntryCount(replayCurrent: false).Subscribe(withoutReplay.Add);

            Assert.That(withReplay, Is.EqualTo(_expectedZero));
            Assert.That(withoutReplay, Is.Empty);

            registry.Claim(1, MotionProperty.Position, engine.Start());
            Assert.That(withReplay, Is.EqualTo(_expectedZeroOne));
            Assert.That(withoutReplay, Is.EqualTo(_expectedOne));

            sub1.Dispose();
            sub1.Dispose(); // 冪等 Dispose
            sub2.Dispose();

            registry.Cancel(1, MotionProperty.Position);
            Assert.That(withReplay, Is.EqualTo(_expectedZeroOne));
            Assert.That(withoutReplay, Is.EqualTo(_expectedOne));
        }

        [Test]
        public void ObserveRegisteredReplacedAndStoppedDeliverMatchingPayloads()
        {
            var engine = new StubEngine();
            var registry = MotionSlotRegistry.Create<int, StubHandle, StubAdapter>(new StubAdapter(engine)).Build();

            var registered = new List<MotionSlotEvent<int, StubHandle>>();
            var replaced = new List<MotionSlotEvent<int, StubHandle>>();
            var stopped = new List<MotionSlotEvent<int, StubHandle>>();

            using IDisposable s1 = registry.ObserveMotionRegistered().Subscribe(registered.Add);
            using IDisposable s2 = registry.ObserveMotionReplaced().Subscribe(replaced.Add);
            using IDisposable s3 = registry.ObserveMotionStopped().Subscribe(stopped.Add);

            StubHandle h1 = engine.Start();
            StubHandle h2 = engine.Start();
            registry.Claim(5, MotionProperty.Alpha, h1);
            registry.Claim(5, MotionProperty.Alpha, h2, ReplaceBehavior.Complete);
            registry.Cancel(5, MotionProperty.Alpha);

            Assert.That(registered, Has.Count.EqualTo(2));
            Assert.That(replaced, Has.Count.EqualTo(1));
            Assert.That(replaced[0].Handle, Is.EqualTo(h2));
            Assert.That(replaced[0].PreviousHandle, Is.EqualTo(h1));
            Assert.That(replaced[0].StopReason, Is.EqualTo(MotionStopReason.ReplacedByComplete));
            Assert.That(stopped, Has.Count.EqualTo(2));
            Assert.That(stopped[1].StopReason, Is.EqualTo(MotionStopReason.Canceled));
        }

        [Test]
        public void NullSourceThrowsArgumentNullException()
        {
            IMotionSlotEventSource<int, StubHandle> nullSource = null!;
            Assert.That(() => nullSource.ObserveMotionRegistered(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullSource.ObserveMotionReplaced(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullSource.ObserveMotionStopped(), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => nullSource.ObserveEntryCount(), Throws.TypeOf<ArgumentNullException>());
        }
    }
}
