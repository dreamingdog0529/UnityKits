using System;
using System.Text.Json;
using NUnit.Framework;

namespace UnityKits.Debug.Tests
{
    public sealed class DebugHubTests
    {
        private sealed class DelegateSection : IDebugSection
        {
            private readonly Func<JsonElement> _capture;

            public DelegateSection(string name, Func<JsonElement> capture)
            {
                Name = name;
                _capture = capture;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => _capture();
        }

        [Test]
        public void SectionRegistry_RegisterAndUnregister_OrdersByOrdinalAndPreventsStaleRemoval()
        {
            var registry = new DebugSectionRegistry();
            var beta = new DelegateSection("beta", () => JsonSerializer.SerializeToElement(new { v = 2 }));
            var alpha = new DelegateSection("alpha", () => JsonSerializer.SerializeToElement(new { v = 1 }));

            var betaReg = registry.Register(beta);
            using var alphaReg = registry.Register(alpha);

            Assert.That(registry.Sections.Count, Is.EqualTo(2));
            Assert.That(registry.Sections[0].Name, Is.EqualTo("alpha"));
            Assert.That(registry.Sections[1].Name, Is.EqualTo("beta"));

            // Duplicate name is rejected
            Assert.Throws<ArgumentException>(() => registry.Register(new DelegateSection("beta", () => default)));

            // Unregistering beta and re-registering a new beta instance must not be removed by stale token
            betaReg.Dispose();
            Assert.That(registry.TryGet("beta", out _), Is.False);

            var beta2 = new DelegateSection("beta", () => JsonSerializer.SerializeToElement(new { v = 20 }));
            using var beta2Reg = registry.Register(beta2);
            betaReg.Dispose();

            Assert.That(registry.TryGet("beta", out var resolved), Is.True);
            Assert.That(resolved, Is.SameAs(beta2));
        }

        [Test]
        public void SectionRegistry_CaptureSection_IsolatesExceptionsAndReturnsNullForUnknown()
        {
            var registry = new DebugSectionRegistry();
            using var okReg = registry.Register(
                new DelegateSection("ok", () => JsonSerializer.SerializeToElement(new { alive = true }))
            );
            using var badReg = registry.Register(
                new DelegateSection("broken", () => throw new InvalidOperationException("boom"))
            );

            var ok = registry.CaptureSection("ok");
            Assert.That(ok, Is.Not.Null);
            Assert.That(ok!.IsError, Is.False);
            Assert.That(ok.Data!.Value.GetProperty("alive").GetBoolean(), Is.True);

            var broken = registry.CaptureSection("broken");
            Assert.That(broken, Is.Not.Null);
            Assert.That(broken!.IsError, Is.True);
            Assert.That(broken.Error, Is.EqualTo("boom"));

            Assert.That(registry.CaptureSection("missing"), Is.Null);
        }

        [Test]
        public void DebugHub_RegisterComposite_RollsBackOnDuplicateControlAndDisposesAll()
        {
            var hub = new DebugHub();
            var value = 1.0;

            using var existing = hub.RegisterControl(
                new DebugSlider("dup.control", 0, 10, () => value, v => value = v)
            );

            var failingSection = new DelegateSection("temp", () =>
                JsonSerializer.SerializeToElement(new { ok = true })
            );
            var firstControl = new DebugButton("temp.btn", () => { });
            var dupControl = new DebugButton("dup.control", () => { });

            Assert.Throws<ArgumentException>(() => hub.Register(failingSection, firstControl, dupControl));

            // Atomic rollback: neither temp section nor temp.btn should remain registered
            Assert.That(hub.Sections.TryGet("temp", out _), Is.False);
            Assert.That(hub.Controls.TryGet("temp.btn", out _), Is.False);

            // Successful composite registration and disposal
            var invoked = false;
            var bundle = hub.Register(
                new DelegateSection("gameplay", () => JsonSerializer.SerializeToElement(new { score = 42 })),
                new DebugButton("gameplay.reset", () => invoked = true),
                new DebugSlider("gameplay.speed", 0, 10, () => value, v => value = v, step: 0.5)
            );

            var snap = hub.CaptureSnapshot();
            Assert.That(snap.Sections.Count, Is.EqualTo(1));
            Assert.That(snap.Controls.Count, Is.EqualTo(3));

            Assert.That(hub.Invoke("gameplay.reset").IsSuccess, Is.True);
            Assert.That(invoked, Is.True);
            Assert.That(hub.SetValue("gameplay.speed", JsonSerializer.SerializeToElement(3.5)).IsSuccess, Is.True);
            Assert.That(value, Is.EqualTo(3.5));

            bundle.Dispose();
            Assert.That(hub.Sections.Sections.Count, Is.EqualTo(0));
            Assert.That(hub.Controls.Controls.Count, Is.EqualTo(1)); // only existing remains
        }

