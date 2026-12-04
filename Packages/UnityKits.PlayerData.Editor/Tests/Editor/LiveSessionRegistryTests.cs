using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.PlayerData.Persistence;
using UnityKits.PlayerData.Sessions;
using UnityKits.PlayerData.Unity;

namespace UnityKits.PlayerData.Editor.Tests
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
            _session = new SampleEditorSession(new DirectorySaveBackend(_root, NullLogger<DirectorySaveBackend>.Instance));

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

            RaisePlayModeStateChanged(UnityEditor.PlayModeStateChange.ExitingPlayMode);

            Assert.That(LiveSessionRegistry.Entries, Is.Empty, "leaving play mode must drop every entry so stale entries cannot survive with domain reload disabled");
            Assert.That(_changedCount, Is.EqualTo(changesBefore + 1));
        }

        private static void RaisePlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            System.Reflection.MethodInfo hook = typeof(LiveSessionRegistry).GetMethod("HookPlayModeCleanup", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.That(hook, Is.Not.Null, "LiveSessionRegistry must hook play-mode cleanup at load time.");
            hook.Invoke(null, null);

            bool raised = false;
            foreach (Delegate handler in EnumeratePlayModeStateHandlers())
            {
                handler.DynamicInvoke(state);
                raised = true;
            }

            Assert.That(raised, Is.True, "LiveSessionRegistry must subscribe to EditorApplication.playModeStateChanged.");
        }

        private static List<Delegate> EnumeratePlayModeStateHandlers()
        {
            var handlers = new List<Delegate>();
            foreach (System.Reflection.FieldInfo field in typeof(UnityEditor.EditorApplication).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
            {
                object value;
                try
                {
                    value = field.GetValue(null);
                }
                catch
                {
                    continue;
                }

                CollectRegistryHandlersDeep(value, handlers, 0);
            }

            return handlers;
        }

        private static void CollectRegistryHandlersDeep(object value, List<Delegate> handlers, int depth)
        {
            if (value == null || depth > 8)
                return;

            if (value is Delegate candidate)
            {
                foreach (Delegate handler in candidate.GetInvocationList())
                {
                    string declaringName = handler.Method.DeclaringType?.FullName ?? string.Empty;
                    if (declaringName.Contains("LiveSessionRegistry"))
                        handlers.Add(handler);
                }

                return;
            }

            if (value is System.Collections.IEnumerable collection)
            {
                foreach (object item in collection)
                    CollectRegistryHandlersDeep(item, handlers, depth + 1);
                return;
            }

            if (value.GetType().FullName?.StartsWith("UnityEditor.") == true)
            {
                foreach (System.Reflection.FieldInfo inner in value.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                {
                    object innerValue;
                    try
                    {
                        innerValue = inner.GetValue(value);
                    }
                    catch
                    {
                        continue;
                    }

                    CollectRegistryHandlersDeep(innerValue, handlers, depth + 1);
                }
            }
        }

        [Test]
        public void Register_NullSession_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => LiveSessionRegistry.Register("main", null));
        }
    }
}
