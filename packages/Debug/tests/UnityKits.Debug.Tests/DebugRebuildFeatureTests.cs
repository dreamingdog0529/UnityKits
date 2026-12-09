using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace UnityKits.Debug.Tests
{
    public sealed class DebugRebuildFeatureTests
    {
        private static readonly string[] _difficultyOptions = { "Easy", "Normal", "Hard" };

        [Test]
        public void DebugSectionCreate_CapturesTypedAndJsonElementState()
        {
            var typed = DebugSection.Create("player", () => new { hp = 42, name = "Hero" });
            var raw = DebugSection.Create("raw", () => JsonSerializer.SerializeToElement(new { ok = true }));

            var typedElem = typed.CaptureSnapshot();
            var rawElem = raw.CaptureSnapshot();

            Assert.That(typed.Name, Is.EqualTo("player"));
            Assert.That(typedElem.GetProperty("hp").GetInt32(), Is.EqualTo(42));
            Assert.That(typedElem.GetProperty("name").GetString(), Is.EqualTo("Hero"));
            Assert.That(rawElem.GetProperty("ok").GetBoolean(), Is.True);

            Assert.Throws<ArgumentNullException>(() => DebugSection.Create(null!, () => new { }));
            Assert.Throws<ArgumentException>(() => DebugSection.Create("   ", () => new { }));
            Assert.Throws<ArgumentNullException>(() => DebugSection.Create("a", (Func<JsonElement>)null!));
        }

        [Test]
        public void HubScope_RegistersAndDisposesSectionsAndAllControlKinds()
        {
            var hub = new DebugHub();
            var invoked = 0;
            var godMode = false;
            var speed = 5.0;
            var difficulty = "Normal";
            var name = "Alice";

            using (
                hub.Scope()
                    .AddSection("player", () => new { hp = 100 })
                    .AddSection("meta", () => JsonSerializer.SerializeToElement(new { version = 1 }))
                    .AddButton("player.reset", () => invoked++, label: "Reset")
                    .AddToggle("player.god", () => godMode, v => godMode = v, label: "God")
                    .AddSlider("player.speed", 0, 20, () => speed, v => speed = v, step: 0.5, label: "Speed")
                    .AddSelect(
                        "player.difficulty",
                        _difficultyOptions,
                        () => difficulty,
                        v => difficulty = v,
                        label: "Difficulty"
                    )
                    .AddInput("player.name", () => name, v => name = v, label: "Name")
                    .Build()
            )
            {
                Assert.That(hub.Sections.Count, Is.EqualTo(2));
                Assert.That(hub.Sections.Contains("player"), Is.True);
                Assert.That(hub.Controls.Count, Is.EqualTo(5));
                Assert.That(hub.Controls.Contains("player.speed"), Is.True);

                Assert.That(hub.Invoke("player.reset").IsSuccess, Is.True);
                Assert.That(hub.SetValue("player.god", true).IsSuccess, Is.True);
                Assert.That(hub.SetValue("player.speed", 12.5).IsSuccess, Is.True);
                Assert.That(hub.SetValue("player.difficulty", "Hard").IsSuccess, Is.True);
                Assert.That(hub.SetValue("player.name", "Bob").IsSuccess, Is.True);

                Assert.That(invoked, Is.EqualTo(1));
                Assert.That(godMode, Is.True);
                Assert.That(speed, Is.EqualTo(12.5));
                Assert.That(difficulty, Is.EqualTo("Hard"));
                Assert.That(name, Is.EqualTo("Bob"));

                var json = hub.CaptureJson(indented: true);
                Assert.That(json, Does.Contain("\"sections\""));
                Assert.That(json, Does.Contain("\"controls\""));
                Assert.That(json, Does.Contain("\"player.speed\""));
            }

            Assert.That(hub.Sections.Count, Is.EqualTo(0));
            Assert.That(hub.Controls.Count, Is.EqualTo(0));
        }

        [Test]
        public void HubScope_RollsBackAllPriorRegistrationsOnDuplicate()
        {
            var hub = new DebugHub();
            using var existing = hub.RegisterControl(new DebugButton("dup", () => { }));

            Assert.Throws<ArgumentException>(() =>
                hub.Scope()
                    .AddSection("tempSection", () => new { value = 1 })
                    .AddButton("tempButton", () => { })
                    .AddButton("dup", () => { })
                    .Build()
            );

            Assert.That(hub.Sections.Count, Is.EqualTo(0));
            Assert.That(hub.Controls.Count, Is.EqualTo(1));
            Assert.That(hub.Controls.Contains("tempButton"), Is.False);
            Assert.That(hub.Controls.Contains("dup"), Is.True);
        }

        [Test]
        public void CoreEvents_FireOnRegisterUnregisterCaptureAndExecution()
        {
            var hub = new DebugHub();
            var registeredSections = new List<string>();
            var unregisteredSections = new List<string>();
            var registeredControls = new List<string>();
            var unregisteredControls = new List<string>();
            var executions = new List<DebugControlExecution>();
            var snapshots = new List<DebugSnapshot>();
            var hubChanges = 0;

            hub.Sections.SectionRegistered += s => registeredSections.Add(s.Name);
            hub.Sections.SectionUnregistered += s => unregisteredSections.Add(s.Name);
            hub.Controls.ControlRegistered += c => registeredControls.Add(c.Id);
            hub.Controls.ControlUnregistered += c => unregisteredControls.Add(c.Id);
            hub.ControlExecuted += e => executions.Add(e);
            hub.SnapshotCaptured += s => snapshots.Add(s);
            hub.Changed += () => hubChanges++;

            var reg = hub.Scope().AddSection("sys", () => new { ok = true }).AddButton("sys.ping", () => { }).Build();

            hub.CaptureSnapshot();
            hub.Invoke("sys.ping");
            hub.Invoke("sys.missing");
            reg.Dispose();

            Assert.That(registeredSections, Has.Count.EqualTo(1));
            Assert.That(unregisteredSections, Has.Count.EqualTo(1));
            Assert.That(registeredControls, Has.Count.EqualTo(1));
            Assert.That(unregisteredControls, Has.Count.EqualTo(1));
            Assert.That(snapshots, Has.Count.EqualTo(1));
            Assert.That(hubChanges, Is.EqualTo(4));

            Assert.That(executions, Has.Count.EqualTo(2));
            Assert.That(executions[0].ControlId, Is.EqualTo("sys.ping"));
            Assert.That(executions[0].Kind, Is.EqualTo(DebugControlKind.Button));
            Assert.That(executions[0].IsSuccess, Is.True);
            Assert.That(executions[1].ControlId, Is.EqualTo("sys.missing"));
            Assert.That(executions[1].Kind, Is.Null);
            Assert.That(executions[1].Result.Error, Is.EqualTo(DebugControlError.NotFound));
        }

        [Test]
        public void SnapshotToJson_SupportsCompactAndIndentedOutput()
        {
            var hub = new DebugHub();
            using var reg = hub.RegisterSection(DebugSection.Create("jp", () => new { text = "日本語" }));

            var snapshot = hub.CaptureSnapshot();
            var compact = snapshot.ToJson(indented: false);
            var indented = snapshot.ToJson(indented: true);

            Assert.That(compact, Does.Not.Contain("\n"));
            Assert.That(indented, Does.Contain("\n"));
            Assert.That(indented, Does.Contain("日本語"));
        }
    }
}
