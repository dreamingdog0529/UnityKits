using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;
using SignalRouter.Kernel;

namespace SignalRouter.Adapter.Unity.Tests
{
    public sealed class EnvironmentManifestTests
    {
        private sealed class RecordingObserver : IRecordingObserver
        {
            internal bool Opened;
            internal bool Closed;
            internal string FailureCode;

            public void OnOpened(OperationId recording) => Opened = true;

            public void OnOpenRefused(OperationId recording, string reasonCode) =>
                FailureCode = reasonCode;

            public void OnClosed(OperationId recording, RecordingCloseReason reason) =>
                Closed = true;

            public void OnFailed(OperationId recording, string reasonCode) =>
                FailureCode = reasonCode;
        }

        private static readonly ArtifactReadLimits Limits = new ArtifactReadLimits(
            maxArtifactBytes: 8L * 1024 * 1024,
            maxRecordCount: 4096,
            maxRecordBytes: 1024 * 1024,
            maxBlobBytes: 1024 * 1024,
            maxStringLength: 64 * 1024
        );

        private string storeDir;
        private FileArtifactStore store;
        private CatalogSampleWorldInstance world;

        [SetUp]
        public void SetUp()
        {
            storeDir = Path.Combine(
                Path.GetTempPath(),
                "sr-manifest-" + System.Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(storeDir);
            store = new FileArtifactStore(storeDir);
        }

        [TearDown]
        public void TearDown()
        {
            world?.Host.TearDown();
            if (Directory.Exists(storeDir))
            {
                Directory.Delete(storeDir, recursive: true);
            }
        }

        [Test]
        public void SameManifestPasses()
        {
            var artifact = RecordWith(CatalogSampleWorldInstance.DefaultManifest);
            var result = EnvironmentManifestGate.Check(
                artifact,
                CatalogSampleWorldInstance.DefaultManifest,
                Limits
            );
            Assert.IsTrue(result.Passed, result.Code);
        }

        [Test]
        public void DifferentManifestStopsWithTheMismatchedFields()
        {
            var artifact = RecordWith(CatalogSampleWorldInstance.DefaultManifest);
            var other = new List<ManifestEntry>
            {
                new ManifestEntry("build", FieldValue.Of("sample-build-2")),
                new ManifestEntry("data-version", FieldValue.Of(3L)),
            };

            var result = EnvironmentManifestGate.Check(artifact, other, Limits);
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
            var result = EnvironmentManifestGate.Check(
                artifact,
                CatalogSampleWorldInstance.DefaultManifest,
                Limits
            );
            Assert.IsFalse(result.Passed);
            Assert.AreEqual("EnvironmentManifestMissing", result.Code);
        }

        [Test]
        public void NoManifestOnEitherSidePasses()
        {
            var artifact = RecordWith(new List<ManifestEntry>());
            var result = EnvironmentManifestGate.Check(artifact, new List<ManifestEntry>(), Limits);
            Assert.IsTrue(result.Passed, result.Code);
        }

        private byte[] RecordWith(IReadOnlyList<ManifestEntry> manifest)
        {
            world = CatalogSampleWorldInstance.Create(store: store, manifest: manifest);
            for (var frame = 0; frame < 120; frame++)
            {
                world.Host.PumpHost.DriveFrame();
                if (!world.Host.PumpHost.LastFrameHadWork)
                {
                    break;
                }
            }
            var profile = SampleWorld.RecordingProfile();
            var observer = new RecordingObserver();
            var recording = world.Runtime.Recording.OpenRecording(
                new RecordingOpenRequest(
                    profile.Reference,
                    profile.RecordView,
                    profile.Scope,
                    profile.RedactionPolicy
                ),
                observer
            );
            DriveUntil(() => observer.Opened || observer.FailureCode != null);
            Assert.IsTrue(observer.Opened, observer.FailureCode);

            var closer = new RecordingObserver();
            world.Runtime.Recording.CloseRecording(recording, closer);
            DriveUntil(() => closer.Closed || closer.FailureCode != null);
            Assert.IsTrue(closer.Closed, closer.FailureCode);

            var artifact = store.ReadAll(recording.Value, 64L * 1024 * 1024);
            world.Host.TearDown();
            world = null;
            return artifact;
        }

        private void DriveUntil(System.Func<bool> done)
        {
            for (var frame = 0; frame < 600 && !done(); frame++)
            {
                world.Host.PumpHost.DriveFrame();
            }

            Assert.IsTrue(
                done(),
                "The recording operation did not settle within the frame budget."
            );
        }
    }
}
