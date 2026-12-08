using System;
using System.Collections.Generic;
using System.Reflection;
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
            Assert.That(current, Is.EqualTo(1e308));

            var small = new DebugSlider("small", 0.1, 0.9, () => current, v => current = v, step: 0.3);
            Assert.That(small.SetValue(0.1).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo(0.1));
            Assert.That(small.SetValue(0.24).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo(0.1).Within(1e-12));
            Assert.That(small.SetValue(0.25).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo(0.4).Within(1e-12));
            Assert.That(small.SetValue(0.85).IsSuccess, Is.True);
            Assert.That(current, Is.EqualTo(0.9));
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

        [Test]
        public void ControlRegistry_SetValueGeneric_NonFiniteValues_ReturnInvalidValueAndNotify()
        {
            var registry = new DebugControlRegistry();
            var value = 1.0;
            using var reg = registry.Register(new DebugSlider("s", 0, 10, () => value, v => value = v));
            var executions = new List<DebugControlExecution>();
            registry.ControlExecuted += e => executions.Add(e);

            Assert.Throws<ArgumentNullException>(() => registry.SetValue<double>(null!, double.NaN));

            var nanResult = registry.SetValue("s", double.NaN);
            Assert.That(nanResult.IsSuccess, Is.False);
            Assert.That(nanResult.Error, Is.EqualTo(DebugControlError.InvalidValue));

            var infResult = registry.SetValue("s", double.PositiveInfinity);
            Assert.That(infResult.IsSuccess, Is.False);
            Assert.That(infResult.Error, Is.EqualTo(DebugControlError.InvalidValue));

            var missingResult = registry.SetValue("missing", double.NaN);
            Assert.That(missingResult.IsSuccess, Is.False);
            Assert.That(missingResult.Error, Is.EqualTo(DebugControlError.NotFound));

            Assert.That(executions, Has.Count.EqualTo(3));
            Assert.That(executions[0].ControlId, Is.EqualTo("s"));
            Assert.That(executions[0].Kind, Is.EqualTo(DebugControlKind.Slider));
            Assert.That(executions[0].Result.Error, Is.EqualTo(DebugControlError.InvalidValue));
            Assert.That(executions[1].Result.Error, Is.EqualTo(DebugControlError.InvalidValue));
            Assert.That(executions[2].Kind, Is.Null);
            Assert.That(executions[2].Result.Error, Is.EqualTo(DebugControlError.NotFound));
        }

        [Test]
        public void Registry_EventExceptionDuringRegister_DoesNotRemoveReentrantReplacement()
        {
            var sections = new DebugSectionRegistry();
            var firstSection = new DelegateSection("shared", () => JsonSerializer.SerializeToElement(1));
            var replacementSection = new DelegateSection("shared", () => JsonSerializer.SerializeToElement(2));
            IDisposable? replacementSectionReg = null;
            var sectionDictField = typeof(DebugSectionRegistry).GetField(
                "_sectionsByName",
                BindingFlags.NonPublic | BindingFlags.Instance
            )!;

            sections.SectionRegistered += registered =>
            {
                if (!ReferenceEquals(registered, firstSection))
                    return;

                var map = (Dictionary<string, IDebugSection>)sectionDictField.GetValue(sections)!;
                map.Remove("shared");
                replacementSectionReg = sections.Register(replacementSection);
                throw new InvalidOperationException("section listener boom");
            };

            Assert.Throws<InvalidOperationException>(() => sections.Register(firstSection));
            Assert.That(sections.TryGet("shared", out var activeSection), Is.True);
            Assert.That(activeSection, Is.SameAs(replacementSection));
            replacementSectionReg?.Dispose();

            var controls = new DebugControlRegistry();
            var firstControl = new DebugButton("shared.btn", () => { });
            var replacementControl = new DebugButton("shared.btn", () => { });
            IDisposable? replacementControlReg = null;
            var controlDictField = typeof(DebugControlRegistry).GetField(
                "_controlsById",
                BindingFlags.NonPublic | BindingFlags.Instance
            )!;

            controls.ControlRegistered += registered =>
            {
                if (!ReferenceEquals(registered, firstControl))
                    return;

                var map = (Dictionary<string, DebugControl>)controlDictField.GetValue(controls)!;
                map.Remove("shared.btn");
                replacementControlReg = controls.Register(replacementControl);
                throw new InvalidOperationException("control listener boom");
            };

            Assert.Throws<InvalidOperationException>(() => controls.Register(firstControl));
            Assert.That(controls.TryGet("shared.btn", out var activeControl), Is.True);
            Assert.That(activeControl, Is.SameAs(replacementControl));
            replacementControlReg?.Dispose();
        }

        [Test]
        public void DebugHub_RegisterMany_RollbackException_PreservesPrimaryInAggregateException()
        {
            var hub = new DebugHub();
            using var existing = hub.RegisterControl(new DebugButton("dup", () => { }));

            hub.Controls.ControlUnregistered += c =>
            {
                if (c.Id == "temp.btn")
                    throw new InvalidOperationException("rollback control boom");
            };
            hub.Sections.SectionUnregistered += s =>
            {
                if (s.Name == "temp")
                    throw new InvalidOperationException("rollback section boom");
            };

            var aggregate = Assert.Throws<AggregateException>(() =>
                hub.Register(
                    new DelegateSection("temp", () => JsonSerializer.SerializeToElement(1)),
                    new DebugButton("temp.btn", () => { }),
                    new DebugButton("dup", () => { })
                )
            );

            Assert.That(aggregate!.InnerExceptions, Has.Count.EqualTo(3));
            Assert.That(aggregate.InnerExceptions[0], Is.InstanceOf<ArgumentException>());
            Assert.That(aggregate.InnerExceptions[1].Message, Is.EqualTo("rollback control boom"));
            Assert.That(aggregate.InnerExceptions[2].Message, Is.EqualTo("rollback section boom"));
            Assert.That(hub.Sections.Contains("temp"), Is.False);
            Assert.That(hub.Controls.Contains("temp.btn"), Is.False);
        }

        [Test]
        public void DebugSnapshot_Capture_NullOrWhitespaceSectionName_IsIsolatedAsFailure()
        {
            var nullNameSection = new DelegateSection(null!, () => JsonSerializer.SerializeToElement(1));
            var whitespaceNameSection = new DelegateSection("   ", () => JsonSerializer.SerializeToElement(2));

            var snapshot = DebugSnapshot.Capture(new IDebugSection[] { nullNameSection, whitespaceNameSection });

            Assert.That(snapshot.Sections, Has.Count.EqualTo(2));
            foreach (var sectionSnapshot in snapshot.Sections)
            {
                Assert.That(sectionSnapshot.IsError, Is.True);
                Assert.That(sectionSnapshot.Name, Is.EqualTo(nameof(DelegateSection)));
                Assert.That(sectionSnapshot.Exception, Is.InstanceOf<InvalidOperationException>());
                Assert.That(sectionSnapshot.Error, Is.EqualTo("Section name must not be null or whitespace."));
            }
        }

        [Test]
        public void DebugControl_WhitespaceLabel_FallsBackToId()
        {
            var whitespace = new DebugButton("btn.ws", () => { }, label: "   ");
            var empty = new DebugButton("btn.empty", () => { }, label: "");
            var missing = new DebugButton("btn.null", () => { }, label: null);
            var explicitLabel = new DebugButton("btn.custom", () => { }, label: "Custom");

            Assert.That(whitespace.Label, Is.EqualTo("btn.ws"));
            Assert.That(empty.Label, Is.EqualTo("btn.empty"));
            Assert.That(missing.Label, Is.EqualTo("btn.null"));
            Assert.That(explicitLabel.Label, Is.EqualTo("Custom"));
        }

        [Test]
        public void CompositeRegistration_Dispose_MultipleExceptionsThrowAggregateAndIsIdempotent()
        {
            var hub = new DebugHub();
            var bundle = hub.Scope()
                .AddSection("s1", () => new { ok = true })
                .AddButton("c1", () => { })
                .AddButton("c2", () => { })
                .Build();

            hub.Controls.ControlUnregistered += c => throw new InvalidOperationException($"unregister {c.Id}");

            var aggregate = Assert.Throws<AggregateException>(() => bundle.Dispose());
            Assert.That(aggregate!.InnerExceptions, Has.Count.EqualTo(2));
            Assert.That(aggregate.InnerExceptions[0].Message, Is.EqualTo("unregister c2"));
            Assert.That(aggregate.InnerExceptions[1].Message, Is.EqualTo("unregister c1"));
            Assert.That(hub.Sections.Count, Is.EqualTo(0));
            Assert.That(hub.Controls.Count, Is.EqualTo(0));

            Assert.DoesNotThrow(() => bundle.Dispose());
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