        [Test]
        public void ControlRegistry_CaptureSnapshots_IsolatesGetterInteractableAndOverrideExceptions()
        {
            var registry = new DebugControlRegistry();
            var value = 3.0;
            using var okReg = registry.Register(new DebugSlider("a.ok", 0, 10, () => value, v => value = v));
            using var badGetterReg = registry.Register(
                new DebugSlider(
                    "b.badGetter",
                    0,
                    10,
                    () => throw new InvalidOperationException("getter boom"),
                    _ => { }
                )
            );
            using var badInteractableReg = registry.Register(
                new DebugButton(
                    "c.badInteractable",
                    () => { },
                    isInteractable: () => throw new InvalidOperationException("interactable boom")
                )
            );
            using var badOverrideReg = registry.Register(new ThrowingSnapshotControl("d.badOverride"));

            var snapshots = registry.CaptureSnapshots();

            Assert.That(snapshots.Count, Is.EqualTo(4));
            Assert.That(snapshots[0].IsError, Is.False);
            Assert.That(snapshots[0].Value!.Value.GetDouble(), Is.EqualTo(3.0));

            Assert.That(snapshots[1].IsError, Is.True);
            Assert.That(snapshots[1].Error, Is.EqualTo("getter boom"));
            Assert.That(snapshots[1].Value, Is.Null);

            Assert.That(snapshots[2].IsError, Is.True);
            Assert.That(snapshots[2].Error, Is.EqualTo("interactable boom"));
            Assert.That(snapshots[2].IsInteractable, Is.False);

            Assert.That(snapshots[3].IsError, Is.True);
            Assert.That(snapshots[3].Error, Is.EqualTo("override boom"));
        }

        [Test]
        public void Control_InvokeAndSetValue_IsolatesInteractableAndValidateExceptions()
        {
            var button = new DebugButton(
                "btn",
                () => { },
                isInteractable: () => throw new InvalidOperationException("interactable failed")
            );
            var invokeResult = button.Invoke();
            Assert.That(invokeResult.IsSuccess, Is.False);
            Assert.That(invokeResult.Error, Is.EqualTo(DebugControlError.OperationFailed));
            Assert.That(invokeResult.ErrorMessage, Is.EqualTo("interactable failed"));

            var toggle = new DebugToggle(
                "tgl",
                () => false,
                _ => { },
                isInteractable: () => throw new InvalidOperationException("toggle interactable failed")
            );
            var setResult = toggle.SetValue(true);
            Assert.That(setResult.IsSuccess, Is.False);
            Assert.That(setResult.Error, Is.EqualTo(DebugControlError.OperationFailed));

            var throwingValidate = new ThrowingValidateControl("val");
            var validateResult = throwingValidate.SetValue(5);
            Assert.That(validateResult.IsSuccess, Is.False);
            Assert.That(validateResult.Error, Is.EqualTo(DebugControlError.OperationFailed));
            Assert.That(validateResult.ErrorMessage, Is.EqualTo("validate boom"));
        }

