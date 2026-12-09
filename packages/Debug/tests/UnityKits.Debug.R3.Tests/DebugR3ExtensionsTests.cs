using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Debug.R3.Tests
{
    public sealed class DebugR3ExtensionsTests
    {
        private static readonly string[] _expectedAlpha = { "alpha" };
        private static readonly string[] _expectedPlayerGod = { "player.god" };

        [Test]
        public void SectionRegistry_Observables_TrackRegisterUnregisterAndStopAfterDispose()
        {
            var registry = new DebugSectionRegistry();
            var registered = new List<string>();
            var unregistered = new List<string>();
            var changeCount = 0;

            var subReg = registry.ObserveSectionRegistered().Subscribe(s => registered.Add(s.Name));
            var subUnreg = registry.ObserveSectionUnregistered().Subscribe(s => unregistered.Add(s.Name));
            var subChanged = registry.ObserveChanged().Subscribe(_ => changeCount++);

            var reg = registry.Register(DebugSection.Create("alpha", () => new { value = 1 }));
            Assert.That(registered, Is.EqualTo(_expectedAlpha));
            Assert.That(changeCount, Is.EqualTo(1));

            reg.Dispose();
            Assert.That(unregistered, Is.EqualTo(_expectedAlpha));
            Assert.That(changeCount, Is.EqualTo(2));

            subReg.Dispose();
            subUnreg.Dispose();
            subChanged.Dispose();

            using var reg2 = registry.Register(DebugSection.Create("beta", () => new { value = 2 }));
            Assert.That(registered, Has.Count.EqualTo(1));
            Assert.That(changeCount, Is.EqualTo(2));
        }

        [Test]
        public void ControlRegistry_Observables_TrackLifecycleAndExecutions()
        {
            var registry = new DebugControlRegistry();
            var registered = new List<string>();
            var unregistered = new List<string>();
            var executions = new List<DebugControlExecution>();
            var changeCount = 0;

            using var subReg = registry.ObserveControlRegistered().Subscribe(c => registered.Add(c.Id));
            using var subUnreg = registry.ObserveControlUnregistered().Subscribe(c => unregistered.Add(c.Id));
            using var subExec = registry.ObserveControlExecuted().Subscribe(e => executions.Add(e));
            using var subChanged = registry.ObserveChanged().Subscribe(_ => changeCount++);

            var flag = false;
            var reg = registry.Register(new DebugToggle("player.god", () => flag, v => flag = v));
            var result = registry.SetValue("player.god", true);
            reg.Dispose();

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(registered, Is.EqualTo(_expectedPlayerGod));
            Assert.That(unregistered, Is.EqualTo(_expectedPlayerGod));
            Assert.That(changeCount, Is.EqualTo(2));
            Assert.That(executions, Has.Count.EqualTo(1));
            Assert.That(executions[0].ControlId, Is.EqualTo("player.god"));
            Assert.That(executions[0].Operation, Is.EqualTo(DebugControlOperation.SetValue));
            Assert.That(executions[0].IsSuccess, Is.True);
        }

        [Test]
        public void DebugHub_Observables_TrackChangedSnapshotAndExecutions()
        {
            var hub = new DebugHub();
            var changeCount = 0;
            var snapshots = new List<DebugSnapshot>();
            var executions = new List<DebugControlExecution>();

            using var subChanged = hub.ObserveChanged().Subscribe(_ => changeCount++);
            using var subSnap = hub.ObserveSnapshotCaptured().Subscribe(s => snapshots.Add(s));
            using var subExec = hub.ObserveControlExecuted().Subscribe(e => executions.Add(e));

            var invoked = 0;
            using (
                hub.Scope().AddSection("game", () => new { level = 3 }).AddButton("game.reset", () => invoked++).Build()
            )
            {
                hub.CaptureSnapshot();
                hub.Invoke("game.reset");
            }

            Assert.That(invoked, Is.EqualTo(1));
            Assert.That(changeCount, Is.EqualTo(4));
            Assert.That(snapshots, Has.Count.EqualTo(1));
            Assert.That(snapshots[0].Sections, Has.Count.EqualTo(1));
            Assert.That(executions, Has.Count.EqualTo(1));
            Assert.That(executions[0].ControlId, Is.EqualTo("game.reset"));
            Assert.That(executions[0].Operation, Is.EqualTo(DebugControlOperation.Invoke));
        }

        [Test]
        public void NullArguments_ThrowArgumentNullException()
        {
            DebugSectionRegistry? nullSections = null;
            DebugControlRegistry? nullControls = null;
            DebugHub? nullHub = null;

            Assert.Throws<ArgumentNullException>(() => nullSections!.ObserveChanged());
            Assert.Throws<ArgumentNullException>(() => nullSections!.ObserveSectionRegistered());
            Assert.Throws<ArgumentNullException>(() => nullSections!.ObserveSectionUnregistered());
            Assert.Throws<ArgumentNullException>(() => nullControls!.ObserveChanged());
            Assert.Throws<ArgumentNullException>(() => nullControls!.ObserveControlRegistered());
            Assert.Throws<ArgumentNullException>(() => nullControls!.ObserveControlUnregistered());
            Assert.Throws<ArgumentNullException>(() => nullControls!.ObserveControlExecuted());
            Assert.Throws<ArgumentNullException>(() => nullHub!.ObserveChanged());
            Assert.Throws<ArgumentNullException>(() => nullHub!.ObserveSnapshotCaptured());
            Assert.Throws<ArgumentNullException>(() => nullHub!.ObserveControlExecuted());
        }

        [Test]
        public void Subscription_DoubleDisposeAndTakeOne_BehaveSafely()
        {
            var hub = new DebugHub();
            var changes = 0;
            var executions = 0;

            var changedSub = hub.ObserveChanged().Subscribe(_ => changes++);
            using var takeOneSub = hub.ObserveControlExecuted().Take(1).Subscribe(_ => executions++);

            using var reg = hub.Scope().AddButton("btn", () => { }).Build();
            hub.Invoke("btn");
            hub.Invoke("btn");

            changedSub.Dispose();
            changedSub.Dispose();

            using var reg2 = hub.Scope().AddButton("btn2", () => { }).Build();

            Assert.That(changes, Is.EqualTo(1));
            Assert.That(executions, Is.EqualTo(1));
        }

        [Test]
        public void EventObservable_DisposeDuringDispatch_DoesNotDeliverToDisposedObserver()
        {
            var registry = new DebugSectionRegistry();
            var firstReceived = new List<string>();
            var secondReceived = new List<string>();
            var changedFirst = 0;
            var changedSecond = 0;

            IDisposable? sub2 = null;
            IDisposable? changedSub2 = null;

            using var sub1 = registry
                .ObserveSectionRegistered()
                .Subscribe(s =>
                {
                    firstReceived.Add(s.Name);
                    sub2?.Dispose();
                });
            sub2 = registry.ObserveSectionRegistered().Subscribe(s => secondReceived.Add(s.Name));

            using var changedSub1 = registry
                .ObserveChanged()
                .Subscribe(_ =>
                {
                    changedFirst++;
                    changedSub2?.Dispose();
                });
            changedSub2 = registry.ObserveChanged().Subscribe(_ => changedSecond++);

            using var reg = registry.Register(DebugSection.Create("alpha", () => new { value = 1 }));

            Assert.That(firstReceived, Is.EqualTo(_expectedAlpha));
            Assert.That(secondReceived, Is.Empty);
            Assert.That(changedFirst, Is.EqualTo(1));
            Assert.That(changedSecond, Is.EqualTo(0));
        }

        [Test]
        public void MultipleSubscribers_DisposingOne_AllowsRemainingToReceiveEvents()
        {
            var registry = new DebugControlRegistry();
            var firstExecs = 0;
            var secondExecs = 0;
            var firstChanges = 0;
            var secondChanges = 0;

            var execSub1 = registry.ObserveControlExecuted().Subscribe(_ => firstExecs++);
            using var execSub2 = registry.ObserveControlExecuted().Subscribe(_ => secondExecs++);

            var changeSub1 = registry.ObserveChanged().Subscribe(_ => firstChanges++);
            using var changeSub2 = registry.ObserveChanged().Subscribe(_ => secondChanges++);

            using var reg1 = registry.Register(new DebugButton("btn1", () => { }));
            registry.Invoke("btn1");

            execSub1.Dispose();
            changeSub1.Dispose();

            using var reg2 = registry.Register(new DebugButton("btn2", () => { }));
            registry.Invoke("btn2");

            Assert.That(firstExecs, Is.EqualTo(1));
            Assert.That(secondExecs, Is.EqualTo(2));
            Assert.That(firstChanges, Is.EqualTo(1));
            Assert.That(secondChanges, Is.EqualTo(2));
        }

        [Test]
        public void Hub_ObserveChanged_AfterDispose_StopsNotificationsFromBothSectionsAndControls()
        {
            var hub = new DebugHub();
            var changes = 0;

            var sub = hub.ObserveChanged().Subscribe(_ => changes++);

            using var s1 = hub.RegisterSection(DebugSection.Create("s1", () => new { v = 1 }));
            using var c1 = hub.RegisterControl(new DebugButton("c1", () => { }));
            Assert.That(changes, Is.EqualTo(2));

            sub.Dispose();

            using var s2 = hub.RegisterSection(DebugSection.Create("s2", () => new { v = 2 }));
            using var c2 = hub.RegisterControl(new DebugButton("c2", () => { }));
            Assert.That(changes, Is.EqualTo(2));
        }
    }
}
