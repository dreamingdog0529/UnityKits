using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.UI.Tests
{
    public sealed class DebugPanelModelTests
    {
        [Test]
        public void Refresh_CapturesSectionsInOrdinalOrder()
        {
            using var host = SignalHost.Create().Build();
            using var reg = host.Scope()
                .AddSection("player", () => new SampleState { Name = "hero", Hp = 3 })
                .AddSection("audio", () => new SampleState { Name = "bgm", Hp = 7 })
                .Build();

            var model = new DebugPanelModel(host);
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
            using var host = SignalHost.Create().Build();
            using var reg = host.Scope()
                .AddSection(new ThrowingSection("broken", new InvalidOperationException("capture failed")))
                .AddSection("ok", () => new SampleState { Name = "fine", Hp = 1 })
                .Build();

            var model = new DebugPanelModel(host, logger);
            var snapshot = model.Refresh();

            Assert.That(snapshot.Sections.Count, Is.EqualTo(2));
            Assert.That(snapshot.Sections[0].Name, Is.EqualTo("broken"));
            Assert.That(snapshot.Sections[0].IsError, Is.True);
            Assert.That(snapshot.Sections[0].Error, Does.Contain("capture failed"));
            Assert.That(snapshot.Sections[1].Name, Is.EqualTo("ok"));
            Assert.That(logger.ErrorCount, Is.EqualTo(1));
        }

        [Test]
        public void Refresh_ListsNodesSortedByIdWithCurrentValues()
        {
            var volume = 5.0;
            using var host = SignalHost.Create().Build();
            using var reg = host.Scope()
                .AddSlider("volume", 0, 10, () => volume, v => volume = v)
                .AddButton("attack", () => { })
                .Build();

            var model = new DebugPanelModel(host);
            var snapshot = model.Refresh();

            Assert.That(snapshot.Nodes.Count, Is.EqualTo(2));
            Assert.That(snapshot.Nodes[0].Id, Is.EqualTo("attack"));
            Assert.That(snapshot.Nodes[0].Kind, Is.EqualTo(SignalNodeKind.Button));
            Assert.That(snapshot.Nodes[1].Id, Is.EqualTo("volume"));
            Assert.That(snapshot.Nodes[1].Kind, Is.EqualTo(SignalNodeKind.Slider));
            Assert.That(snapshot.Nodes[1].Value.TryGetNumber(out var vNum) && vNum == 5.0, Is.True);
        }

        [Test]
        public void Refresh_RecapturesUpdatedStateAndNodes()
        {
            var state = new SampleState { Name = "before", Hp = 1 };
            var flag = false;
            using var host = SignalHost.Create().Build();
            using var secReg = host.RegisterSection("s", () => state);
            var model = new DebugPanelModel(host);

            model.Refresh();
            Assert.That(
                DebugPanelFormatter.FormatSection(model.Snapshot.Sections[0]),
                Does.Contain("\"Name\": \"before\"")
            );
            Assert.That(model.Snapshot.Nodes.Count, Is.EqualTo(0));

            state.Name = "after";
            using var nodeReg = host.RegisterToggle("god-mode", () => flag, v => flag = v);
            model.Refresh();

            Assert.That(
                DebugPanelFormatter.FormatSection(model.Snapshot.Sections[0]),
                Does.Contain("\"Name\": \"after\"")
            );
            Assert.That(model.Snapshot.Nodes.Count, Is.EqualTo(1));
            Assert.That(model.Snapshot.Nodes[0].Id, Is.EqualTo("god-mode"));
        }

        [Test]
        public void Filters_NarrowSectionsAndNodesAndNotify()
        {
            using var host = SignalHost.Create().Build();
            using var reg = host.Scope()
                .AddSection("player", () => new { hp = 10 })
                .AddSection("audio", () => new { volume = 1 })
                .AddButton("player.heal", () => { }, label: "Heal Player")
                .AddButton("audio.mute", () => { }, label: "Mute Audio")
                .Build();

            var model = new DebugPanelModel(host);
            model.Refresh();

            var notifications = 0;
            model.SnapshotChanged += _ => notifications++;

            model.SetSectionFilter("play");
            model.SetNodeFilter("mute");

            Assert.That(notifications, Is.EqualTo(2));
            Assert.That(model.GetFilteredSections().Count, Is.EqualTo(1));
            Assert.That(model.GetFilteredSections()[0].Name, Is.EqualTo("player"));
            Assert.That(model.GetFilteredNodes().Count, Is.EqualTo(1));
            Assert.That(model.GetFilteredNodes()[0].Id, Is.EqualTo("audio.mute"));

            model.SetSectionFilter(null);
            model.SetNodeFilter(string.Empty);
            Assert.That(model.GetFilteredSections().Count, Is.EqualTo(2));
            Assert.That(model.GetFilteredNodes().Count, Is.EqualTo(2));
        }

        [Test]
        public async Task InvokeAndSetValue_UpdateHostAndEmitResults()
        {
            using var host = SignalHost.Create().Build();
            var count = 0;
            var enabled = false;
            using var reg = host.Scope()
                .AddButton("test.btn", () => count++)
                .AddToggle("test.toggle", () => enabled, v => enabled = v)
                .Build();

            var model = new DebugPanelModel(host);
            var results = new List<SignalCommandResult>();
            model.ResultReceived += results.Add;

            var r1 = await model.InvokeAsync("test.btn");
            var r2 = await model.SetValueAsync("test.toggle", SignalValue.From(true));

            Assert.That(r1.IsSuccess, Is.True);
            Assert.That(r2.IsSuccess, Is.True);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(enabled, Is.True);
            Assert.That(results.Count, Is.EqualTo(2));
            Assert.That(model.LastResult, Is.SameAs(r2));
        }

        private sealed class SampleState
        {
            public string Name { get; set; } = string.Empty;
            public int Hp { get; set; }
        }

        private sealed class ThrowingSection : ISignalSection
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
            public int ErrorCount { get; private set; }

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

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
                {
                    ErrorCount++;
                }
            }

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new();

                public void Dispose() { }
            }
        }
    }
}
