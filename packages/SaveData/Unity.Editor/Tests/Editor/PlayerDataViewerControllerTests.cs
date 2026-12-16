#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using MemoryPack;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Editor.Tests
{
    public sealed class PlayerDataViewerControllerTests
    {
        private string _root = null!;
        private string _saveRoot = null!;
        private PlayerDataViewerController _controller = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "PlayerDataEditorTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _saveRoot = SampleSaveMenu.Create(_root);

            _controller = new PlayerDataViewerController();
            _controller.RefreshSessionTypes();
            _controller.SelectSession(typeof(SampleEditorSession));
            _controller.Scan(_saveRoot);
            _controller.SelectSave(_controller.Saves[0]);
            Assert.That(_controller.CurrentSave, Is.Not.Null, _controller.LoadError);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        private string ProfileJson()
        {
            DocumentView? view = _controller.GetDocumentView("SampleProfile");
            Assert.That(view, Is.Not.Null);
            Assert.That(view!.Json, Is.Not.Null);
            return view!.Json!;
        }

        private DateTime ManifestStampUtc() => File.GetLastWriteTimeUtc(Path.Combine(_saveRoot, "current.bin"));

        [Test]
        public void SessionDropdown_ExcludesTestFixtureSessions()
        {
            PlayerDataViewerController controller = new PlayerDataViewerController();
            controller.RefreshSessionTypes();

            Assert.That(
                controller.SessionTypes,
                Has.No.Member(typeof(SampleEditorSession)),
                "sessions declared by test fixtures must not be offered in the viewer session dropdown"
            );
            foreach (Type type in controller.SessionTypes)
            {
                foreach (System.Reflection.AssemblyName reference in type.Assembly.GetReferencedAssemblies())
                    Assert.That(
                        reference.Name,
                        Is.Not.EqualTo("nunit.framework").IgnoreCase,
                        "any session type from a test assembly must be excluded"
                    );
            }
        }

        [Test]
        public void ApplyJson_EditableDocument_PersistsNewValue()
        {
            string editedJson = ProfileJson().Replace("\"hero\"", "\"edited\"");

            bool applied = _controller.ApplyJson("SampleProfile", editedJson, out string? error);

            Assert.That(applied, Is.True, error);
            Assert.That(error, Is.Null);
            Assert.That(ProfileJson(), Does.Contain("edited"));

            PlayerDataViewerController fresh = new PlayerDataViewerController();
            fresh.SelectSession(typeof(SampleEditorSession));
            fresh.Scan(_saveRoot);
            fresh.SelectSave(fresh.Saves[0]);
            DocumentView? reloaded = fresh.GetDocumentView("SampleProfile");
            Assert.That(reloaded, Is.Not.Null);
            Assert.That(reloaded!.Json, Does.Contain("edited"));
            DocumentView? mystery = fresh.GetDocumentView("mystery");
            Assert.That(mystery, Is.Not.Null);
            Assert.That(mystery!.Entry.Bytes, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
        }

        [Test]
        public void ApplyJson_MalformedJson_FailsWithoutDiskChange()
        {
            DateTime stampBefore = ManifestStampUtc();

            bool applied = _controller.ApplyJson("SampleProfile", "{ not valid json", out string? error);

            Assert.That(applied, Is.False);
            Assert.That(error, Does.Contain("JSON"));
            Assert.That(ManifestStampUtc(), Is.EqualTo(stampBefore));
            Assert.That(ProfileJson(), Does.Contain("hero"));
        }

        [Test]
        public void ApplyJson_UnknownPropertyName_FailsWithoutDiskChange()
        {
            DateTime stampBefore = ManifestStampUtc();

            bool applied = _controller.ApplyJson("SampleProfile", "{ \"NoSuchProperty\": 1 }", out string? error);

            Assert.That(applied, Is.False);
            Assert.That(error, Does.Contain("JSON"));
            Assert.That(ManifestStampUtc(), Is.EqualTo(stampBefore));
        }

        [Test]
        public void ApplyJson_NonEditableDocuments_Fail()
        {
            Assert.That(_controller.ApplyJson("mystery", "{}", out string? unknownError), Is.False);
            Assert.That(unknownError, Does.Contain("not editable"));
            Assert.That(_controller.ApplyJson("Stats", "{}", out string? unreadableError), Is.False);
            Assert.That(unreadableError, Does.Contain("not editable"));
            Assert.That(_controller.ApplyJson("no-such-key", "{}", out string? missingError), Is.False);
            Assert.That(missingError, Does.Contain("does not exist"));
        }

        [Test]
        public void ApplyJsonDetailed_ExternalGenerationAdvance_ReturnsGenerationConflictAndDeletionCandidates()
        {
            DocumentView? initialItems = _controller.GetDocumentView("items-v1");
            Assert.That(initialItems, Is.Not.Null);
            string baseJson = initialItems!.Json!;

            // Advance the save generation on disk with a new item so the viewer's draft becomes stale.
            DirectorySaveBackend externalBackend = new DirectorySaveBackend(
                _controller.CurrentSave!.Location.Directory,
                NullLogger<DirectorySaveBackend>.Instance
            );
            SaveBundle? existing = externalBackend.ReadAsync().AsTask().GetAwaiter().GetResult();
            Assert.That(existing, Is.Not.Null);

            ConcurrentDictionary<string, SampleItem> externalItems = MemoryPackSerializer.Deserialize<
                ConcurrentDictionary<string, SampleItem>
            >(existing!.Documents["items-v1"])!;
            externalItems["elixir"] = new SampleItem { ItemId = "elixir", Count = 4 };

            Dictionary<string, byte[]> updatedDocs = new Dictionary<string, byte[]>(
                existing.Documents,
                StringComparer.Ordinal
            )
            {
                ["items-v1"] = MemoryPackSerializer.Serialize(externalItems),
            };
            externalBackend
                .WriteAsync(new SaveBundle(existing.FormatVersion, updatedDocs))
                .AsTask()
                .GetAwaiter()
                .GetResult();

            string draftJson = baseJson.Replace("\"Count\": 3", "\"Count\": 99");
            OfflineApplyResult result = _controller.ApplyJsonDetailed("items-v1", draftJson);

            Assert.That(result.Status, Is.EqualTo(OfflineApplyStatus.GenerationConflict));
            Assert.That(result.WasApplied, Is.False);
            Assert.That(result.ExpectedGeneration, Is.Not.Null);
            Assert.That(result.ActualGeneration, Is.GreaterThan(result.ExpectedGeneration!.Value));
            Assert.That(result.CurrentJson, Is.Not.Null);
            Assert.That(result.CurrentJson, Does.Contain("elixir"));

            DocumentConflictInfo conflict = DocumentConflictInfo.Build(
                isLive: false,
                documentLabel: "Items",
                expectedVersion: result.ExpectedGeneration.Value,
                currentVersion: result.ActualGeneration,
                baseJson: baseJson,
                currentJson: result.CurrentJson,
                draftJson: draftJson,
                message: result.Error ?? "Generation conflict"
            );

            Assert.That(conflict.DeletionCandidates, Has.Count.GreaterThanOrEqualTo(1));
            bool foundElixirDeletion = false;
            foreach (ConflictDiffEntry entry in conflict.DeletionCandidates)
            {
                if (entry.Path == "elixir")
                {
                    foundElixirDeletion = true;
                    Assert.That(entry.IsDeletionCandidate, Is.True);
                    Assert.That(entry.Kind, Is.EqualTo(ConflictDiffKind.RemovedByDraft));
                }
            }

            Assert.That(foundElixirDeletion, Is.True);
        }
    }
}