        [Test]
        public void Registry_EventExceptionDuringRegister_RollsBackRegistration()
        {
            var sections = new DebugSectionRegistry();
            sections.SectionRegistered += _ => throw new InvalidOperationException("section listener boom");

            Assert.Throws<InvalidOperationException>(() =>
                sections.Register(DebugSection.Create("s1", () => new { ok = true }))
            );
            Assert.That(sections.Count, Is.EqualTo(0));
            Assert.That(sections.Contains("s1"), Is.False);

            var controls = new DebugControlRegistry();
            controls.ControlRegistered += _ => throw new InvalidOperationException("control listener boom");

            Assert.Throws<InvalidOperationException>(() => controls.Register(new DebugButton("c1", () => { })));
            Assert.That(controls.Count, Is.EqualTo(0));
            Assert.That(controls.Contains("c1"), Is.False);
        }

        [Test]
        public void CompositeRegistration_Dispose_ContinuesAfterListenerException()
        {
            var hub = new DebugHub();
            var bundle = hub.Scope()
                .AddSection("s1", () => new { ok = true })
                .AddButton("c1", () => { })
                .AddButton("c2", () => { })
                .Build();

            hub.Controls.ControlUnregistered += c =>
            {
                if (c.Id == "c2")
                    throw new InvalidOperationException("unregister boom");
            };

            Assert.Throws<InvalidOperationException>(() => bundle.Dispose());
            Assert.That(hub.Sections.Count, Is.EqualTo(0));
            Assert.That(hub.Controls.Count, Is.EqualTo(0));
        }

        [Test]
        public void Slider_StepSnapping_HandlesExtremeRangeAndBounds()
        {
            var current = 0.0;
            var extreme = new DebugSlider("extreme", -1e308, 1e308, () => current, v => current = v, step: 1e-10);
            var res = extreme.SetValue(1e308);
            Assert.That(res.IsSuccess, Is.True);
            Assert.That(double.IsFinite(current), Is.True);
            Assert.That(current, Is.LessThanOrEqualTo(1e308));
            Assert.That(current, Is.GreaterThanOrEqualTo(-1e308));

            var small = new DebugSlider("small", 0.1, 0.9, () => current, v => current = v, step: 0.3);
            Assert.That(small.SetValue(0.1).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo(0.1));
            Assert.That(small.SetValue(0.9).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo(0.9));
        }

        [Test]
        public void DebugRange_EqualityAndHashCode_WorkAsValueType()
        {
            var a = new DebugRange(0, 10, 0.5);
            var b = new DebugRange(0, 10, 0.5);
            var c = new DebugRange(0, 10, 1.0);

            Assert.That(a == b, Is.True);
            Assert.That(a != c, Is.True);
            Assert.That(a.Equals((object)b), Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
        }

        [Test]
        public void DebugControlExecution_ClonesJsonElement_SurvivesDocumentDisposal()
        {
            DebugControlExecution execution;
            using (var doc = JsonDocument.Parse("{\"nested\":42}"))
            {
                execution = new DebugControlExecution(
                    "c1",
                    DebugControlKind.Custom,
                    DebugControlOperation.SetValue,
                    DebugControlResult.Ok,
                    doc.RootElement
                );
            }

            Assert.That(execution.Value.HasValue, Is.True);
            Assert.That(execution.Value!.Value.GetProperty("nested").GetInt32(), Is.EqualTo(42));
        }

        [Test]
        public void DebugControlResult_Fail_ValidatesEnumAndUsesExceptionMessageFallback()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => DebugControlResult.Fail((DebugControlError)999));

            var ex = new InvalidOperationException("fallback msg");
            var res = DebugControlResult.Fail(DebugControlError.OperationFailed, exception: ex);
            Assert.That(res.ErrorMessage, Is.EqualTo("fallback msg"));
            Assert.That(res.Exception, Is.SameAs(ex));
        }

        private sealed class ThrowingSnapshotControl : DebugControl
        {
            public ThrowingSnapshotControl(string id)
                : base(id, DebugControlKind.Custom) { }

            public override DebugControlSnapshot CaptureSnapshot() =>
                throw new InvalidOperationException("override boom");
        }

        private sealed class ThrowingValidateControl : DebugValueControl<int>
        {
            public ThrowingValidateControl(string id)
                : base(id) { }

            protected override int GetValue() => 0;

            protected override void ApplyValue(int value) { }

            protected override DebugControlResult Validate(ref int value) =>
                throw new InvalidOperationException("validate boom");
        }
    }
}
