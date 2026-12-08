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
    }
}
