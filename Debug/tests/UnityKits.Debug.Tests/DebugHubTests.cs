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
    }
}
