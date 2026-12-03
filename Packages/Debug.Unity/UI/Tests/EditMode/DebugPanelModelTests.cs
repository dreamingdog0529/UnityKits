using System;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using R3;

namespace UnityKits.Debug.UI.Tests
{
    public sealed class DebugPanelModelTests
    {
        [Test]
        public void Refresh_CapturesSectionsInProviderOrder()
        {
            using var model = new DebugPanelModel(new IDebugSectionProvider[] { new StubProvider("player", new SampleState { Name = "hero", Hp = 3 }), new StubProvider("audio", new SampleState { Name = "bgm", Hp = 7 }) }, new DebugRegistry<IDebugControl>(), NullLogger<DebugPanelModel>.Instance);

            model.Refresh();

            Assert.That(model.Sections.Count, Is.EqualTo(2));
            Assert.That(model.Sections[0].Name, Is.EqualTo("player"));
            Assert.That(model.Sections[0].Text, Does.Contain("\"Name\": \"hero\""));
            Assert.That(model.Sections[0].Text, Does.Contain("\"Hp\": 3"));
            Assert.That(model.Sections[1].Name, Is.EqualTo("audio"));
        }

        [Test]
        public void Refresh_ThrowingProviderBecomesErrorSection()
        {
            using var model = new DebugPanelModel(new IDebugSectionProvider[] { new ThrowingProvider(), new StubProvider("ok", new SampleState { Name = "fine", Hp = 1 }) }, new DebugRegistry<IDebugControl>(), NullLogger<DebugPanelModel>.Instance);

            Assert.That(() => model.Refresh(), Throws.Nothing);
            Assert.That(model.Sections.Count, Is.EqualTo(2));
            Assert.That(model.Sections[0].Name, Is.EqualTo("broken"));
            Assert.That(model.Sections[0].Text, Does.Contain("capture failed"));
            Assert.That(model.Sections[1].Text, Does.Contain("\"Name\": \"fine\""));
        }

        [Test]
        public void Refresh_ListsControlsSortedByIdWithCurrentValues()
        {
            var registry = new DebugRegistry<IDebugControl>();
            using var sliderRegistration = registry.Register(new TestSlider("volume"));
            using var buttonRegistration = registry.Register(new TestButton("attack"));
            using var model = new DebugPanelModel(Array.Empty<IDebugSectionProvider>(), registry, NullLogger<DebugPanelModel>.Instance);

            model.Refresh();

            Assert.That(model.Controls.Count, Is.EqualTo(2));
            Assert.That(model.Controls[0].Id, Is.EqualTo("attack"));
            Assert.That(model.Controls[0].Kind, Is.EqualTo(DebugControlKind.Button));
            Assert.That(model.Controls[1].Id, Is.EqualTo("volume"));
            Assert.That(model.Controls[1].Kind, Is.EqualTo(DebugControlKind.Slider));
            Assert.That(model.Controls[1].Value!.Value.GetDouble(), Is.EqualTo(5.0));
        }

        [Test]
        public void Refresh_RecapturesUpdatedStateAndControls()
        {
            var state = new SampleState { Name = "before", Hp = 1 };
            var registry = new DebugRegistry<IDebugControl>();
            using var model = new DebugPanelModel(new IDebugSectionProvider[] { new StubProvider("s", state) }, registry, NullLogger<DebugPanelModel>.Instance);

            model.Refresh();
            Assert.That(model.Sections[0].Text, Does.Contain("\"Name\": \"before\""));
            Assert.That(model.Controls.Count, Is.EqualTo(0));

            state.Name = "after";
            using var registration = registry.Register(new TestToggle("god-mode"));
            model.Refresh();

            Assert.That(model.Sections[0].Text, Does.Contain("\"Name\": \"after\""));
            Assert.That(model.Controls.Count, Is.EqualTo(1));
            Assert.That(model.Controls[0].Id, Is.EqualTo("god-mode"));
        }

        [Test]
        public void Changed_FiresOnRefresh()
        {
            using var model = new DebugPanelModel(Array.Empty<IDebugSectionProvider>(), new DebugRegistry<IDebugControl>(), NullLogger<DebugPanelModel>.Instance);

            var count = 0;
            using var subscription = model.Changed.Subscribe(_ => count++);

            model.Refresh();
            model.Refresh();

            Assert.That(count, Is.EqualTo(2));
        }

        [Test]
        public void InvokeControl_DelegatesToControl()
        {
            var button = new TestButton("attack");
            var registry = new DebugRegistry<IDebugControl>();
            using var registration = registry.Register(button);
            using var model = new DebugPanelModel(Array.Empty<IDebugSectionProvider>(), registry, NullLogger<DebugPanelModel>.Instance);

            var result = model.InvokeControl("attack");

            Assert.That(result.Success, Is.True);
            Assert.That(button.Invocations, Is.EqualTo(1));
        }

        [Test]
        public void SetControlValue_AppliesThroughControlAndRejectsOutOfRange()
        {
            var slider = new TestSlider("volume");
            var registry = new DebugRegistry<IDebugControl>();
            using var registration = registry.Register(slider);
            using var model = new DebugPanelModel(Array.Empty<IDebugSectionProvider>(), registry, NullLogger<DebugPanelModel>.Instance);

            var applied = model.SetControlValue("volume", JsonValue(7.5));
            Assert.That(applied.Success, Is.True);
            Assert.That(slider.Applied, Is.EqualTo(7.5));

            var rejected = model.SetControlValue("volume", JsonValue(99.0));
            Assert.That(rejected.Success, Is.False);
            Assert.That(rejected.ErrorCode, Is.EqualTo(DebugControlResult.InvalidValue));
            Assert.That(slider.Applied, Is.EqualTo(7.5));
        }

        [Test]
        public void Operations_OnUnknownIdReturnFailure()
        {
            using var model = new DebugPanelModel(Array.Empty<IDebugSectionProvider>(), new DebugRegistry<IDebugControl>(), NullLogger<DebugPanelModel>.Instance);

            Assert.That(model.InvokeControl("missing").Success, Is.False);
            Assert.That(model.SetControlValue("missing", JsonValue(true)).Success, Is.False);
            Assert.That(model.CloseControl("missing").Success, Is.False);
        }

        private static JsonElement JsonValue<T>(T value) => JsonSerializer.SerializeToElement(value);

        private sealed class SampleState
        {
            public string Name { get; set; } = string.Empty;

            public int Hp { get; set; }
        }

        private sealed class StubProvider : IDebugSectionProvider
        {
            private readonly object _state;

            public StubProvider(string sectionName, object state)
            {
                SectionName = sectionName;
                _state = state;
            }

            public string SectionName { get; }

            public JsonElement CaptureSnapshot() => JsonSerializer.SerializeToElement(_state);
        }

        private sealed class ThrowingProvider : IDebugSectionProvider
        {
            public string SectionName => "broken";

            public JsonElement CaptureSnapshot() => throw new InvalidOperationException("capture failed");
        }

        private sealed class TestButton : ButtonControlBase
        {
            public TestButton(string id)
                : base(id) { }

            public int Invocations { get; private set; }

            protected override DebugControlResult OnInvoke()
            {
                Invocations++;
                return DebugControlResult.Ok;
            }
        }

        private sealed class TestSlider : SliderControlBase
        {
            public TestSlider(string id)
                : base(id, new SliderDefinition(0, 10), 5) { }

            public double Applied { get; private set; }

            protected override void OnValueApplied(double value) => Applied = value;
        }

        private sealed class TestToggle : ToggleControlBase
        {
            public TestToggle(string id)
                : base(id) { }
        }
    }
}
