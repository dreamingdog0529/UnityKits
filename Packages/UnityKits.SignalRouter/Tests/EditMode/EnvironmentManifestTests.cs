using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using NUnit.Framework;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class EnvironmentManifestTests
    {
        private sealed class RecordingObserver : IRecordingObserver
        {
            internal bool _opened;
            internal bool _closed;
            internal string _failureCode;

            public void OnOpened(OperationId recording) => _opened = true;

            public void OnOpenRefused(OperationId recording, string reasonCode) => _failureCode = reasonCode;

            public void OnClosed(OperationId recording, RecordingCloseReason reason) => _closed = true;

            public void OnFailed(OperationId recording, string reasonCode) => _failureCode = reasonCode;
        }

        private static readonly SessionReadLimits _limits = new SessionReadLimits(maxSessionBytes: 8L * 1024 * 1024, maxRecordCount: 4096, maxRecordBytes: 1024 * 1024, maxBlobBytes: 1024 * 1024, maxStringLength: 64 * 1024);

        private string _storeDir;
        private FileSessionStore _store;
        private CatalogSampleWorldInstance _world;

        [SetUp]
        public void SetUp()
        {
            _storeDir = Path.Combine(Path.GetTempPath(), "sr-manifest-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_storeDir);
            _store = new FileSessionStore(_storeDir);
        }

        [TearDown]
        public void TearDown()
        {
            _world?.TearDown();
            if (Directory.Exists(_storeDir))
            {
                Directory.Delete(_storeDir, recursive: true);
            }
        }

        [Test]
        public void SameManifestPasses()
        {
            var artifact = RecordWith(CatalogSampleWorldInstance.DefaultManifest);
            var result = EnvironmentManifestGate.Check(artifact, CatalogSampleWorldInstance.DefaultManifest, _limits);
            Assert.IsTrue(result.Passed, result.Code);
        }

        [Test]
        public void DifferentManifestStopsWithTheMismatchedFields()
        {
            var artifact = RecordWith(CatalogSampleWorldInstance.DefaultManifest);
            var other = new List<ManifestEntry> { new ManifestEntry("build", FieldValue.Of("sample-build-2")), new ManifestEntry("data-version", FieldValue.Of(3L)) };

            var result = EnvironmentManifestGate.Check(artifact, other, _limits);
            Assert.IsFalse(result.Passed);
            Assert.AreEqual("EnvironmentManifestMismatch", result.Code);
            Assert.AreEqual(1, result.Mismatches.Count);
            Assert.AreEqual("build", result.Mismatches[0].Name);
            Assert.AreEqual("sample-build-1", result.Mismatches[0].Recorded.Value.AsString);
            Assert.AreEqual("sample-build-2", result.Mismatches[0].Current.Value.AsString);
        }

        [Test]
        public void ManifestOnOneSideOnlyIsMissing()
        {
            var artifact = RecordWith(new List<ManifestEntry>());
            var result = EnvironmentManifestGate.Check(artifact, CatalogSampleWorldInstance.DefaultManifest, _limits);
            Assert.IsFalse(result.Passed);
            Assert.AreEqual("EnvironmentManifestMissing", result.Code);
        }

        [Test]
        public void NoManifestOnEitherSidePasses()
        {
            var artifact = RecordWith(new List<ManifestEntry>());
            var result = EnvironmentManifestGate.Check(artifact, new List<ManifestEntry>(), _limits);
            Assert.IsTrue(result.Passed, result.Code);
        }

        private byte[] RecordWith(IReadOnlyList<ManifestEntry> manifest)
        {
            _world = CatalogSampleWorldInstance.Create(store: _store, manifest: manifest);
            for (var frame = 0; frame < 120; frame++)
            {
                _world.AdvanceHost.DriveFrame();
                if (!_world.AdvanceHost.LastFrameHadWork)
                {
                    break;
                }
            }

            var observer = new RecordingObserver();
            var recording = _world.Kernel.Recording.Start(new RecordingOpenRequest("sample-strict", SampleWorld.RecordView, ViewContractDescriptor.RootScope, SampleWorld.RedactionPolicy, ImmutableArray.CreateRange(new[] { SampleWorld.CountAtLeastOne, SampleWorld.CountAtLeastTwo })), observer);
            DriveUntil(() => observer._opened || observer._failureCode != null);
            Assert.IsTrue(observer._opened, observer._failureCode);

            var closer = new RecordingObserver();
            _world.Kernel.Recording.Stop(recording, closer);
            DriveUntil(() => closer._closed || closer._failureCode != null);
            Assert.IsTrue(closer._closed, closer._failureCode);

            var artifact = _store.ReadAll(recording.Value, 64L * 1024 * 1024);
            _world.TearDown();
            _world = null;
            return artifact;
        }

        private void DriveUntil(System.Func<bool> done)
        {
            for (var frame = 0; frame < 600 && !done(); frame++)
            {
                _world.AdvanceHost.DriveFrame();
            }

            Assert.IsTrue(done(), "The recording operation did not settle within the frame budget.");
        }
    }
}
