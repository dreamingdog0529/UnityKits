using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace UnityKits.Debug.UI.Tests
{
    public sealed class DebugPanelModelTests
    {
        [Test]
        public void Refresh_CapturesSectionsInOrdinalOrder()
        {
            var model = new DebugPanelModel(
                new IDebugSection[]
                {
                    new StubSection("player", new SampleState { Name = "hero", Hp = 3 }),
                    new StubSection("audio", new SampleState { Name = "bgm", Hp = 7 }),
                }
            );

            var snapshot = model.Refresh();

            Assert.That(model.Snapshot, Is.SameAs(snapshot));
            Assert.That(snapshot.Sections.Count, Is.EqualTo(2));
            Assert.That(snapshot.Sections[0].Name, Is.EqualTo("audio"));
            Assert.That(snapshot.Sections[1].Name, Is.EqualTo("player"));
            Assert.That(snapshot.Sections[1].Data!.Value.GetProperty("Name").GetString(), Is.EqualTo("hero"));
            Assert.That(snapshot.Sections[1].Data!.Value.GetProperty("Hp").GetInt32(), Is.EqualTo(3));
        }

        [Test]
        public void Refresh_ThrowingSectionBecomesErrorSectionAndLogsError()
        {
            var logger = new RecordingLogger();
            var expected = new InvalidOperationException("capture failed");
            var model = new DebugPanelModel(
                new IDebugSection[]
                {
                    new ThrowingSection("broken", expected),
                    new StubSection("ok", new SampleState { Name = "fine", Hp = 1 }),
                },
                logger: logger
            );

            var snapshot = model.Refresh();

            Assert.That(snapshot.Sections.Count, Is.EqualTo(2));
            Assert.That(snapshot.Sections[0].Name, Is.EqualTo("broken"));
            Assert.That(snapshot.Sections[0].IsError, Is.True);
            Assert.That(snapshot.Sections[0].Error, Is.EqualTo("capture failed"));
            Assert.That(snapshot.Sections[1].Name, Is.EqualTo("ok"));
            Assert.That(logger.Exceptions, Is.EqualTo(new[] { expected }));
        }

        [Test]
        public void Refresh_ListsControlsSortedByIdWithCurrentValues()
        {
            var volume = 5.0;
            var registry = new DebugControlRegistry();
            using var sliderRegistration = registry.Register(
                new DebugSlider("volume", 0, 10, () => volume, v => volume = v)
            );
            using var buttonRegistration = registry.Register(new DebugButton("attack", () => { }));
            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);

            var snapshot = model.Refresh();

            Assert.That(snapshot.Controls.Count, Is.EqualTo(2));
            Assert.That(snapshot.Controls[0].Id, Is.EqualTo("attack"));
            Assert.That(snapshot.Controls[0].Kind, Is.EqualTo(DebugControlKind.Button));
            Assert.That(snapshot.Controls[1].Id, Is.EqualTo("volume"));
            Assert.That(snapshot.Controls[1].Kind, Is.EqualTo(DebugControlKind.Slider));
            Assert.That(snapshot.Controls[1].Value!.Value.GetDouble(), Is.EqualTo(5.0));
        }

        [Test]
        public void Refresh_RecapturesUpdatedStateAndControls()
        {
            var state = new SampleState { Name = "before", Hp = 1 };
            var flag = false;
            var registry = new DebugControlRegistry();
            var model = new DebugPanelModel(new IDebugSection[] { new StubSection("s", state) }, registry);

            model.Refresh();
            Assert.That(
                DebugPanelFormatter.FormatSection(model.Snapshot.Sections[0]),
                Does.Contain("\"Name\": \"before\"")
            );
            Assert.That(model.Snapshot.Controls.Count, Is.EqualTo(0));

            state.Name = "after";
            using var registration = registry.Register(new DebugToggle("god-mode", () => flag, v => flag = v));
            model.Refresh();

            Assert.That(
                DebugPanelFormatter.FormatSection(model.Snapshot.Sections[0]),
                Does.Contain("\"Name\": \"after\"")
            );
            Assert.That(model.Snapshot.Controls.Count, Is.EqualTo(1));
            Assert.That(model.Snapshot.Controls[0].Id, Is.EqualTo("god-mode"));
        }

        [Test]
        public void SnapshotChanged_EmitsOnEachRefresh()
        {
            var model = new DebugPanelModel(Array.Empty<IDebugSection>());

            var emissions = 0;
            model.SnapshotChanged += _ => emissions++;

            Assert.That(emissions, Is.EqualTo(0));

            model.Refresh();
            model.Refresh();

            Assert.That(emissions, Is.EqualTo(2));
        }

        [Test]
        public void Filters_NarrowSectionsAndControlsFluentlyAndNotify()
        {
            var hub = new DebugHub();
            using var reg = hub.Scope()
                .AddSection("player", () => new { hp = 10 })
                .AddSection("audio", () => new { volume = 1 })
                .AddButton("player.heal", () => { }, label: "Heal Player")
                .AddButton("audio.mute", () => { }, label: "Mute Audio")
                .Build();

            var model = new DebugPanelModel(hub);
            model.Refresh();

            var notifications = 0;
            model.SnapshotChanged += _ => notifications++;

            model.SetSectionFilter("play");
            model.SetControlFilter("mute");

            Assert.That(notifications, Is.EqualTo(2));
            Assert.That(model.GetFilteredSections().Count, Is.EqualTo(1));
            Assert.That(model.GetFilteredSections()[0].Name, Is.EqualTo("player"));
            Assert.That(model.GetFilteredControls().Count, Is.EqualTo(1));
            Assert.That(model.GetFilteredControls()[0].Id, Is.EqualTo("audio.mute"));

            model.SetSectionFilter(null);
            model.SetControlFilter(string.Empty);
            Assert.That(model.GetFilteredSections().Count, Is.EqualTo(2));
            Assert.That(model.GetFilteredControls().Count, Is.EqualTo(2));

            model.SetSectionFilter("  play  ");
            Assert.That(model.SectionFilter, Is.EqualTo("play"));
            Assert.That(model.GetFilteredSections().Count, Is.EqualTo(1));
        }

        [Test]
        public void Filters_MatchControlLabelSuppressDuplicateNotificationsAndReturnReadOnlyResults()
        {
            var hub = new DebugHub();
            using var reg = hub.Scope()
                .AddSection("player", () => new { hp = 10 })
                .AddSection("audio", () => new { volume = 1 })
                .AddButton("ctrl.alpha", () => { }, label: "Restore Health")
                .AddButton("ctrl.beta", () => { }, label: "Toggle Mute")
                .Build();

            var model = new DebugPanelModel(hub);
            model.Refresh();

            var notifications = 0;
            model.SnapshotChanged += _ => notifications++;

            model.SetControlFilter("Health");
            Assert.That(notifications, Is.EqualTo(1));
            var filteredControls = model.GetFilteredControls();
            Assert.That(filteredControls.Count, Is.EqualTo(1));
            Assert.That(filteredControls[0].Id, Is.EqualTo("ctrl.alpha"));
            Assert.That(filteredControls, Is.Not.InstanceOf<List<DebugControlSnapshot>>());
            Assert.That(((IList<DebugControlSnapshot>)filteredControls).IsReadOnly, Is.True);

            model.SetControlFilter("  Health  ");
            Assert.That(notifications, Is.EqualTo(1));

            model.SetSectionFilter("play");
            Assert.That(notifications, Is.EqualTo(2));
            var filteredSections = model.GetFilteredSections();
            Assert.That(filteredSections.Count, Is.EqualTo(1));
            Assert.That(filteredSections, Is.Not.InstanceOf<List<DebugSectionSnapshot>>());
            Assert.That(((IList<DebugSectionSnapshot>)filteredSections).IsReadOnly, Is.True);

            model.SetSectionFilter("play");
            Assert.That(notifications, Is.EqualTo(2));
        }

        [Test]
        public void SetValueGeneric_NonSerializableValueReturnsInvalidValueAndUpdatesLastResult()
        {
            var volume = 5.0;
            var registry = new DebugControlRegistry();
            using var sliderReg = registry.Register(new DebugSlider("volume", 0, 10, () => volume, v => volume = v));
            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);

            var received = new List<DebugControlResult>();
            model.ResultReceived += r => received.Add(r);

            Assert.Throws<ArgumentNullException>(() => model.SetValue<double>(null!, double.NaN));

            var result = model.SetValue("volume", double.NaN);
            Assert.That(result.IsSuccess, Is.False);
            Assert.That(result.Error, Is.EqualTo(DebugControlError.InvalidValue));
            Assert.That(model.LastResult, Is.EqualTo(result));
            Assert.That(received.Count, Is.EqualTo(1));
            Assert.That(received[0], Is.EqualTo(result));
            Assert.That(volume, Is.EqualTo(5.0));
        }

        [Test]
        public void Refresh_WithDebugHub_RaisesHubSnapshotCaptured()
        {
            var hub = new DebugHub();
            using var reg = hub.RegisterSection(DebugSection.Create("sys", () => new { ok = true }));
            var captured = 0;
            hub.SnapshotCaptured += _ => captured++;

            var model = new DebugPanelModel(hub);
            model.Refresh();

            Assert.That(captured, Is.EqualTo(1));
        }

        [Test]
        public void Invoke_AndSetValue_DelegateToRegistryLogFailuresAndRaiseResultReceived()
        {
            var invocations = 0;
            var volume = 5.0;
            var logger = new RecordingLogger();
            var expected = new InvalidOperationException("boom");
            var registry = new DebugControlRegistry();
            using var buttonReg = registry.Register(new DebugButton("attack", () => invocations++));
            using var failingReg = registry.Register(new DebugButton("broken", () => throw expected));
            using var sliderReg = registry.Register(new DebugSlider("volume", 0, 10, () => volume, v => volume = v));
            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry, logger);

            var results = new List<DebugControlResult>();
            model.ResultReceived += r => results.Add(r);

            Assert.That(model.Invoke("attack").IsSuccess, Is.True);
            Assert.That(invocations, Is.EqualTo(1));

            var applied = model.SetValue("volume", 7.5);
            Assert.That(applied.IsSuccess, Is.True);
            Assert.That(volume, Is.EqualTo(7.5));

            var rejected = model.SetValue("volume", JsonValue(99.0));
            Assert.That(rejected.IsSuccess, Is.False);
            Assert.That(rejected.Error, Is.EqualTo(DebugControlError.InvalidValue));
            Assert.That(volume, Is.EqualTo(7.5));

            var failed = model.Invoke("broken");
            Assert.That(failed.IsSuccess, Is.False);
            Assert.That(failed.Error, Is.EqualTo(DebugControlError.OperationFailed));
            Assert.That(model.LastResult, Is.EqualTo(failed));
            Assert.That(results.Count, Is.EqualTo(4));
            Assert.That(logger.Exceptions, Is.EqualTo(new[] { expected }));
        }

        [Test]
        public void Operations_WithoutControlsOrUnknownId_ReturnNotFound()
        {
            var withoutRegistry = new DebugPanelModel(Array.Empty<IDebugSection>());
            Assert.That(withoutRegistry.Invoke("missing").Error, Is.EqualTo(DebugControlError.NotFound));
            Assert.That(
                withoutRegistry.SetValue("missing", JsonValue(true)).Error,
                Is.EqualTo(DebugControlError.NotFound)
            );

            var withRegistry = new DebugPanelModel(Array.Empty<IDebugSection>(), new DebugControlRegistry());
            Assert.That(withRegistry.Invoke("missing").Error, Is.EqualTo(DebugControlError.NotFound));
            Assert.That(
                withRegistry.SetValue("missing", JsonValue(true)).Error,
                Is.EqualTo(DebugControlError.NotFound)
            );
        }

        [Test]
        public void Formatter_PreservesJapaneseTextAndFormatsValues()
        {
            var snapshot = DebugSnapshot.Capture(
                new IDebugSection[] { new StubSection("jp", new SampleState { Name = "勇者", Hp = 10 }) }
            );
            var formatted = DebugPanelFormatter.FormatSection(snapshot.Sections[0]);

            Assert.That(formatted, Does.Contain("勇者"));
            Assert.That(DebugPanelFormatter.FormatControlValue(JsonValue("hello")), Is.EqualTo("hello"));
            Assert.That(DebugPanelFormatter.FormatControlValue(JsonValue(42)), Is.EqualTo("42"));
            Assert.That(DebugPanelFormatter.FormatControlValue(null), Is.EqualTo(string.Empty));
        }

        private static JsonElement JsonValue<T>(T value) => JsonSerializer.SerializeToElement(value);

        private sealed class SampleState
        {
            public string Name { get; set; } = string.Empty;

            public int Hp { get; set; }
        }

        private sealed class StubSection : IDebugSection
        {
            private readonly object _state;

            public StubSection(string name, object state)
            {
                Name = name;
                _state = state;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => JsonSerializer.SerializeToElement(_state);
        }

        private sealed class ThrowingSection : IDebugSection
        {
            private readonly Exception _exception;

            public ThrowingSection(string name, Exception exception)
            {
                Name = name;
                _exception = exception;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => throw _exception;
        }

        private sealed class RecordingLogger : ILogger<DebugPanelModel>
        {
            public List<Exception?> Exceptions { get; } = new();

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                if (logLevel >= LogLevel.Error)
                    Exceptions.Add(exception);
            }
        }
    }
}
