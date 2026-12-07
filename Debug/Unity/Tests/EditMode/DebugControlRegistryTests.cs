using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace UnityKits.Debug.Tests
{
    public sealed class DebugControlRegistryTests
    {
        [Test]
        public void Register_ThenTryGet_ReturnsSameControl()
        {
            var registry = new DebugControlRegistry();
            var control = new DebugButton("test/button", () => { });

            using var registration = registry.Register(control);

            Assert.That(registry.TryGet("test/button", out var found), Is.True);
            Assert.That(found, Is.SameAs(control));
        }

        [Test]
        public void Register_NullControl_ThrowsArgumentNullException()
        {
            var registry = new DebugControlRegistry();

            Assert.Throws<ArgumentNullException>(() => registry.Register(null!));
        }

        [Test]
        public void Register_DuplicateId_ThrowsArgumentException()
        {
            var registry = new DebugControlRegistry();
            using var first = registry.Register(new DebugButton("test/button", () => { }));

            Assert.Throws<ArgumentException>(() => registry.Register(new DebugButton("test/button", () => { })));
        }

        [Test]
        public void TryGet_NullId_ThrowsArgumentNullException()
        {
            var registry = new DebugControlRegistry();

            Assert.Throws<ArgumentNullException>(() => registry.TryGet(null!, out _));
        }

        [Test]
        public void DisposeRegistration_UnregistersAndIsIdempotent()
        {
            var registry = new DebugControlRegistry();
            var registration = registry.Register(new DebugButton("test/button", () => { }));

            registration.Dispose();
            registration.Dispose();

            Assert.That(registry.TryGet("test/button", out _), Is.False);
            Assert.That(registry.Controls, Is.Empty);
        }

        [Test]
        public void DisposeRegistration_AfterReregister_KeepsNewControl()
        {
            var registry = new DebugControlRegistry();
            var stale = registry.Register(new DebugButton("test/button", () => { }));
            stale.Dispose();
            var current = new DebugButton("test/button", () => { });
            using var registration = registry.Register(current);

            stale.Dispose();

            Assert.That(registry.TryGet("test/button", out var found), Is.True);
            Assert.That(found, Is.SameAs(current));
        }

        [Test]
        public void Controls_AreSortedByIdOrdinal_AndCachedUntilMutation()
        {
            var registry = new DebugControlRegistry();
            using var regB = registry.Register(new DebugButton("test/b", () => { }));
            using var regA = registry.Register(new DebugButton("test/a", () => { }));

            var firstRead = registry.Controls;
            var secondRead = registry.Controls;

            Assert.That(secondRead, Is.SameAs(firstRead));
            Assert.That(firstRead.Count, Is.EqualTo(2));
            Assert.That(firstRead[0].Id, Is.EqualTo("test/a"));
            Assert.That(firstRead[1].Id, Is.EqualTo("test/b"));

            using var regC = registry.Register(new DebugButton("test/0", () => { }));
            var afterMutation = registry.Controls;

            Assert.That(afterMutation, Is.Not.SameAs(firstRead));
            Assert.That(afterMutation[0].Id, Is.EqualTo("test/0"));
            Assert.That(afterMutation[1].Id, Is.EqualTo("test/a"));
            Assert.That(afterMutation[2].Id, Is.EqualTo("test/b"));
        }

        [Test]
        public void Controls_UnregisterDuringEnumeration_DoesNotThrow()
        {
            var registry = new DebugControlRegistry();
            IDisposable? registrationA = null;
            registrationA = registry.Register(new DebugButton("a", () => registrationA?.Dispose()));
            using var registrationB = registry.Register(new DebugButton("b", () => { }));

            var visited = new List<string>();
            foreach (var control in registry.Controls)
            {
                visited.Add(control.Id);
                if (control is IDebugInvokable invokable)
                    invokable.Invoke();
            }

            Assert.That(visited, Is.EqualTo(new[] { "a", "b" }));
            Assert.That(registry.Controls.Count, Is.EqualTo(1));
            Assert.That(registry.Controls[0].Id, Is.EqualTo("b"));
        }

        [Test]
        public void Invoke_AndSetValue_DispatchAndReportErrors()
        {
            var invoked = 0;
            var flag = false;
            var registry = new DebugControlRegistry();
            using var buttonReg = registry.Register(new DebugButton("btn", () => invoked++));
            using var toggleReg = registry.Register(new DebugToggle("tgl", () => flag, v => flag = v));

            Assert.That(registry.Invoke("btn").IsSuccess, Is.True);
            Assert.That(invoked, Is.EqualTo(1));

            Assert.That(registry.SetValue("tgl", JsonSerializer.SerializeToElement(true)).IsSuccess, Is.True);
            Assert.That(flag, Is.True);

            var missingInvoke = registry.Invoke("missing");
            Assert.That(missingInvoke.IsSuccess, Is.False);
            Assert.That(missingInvoke.Error, Is.EqualTo(DebugControlError.NotFound));

            var missingSet = registry.SetValue("missing", JsonSerializer.SerializeToElement(1));
            Assert.That(missingSet.IsSuccess, Is.False);
            Assert.That(missingSet.Error, Is.EqualTo(DebugControlError.NotFound));

            var unsupportedSet = registry.SetValue("btn", JsonSerializer.SerializeToElement(1));
            Assert.That(unsupportedSet.IsSuccess, Is.False);
            Assert.That(unsupportedSet.Error, Is.EqualTo(DebugControlError.OperationNotSupported));

            var unsupportedInvoke = registry.Invoke("tgl");
            Assert.That(unsupportedInvoke.IsSuccess, Is.False);
            Assert.That(unsupportedInvoke.Error, Is.EqualTo(DebugControlError.OperationNotSupported));
        }

        [Test]
        public void Invoke_AndSetValue_NullId_ThrowsArgumentNullException()
        {
            var registry = new DebugControlRegistry();

            Assert.Throws<ArgumentNullException>(() => registry.Invoke(null!));
            Assert.Throws<ArgumentNullException>(() =>
                registry.SetValue(null!, JsonSerializer.SerializeToElement(true))
            );
        }

        [Test]
        public void CaptureSnapshots_ReturnsSortedControlSnapshots()
        {
            var value = 5.0;
            var registry = new DebugControlRegistry();
            using var sliderReg = registry.Register(
                new DebugSlider("volume", 0, 10, () => value, v => value = v, step: 0.5, label: "Volume")
            );
            using var buttonReg = registry.Register(new DebugButton("attack", () => { }, label: "Attack"));

            var snapshots = registry.CaptureSnapshots();

            Assert.That(snapshots.Count, Is.EqualTo(2));
            Assert.That(snapshots[0].Id, Is.EqualTo("attack"));
            Assert.That(snapshots[0].Label, Is.EqualTo("Attack"));
            Assert.That(snapshots[0].Kind, Is.EqualTo(DebugControlKind.Button));
            Assert.That(snapshots[0].CanInvoke, Is.True);
            Assert.That(snapshots[0].CanSetValue, Is.False);

            Assert.That(snapshots[1].Id, Is.EqualTo("volume"));
            Assert.That(snapshots[1].Kind, Is.EqualTo(DebugControlKind.Slider));
            Assert.That(snapshots[1].CanInvoke, Is.False);
            Assert.That(snapshots[1].CanSetValue, Is.True);
            Assert.That(snapshots[1].Value!.Value.GetDouble(), Is.EqualTo(5.0));
            Assert.That(snapshots[1].Range, Is.EqualTo(new DebugRange(0, 10, 0.5)));
        }
    }
}
