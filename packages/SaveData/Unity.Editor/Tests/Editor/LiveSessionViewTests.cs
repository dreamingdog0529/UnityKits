#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;
using UnityKits.SaveData.Validation;

namespace UnityKits.SaveData.Editor.Tests
{
    public sealed class LiveSessionViewTests
    {
        private string _root = null!;
        private SampleEditorSession _session = null!;
        private LiveSessionView _view = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "PlayerDataEditorTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _session = new SampleEditorSession(
                new DirectorySaveBackend(_root, NullLogger<DirectorySaveBackend>.Instance)
            );
            _view = new LiveSessionView(_session);
        }

        [TearDown]
        public void TearDown()
        {
            _view.Dispose();
            _session.DisposeAsync().AsTask().GetAwaiter().GetResult();
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        private LiveDocumentDescriptor Descriptor(string propertyName)
        {
            foreach (LiveDocumentDescriptor descriptor in _view.Documents)
            {
                if (descriptor.PropertyName == propertyName)
                    return descriptor;
            }

            Assert.Fail($"Descriptor '{propertyName}' not found.");
            return null!;
        }

        [Test]
        public void Documents_EnumeratesGeneratedDocAndBagProperties()
        {
            Assert.That(_view.Documents.Count, Is.EqualTo(3));

            LiveDocumentDescriptor profile = Descriptor("SampleProfile");
            Assert.That(profile.IsCollection, Is.False);
            Assert.That(profile.EntityType, Is.EqualTo(typeof(SampleProfile)));
            Assert.That(profile.KeyType, Is.Null);

            LiveDocumentDescriptor stats = Descriptor("Stats");
            Assert.That(stats.IsCollection, Is.False);
            Assert.That(stats.EntityType, Is.EqualTo(typeof(SampleStats)));

            LiveDocumentDescriptor items = Descriptor("Items");
            Assert.That(items.IsCollection, Is.True);
            Assert.That(items.EntityType, Is.EqualTo(typeof(SampleItem)));
            Assert.That(items.KeyType, Is.EqualTo(typeof(string)));
        }

        [Test]
        public void GetJson_SingleDoc_ReturnsCurrentValueAsJson()
        {
            _session.Stats.Replace(new SampleStats { Hp = 77 });

            string json = _view.GetJson("Stats");

            Assert.That(json, Does.Contain("\"Hp\": 77"));
        }

        [Test]
        public void ApplyJson_ValidJson_ReplacesValueAndFiresChanged()
        {
            DocChange<SampleStats>? observed = null;
            _session.Stats.Changed += change => observed = change;
            _ = _view.GetJsonWithVersion("Stats", out long capturedVersion);

            bool applied = _view.ApplyJson("Stats", capturedVersion, "{ \"Hp\": 42 }", out string? error);

            Assert.That(applied, Is.True, error);
            Assert.That(_session.Stats.Value.Hp, Is.EqualTo(42));
            Assert.That(observed, Is.Not.Null, "Changed did not fire");
            Assert.That(observed!.Value.Current.Hp, Is.EqualTo(42));
        }

        [Test]
        public void ApplyJson_MalformedJson_ErrorsWithoutMutation()
        {
            _session.Stats.Replace(new SampleStats { Hp = 7 });
            _ = _view.GetJsonWithVersion("Stats", out long capturedVersion);

            bool applied = _view.ApplyJson("Stats", capturedVersion, "{ not valid json", out string? error);

            Assert.That(applied, Is.False);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            Assert.That(_session.Stats.Value.Hp, Is.EqualTo(7));
        }

        [Test]
        public void ApplyJson_UnknownPropertyName_ErrorsWithoutMutation()
        {
            _session.Stats.Replace(new SampleStats { Hp = 7 });
            _ = _view.GetJsonWithVersion("Stats", out long capturedVersion);

            bool applied = _view.ApplyJson("Stats", capturedVersion, "{ \"Hpp\": 5 }", out string? error);

            Assert.That(applied, Is.False);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            Assert.That(_session.Stats.Value.Hp, Is.EqualTo(7));
        }

        [Test]
        public void AddEntryJson_NewEntity_UpsertsAndFiresChanged()
        {
            BagChange<string, SampleItem>? observed = null;
            _session.Items.Changed += change => observed = change;

            bool added = _view.AddEntryJson("Items", "{ \"ItemId\": \"potion\", \"Count\": 3 }", out string? error);

            Assert.That(added, Is.True, error);
            Assert.That(_session.Items.Snapshot["potion"].Count, Is.EqualTo(3));
            Assert.That(observed, Is.Not.Null, "Changed did not fire");
            Assert.That(observed!.Value.Kind, Is.EqualTo(PlayerDataChangeKind.Upserted));
        }

        [Test]
        public void ApplyEntryJson_SameKey_SetsEntityAndFiresChanged()
        {
            _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
            BagChange<string, SampleItem>? observed = null;
            _session.Items.Changed += change => observed = change;

            bool applied = _view.ApplyEntryJson(
                "Items",
                "potion",
                "{ \"ItemId\": \"potion\", \"Count\": 5 }",
                out string? error
            );

            Assert.That(applied, Is.True, error);
            Assert.That(_session.Items.Snapshot["potion"].Count, Is.EqualTo(5));
            Assert.That(observed, Is.Not.Null, "Changed did not fire");
            Assert.That(observed!.Value.Key, Is.EqualTo("potion"));
        }

        [Test]
        public void ApplyEntryJson_KeyChangingPayload_ErrorsWithoutPartialMutation()
        {
            _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });

            bool applied = _view.ApplyEntryJson(
                "Items",
                "potion",
                "{ \"ItemId\": \"elixir\", \"Count\": 9 }",
                out string? error
            );

            Assert.That(applied, Is.False);
            Assert.That(error, Is.Not.Null);
            Assert.That(error, Does.Contain("elixir"));
            Assert.That(_session.Items.Snapshot["potion"].Count, Is.EqualTo(3));
            Assert.That(_session.Items.ContainsKey("elixir"), Is.False);
        }

        [Test]
        public void RemoveEntry_ExistingKey_RemovesAndFiresChanged()
        {
            _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
            BagChange<string, SampleItem>? observed = null;
            _session.Items.Changed += change => observed = change;

            bool removed = _view.RemoveEntry("Items", "potion");

            Assert.That(removed, Is.True);
            Assert.That(_session.Items.Count, Is.EqualTo(0));
            Assert.That(observed, Is.Not.Null, "Changed did not fire");
            Assert.That(observed!.Value.Kind, Is.EqualTo(PlayerDataChangeKind.Removed));
            Assert.That(_view.RemoveEntry("Items", "potion"), Is.False);
        }

        [Test]
        public void GetEntryKeysAndGetEntryJson_ReflectSnapshot()
        {
            _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
            _session.Items.Upsert(new SampleItem { ItemId = "elixir", Count = 1 });

            IReadOnlyList<object> keys = _view.GetEntryKeys("Items");
            string json = _view.GetEntryJson("Items", "potion");

            Assert.That(keys.Count, Is.EqualTo(2));
            Assert.That(keys, Has.Member("potion"));
            Assert.That(keys, Has.Member("elixir"));
            Assert.That(json, Does.Contain("\"Count\": 3"));
        }

        [Test]
        public void CanEdit_RoundTrippableDoc_True()
        {
            bool canEdit = _view.CanEdit("Stats", out string? reason);

            Assert.That(canEdit, Is.True, reason);
            Assert.That(reason, Is.Null);
        }

        [Test]
        public void CanEdit_NonSerializableDoc_ViewOnlyWithReasonAndApplyRefused()
        {
            GateSession gate = new GateSession(
                new DirectorySaveBackend(_root, NullLogger<DirectorySaveBackend>.Instance)
            );
            using (LiveSessionView view = new LiveSessionView(gate))
            {
                bool canEdit = view.CanEdit("Plain", out string? reason);

                Assert.That(canEdit, Is.False);
                Assert.That(reason, Is.Not.Null.And.Not.Empty);
                Assert.That(view.GetJson("Plain"), Does.Contain("Value"));

                SamplePlainDoc before = gate.Plain.Value;
                _ = view.GetJsonWithVersion("Plain", out long capturedVersion);
                bool applied = view.ApplyJson("Plain", capturedVersion, "{ \"Value\": 1 }", out string? error);

                Assert.That(applied, Is.False);
                Assert.That(error, Is.Not.Null.And.Not.Empty);
                Assert.That(gate.Plain.Value, Is.SameAs(before));
            }
        }

        [Test]
        public void ConsumeChangeFlag_MutationViaSessionApi_TrueThenFalse()
        {
            _view.ConsumeChangeFlag();

            _session.Stats.Replace(new SampleStats { Hp = 1 });

            Assert.That(_view.ConsumeChangeFlag(), Is.True);
            Assert.That(_view.ConsumeChangeFlag(), Is.False);
        }

        [Test]
        public void ConsumeChangeFlag_BagMutation_True()
        {
            _view.ConsumeChangeFlag();

            _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 1 });

            Assert.That(_view.ConsumeChangeFlag(), Is.True);
        }

        [Test]
        public void Dispose_MutationsNoLongerSetFlag()
        {
            _view.ConsumeChangeFlag();
            _view.Dispose();

            _session.Stats.Replace(new SampleStats { Hp = 2 });
            _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 1 });

            Assert.That(_view.ConsumeChangeFlag(), Is.False);
        }

        [Test]
        public void ApplyJsonWithExpectedVersion_SucceedsWhenCurrentAndRejectsStaleVersion()
        {
            _session.Stats.Replace(new SampleStats { Hp = 10 });
            string _ = _view.GetJsonWithVersion("Stats", out long capturedVersion);

            Assert.That(
                _view.ApplyJson("Stats", capturedVersion, "{ \"Hp\": 20 }", out string? okError),
                Is.True,
                okError
            );
            Assert.That(_session.Stats.Value.Hp, Is.EqualTo(20));

            // 古い版の再適用は競合として拒否され、値が保持されること
            Assert.That(_view.ApplyJson("Stats", capturedVersion, "{ \"Hp\": 99 }", out string? staleError), Is.False);
            Assert.That(staleError, Is.Not.Null.And.Not.Empty);
            Assert.That(_session.Stats.Value.Hp, Is.EqualTo(20));
        }

        [Test]
        public void ApplyJson_DuplicateCollectionKeys_RejectsWithoutMutation()
        {
            _session.Items.Upsert(new SampleItem { ItemId = "potion", Count = 3 });
            string _ = _view.GetJsonWithVersion("Items", out long capturedVersion);

            bool applied = _view.ApplyJson(
                "Items",
                capturedVersion,
                "{ \"potion\": { \"ItemId\": \"potion\", \"Count\": 5 }, \"potion\": { \"ItemId\": \"potion\", \"Count\": 9 } }",
                out string? error
            );

            Assert.That(applied, Is.False);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            Assert.That(_session.Items.Snapshot["potion"].Count, Is.EqualTo(3));
        }

        private sealed class GateSession : SaveSession
        {
            public GateSession(ISaveBackend backend)
                : base(backend)
            {
                Plain = AddDocument("plain", static () => new SamplePlainDoc());
            }

            public IDoc<SamplePlainDoc> Plain { get; }
        }
    }
}
