using System;
using System.Text.Json;
using NUnit.Framework;

namespace UnityKits.Debug.Tests
{
    public sealed class DebugSnapshotTests
    {
        private static readonly JsonSerializerOptions _camelCaseOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };

        [Test]
        public void Capture_SortsSectionsByNameOrdinal_AndIncludesControls()
        {
            var registry = new DebugControlRegistry();
            using var reg = registry.Register(new DebugButton("ping", () => { }));
            var sections = new IDebugSection[]
            {
                new StubSection("player", new { hp = 10 }),
                new StubSection("audio", new { volume = 0.8 }),
            };

            var snapshot = DebugSnapshot.Capture(sections, registry);

            Assert.That(snapshot.Sections.Count, Is.EqualTo(2));
            Assert.That(snapshot.Sections[0].Name, Is.EqualTo("audio"));
            Assert.That(snapshot.Sections[0].IsError, Is.False);
            Assert.That(snapshot.Sections[0].Data!.Value.GetProperty("volume").GetDouble(), Is.EqualTo(0.8d));
            Assert.That(snapshot.Sections[1].Name, Is.EqualTo("player"));
            Assert.That(snapshot.Sections[1].Data!.Value.GetProperty("hp").GetInt32(), Is.EqualTo(10));

            Assert.That(snapshot.Controls.Count, Is.EqualTo(1));
            Assert.That(snapshot.Controls[0].Id, Is.EqualTo("ping"));
        }

        [Test]
        public void Capture_WithoutControls_ReturnsEmptyControls()
        {
            var snapshot = DebugSnapshot.Capture(new IDebugSection[] { new StubSection("save", new { slot = 1 }) });

            Assert.That(snapshot.Sections.Count, Is.EqualTo(1));
            Assert.That(snapshot.Controls, Is.Empty);
        }

        [Test]
        public void Capture_ThrowingSection_IsIsolatedAsErrorSection()
        {
            var expected = new InvalidOperationException("capture failed");
            var sections = new IDebugSection[]
            {
                new ThrowingSection("broken", expected),
                new StubSection("ok", new { ready = true }),
            };

            var snapshot = DebugSnapshot.Capture(sections);

            Assert.That(snapshot.Sections.Count, Is.EqualTo(2));
            Assert.That(snapshot.Sections[0].Name, Is.EqualTo("broken"));
            Assert.That(snapshot.Sections[0].IsError, Is.True);
            Assert.That(snapshot.Sections[0].Data, Is.Null);
            Assert.That(snapshot.Sections[0].Error, Is.EqualTo("capture failed"));
            Assert.That(snapshot.Sections[0].Exception, Is.SameAs(expected));

            Assert.That(snapshot.Sections[1].Name, Is.EqualTo("ok"));
            Assert.That(snapshot.Sections[1].IsError, Is.False);
            Assert.That(snapshot.Sections[1].Data!.Value.GetProperty("ready").GetBoolean(), Is.True);
        }

        [Test]
        public void Capture_UndefinedJsonElement_NormalizesToNullAndSerializes()
        {
            var snapshot = DebugSnapshot.Capture(new IDebugSection[] { new UndefinedSection("empty") });

            Assert.That(snapshot.Sections[0].IsError, Is.False);
            Assert.That(snapshot.Sections[0].Data, Is.Null);

            var json = JsonSerializer.Serialize(snapshot, _camelCaseOptions);
            StringAssert.Contains("\"name\":\"empty\"", json);
        }

        [Test]
        public void Capture_SerializesErrorSectionWithoutException()
        {
            var snapshot = DebugSnapshot.Capture(
                new IDebugSection[] { new ThrowingSection("broken", new InvalidOperationException("secret-stack")) }
            );

            var json = JsonSerializer.Serialize(snapshot, _camelCaseOptions);

            StringAssert.Contains("\"isError\":true", json);
            StringAssert.Contains("\"error\":\"secret-stack\"", json);
            Assert.That(json, Does.Not.Contain("\"exception\""));
        }

        [Test]
        public void Capture_NullSectionsOrNullElement_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => DebugSnapshot.Capture(null!));
            Assert.Throws<ArgumentException>(() => DebugSnapshot.Capture(new IDebugSection[] { null! }));
        }

        private sealed class StubSection : IDebugSection
        {
            private readonly object _payload;

            public StubSection(string name, object payload)
            {
                Name = name;
                _payload = payload;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => JsonSerializer.SerializeToElement(_payload);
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

        private sealed class UndefinedSection : IDebugSection
        {
            public UndefinedSection(string name)
            {
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => default;
        }
    }
}
