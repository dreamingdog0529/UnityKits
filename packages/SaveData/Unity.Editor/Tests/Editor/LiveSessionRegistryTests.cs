using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;
using UnityKits.SaveData.Unity;

namespace UnityKits.SaveData.Editor.Tests
{
    public sealed class LiveSessionRegistryTests
    {
        private string _root;
        private ISaveSession _session;
        private int _changedCount;
        private Action _changedHandler;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "PlayerDataEditorTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _session = new SampleEditorSession(
                new DirectorySaveBackend(_root, NullLogger<DirectorySaveBackend>.Instance)
            );

            LiveSessionRegistry.ClearForTests();
            _changedCount = 0;
            _changedHandler = () => _changedCount++;
            LiveSessionRegistry.Changed += _changedHandler;
        }

        [TearDown]
        public void TearDown()
        {
            LiveSessionRegistry.Changed -= _changedHandler;
            LiveSessionRegistry.ClearForTests();
            _session.DisposeAsync().AsTask().GetAwaiter().GetResult();
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        [Test]
        public void Register_AddsEntryWithNameAndSameSessionInstance()
        {
            using IDisposable token = LiveSessionRegistry.Register("main", _session);

            IReadOnlyList<LiveSessionEntry> entries = LiveSessionRegistry.Entries;
            Assert.That(entries.Count, Is.EqualTo(1));
            Assert.That(entries[0].Name, Is.EqualTo("main"));
            Assert.That(entries[0].Session, Is.SameAs(_session));
        }

        [Test]
        public void Register_FiresChanged()
        {
            using IDisposable token = LiveSessionRegistry.Register("main", _session);

            Assert.That(_changedCount, Is.EqualTo(1));
        }

        [Test]
        public void TokenDispose_RemovesEntryAndFiresChanged()
        {
            IDisposable token = LiveSessionRegistry.Register("main", _session);
            int countAfterRegister = _changedCount;

            token.Dispose();

            Assert.That(LiveSessionRegistry.Entries, Is.Empty);
            Assert.That(_changedCount, Is.EqualTo(countAfterRegister + 1));
        }

        [Test]
        public void TokenDispose_Twice_DoesNotThrowAndFiresChangedOnce()
        {
            IDisposable token = LiveSessionRegistry.Register("main", _session);
            int countAfterRegister = _changedCount;

            token.Dispose();
            Assert.DoesNotThrow(() => token.Dispose());

            Assert.That(_changedCount, Is.EqualTo(countAfterRegister + 1));
        }

        [Test]
        public void Register_MultipleWithDuplicateNames_PreservesOrderAndAllowsDuplicates()
        {
            using IDisposable a = LiveSessionRegistry.Register("alpha", _session);
            using IDisposable b = LiveSessionRegistry.Register("beta", _session);
            using IDisposable c = LiveSessionRegistry.Register("alpha", _session);

            IReadOnlyList<LiveSessionEntry> entries = LiveSessionRegistry.Entries;
            Assert.That(entries.Count, Is.EqualTo(3));
            Assert.That(entries[0].Name, Is.EqualTo("alpha"));
            Assert.That(entries[1].Name, Is.EqualTo("beta"));
            Assert.That(entries[2].Name, Is.EqualTo("alpha"));
        }

        [Test]
        public void Entries_IsSnapshot_NotAffectedByLaterRegistration()
        {
            using IDisposable a = LiveSessionRegistry.Register("first", _session);
            IReadOnlyList<LiveSessionEntry> snapshot = LiveSessionRegistry.Entries;

            using IDisposable b = LiveSessionRegistry.Register("second", _session);

            Assert.That(snapshot.Count, Is.EqualTo(1));
            Assert.That(LiveSessionRegistry.Entries.Count, Is.EqualTo(2));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void Register_NullEmptyOrWhitespaceName_ThrowsArgumentException(string name)
        {
            Assert.Throws<ArgumentException>(() => LiveSessionRegistry.Register(name, _session));
        }

        [Test]
        public void ExitingPlayMode_ClearsEntries()
        {
            using IDisposable token = LiveSessionRegistry.Register("main", _session);
            Assert.That(LiveSessionRegistry.Entries.Count, Is.EqualTo(1));
            int changesBefore = _changedCount;

            InvokeExitingPlayModeLifecycleCallback();

            Assert.That(
                LiveSessionRegistry.Entries,
                Is.Empty,
                "leaving play mode must drop every entry so stale entries cannot survive with domain reload disabled"
            );
            Assert.That(_changedCount, Is.EqualTo(changesBefore + 1));
        }

        private static void InvokeExitingPlayModeLifecycleCallback()
        {
            System.Reflection.MethodInfo[] methods = typeof(LiveSessionRegistry).GetMethods(
                System.Reflection.BindingFlags.Static
                    | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic
            );

            System.Reflection.MethodInfo callback = null;
            for (int i = 0; i < methods.Length; i++)
            {
                if (System.Attribute.IsDefined(methods[i], typeof(UnityEngine.OnExitingPlayModeAttribute)))
                {
                    callback = methods[i];
                    break;
                }
            }

            Assert.That(
                callback,
                Is.Not.Null,
                "LiveSessionRegistry must declare an [OnExitingPlayMode] cleanup callback."
            );
            callback.Invoke(null, null);
        }

        [Test]
        public void Register_NullSession_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => LiveSessionRegistry.Register("main", null));
        }

        [Test]
        public void Register_AssignsUniqueMonotonicIdsEvenForDuplicateNames()
        {
            using IDisposable a = LiveSessionRegistry.Register("dup", _session);
            using IDisposable b = LiveSessionRegistry.Register("dup", _session);

            IReadOnlyList<LiveSessionEntry> entries = LiveSessionRegistry.Entries;
            Assert.That(entries.Count, Is.EqualTo(2));
            Assert.That(entries[0].Id, Is.GreaterThan(0));
            Assert.That(entries[1].Id, Is.GreaterThan(entries[0].Id));
        }
    }
}
