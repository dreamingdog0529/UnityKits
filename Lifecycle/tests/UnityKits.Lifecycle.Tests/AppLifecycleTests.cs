using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.Lifecycle.Tests
{
    [TestFixture]
    public sealed class AppLifecycleTests
    {
        private static readonly bool[] _expectedPauseCycle = [true, false, true];
        private static readonly bool[] _expectedFocusCycle = [false, true];

        [Test]
        public void Defaults_AreNotPaused_Focused_NotQuitting()
        {
            var lifecycle = new AppLifecycle();

            Assert.That(lifecycle.IsPaused, Is.False);
            Assert.That(lifecycle.IsFocused, Is.True);
            Assert.That(lifecycle.IsQuitting, Is.False);
        }

        [Test]
        public void Constructor_OverridesInitialState()
        {
            var lifecycle = new AppLifecycle(initialPaused: true, initialFocused: false);

            Assert.That(lifecycle.IsPaused, Is.True);
            Assert.That(lifecycle.IsFocused, Is.False);
            Assert.That(lifecycle.IsQuitting, Is.False);
        }

        [Test]
        public void SetPaused_UpdatesStateAndNotifiesEachChange()
        {
            var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            lifecycle.IsPausedChanged += received.Add;

            lifecycle.SetPaused(true);
            lifecycle.SetPaused(false);
            lifecycle.SetPaused(true);

            Assert.That(lifecycle.IsPaused, Is.True);
            Assert.That(received, Is.EqualTo(_expectedPauseCycle));
        }

        [Test]
        public void SetPaused_SameValue_DoesNotNotify()
        {
            var lifecycle = new AppLifecycle(initialPaused: true);
            var count = 0;
            lifecycle.IsPausedChanged += _ => count++;

            lifecycle.SetPaused(true);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void SetFocused_UpdatesStateAndNotifiesEachChange()
        {
            var lifecycle = new AppLifecycle();
            var received = new List<bool>();
            lifecycle.IsFocusedChanged += received.Add;

            lifecycle.SetFocused(false);
            lifecycle.SetFocused(true);

            Assert.That(lifecycle.IsFocused, Is.True);
            Assert.That(received, Is.EqualTo(_expectedFocusCycle));
        }

        [Test]
        public void SetFocused_SameValue_DoesNotNotify()
        {
            var lifecycle = new AppLifecycle();
            var count = 0;
            lifecycle.IsFocusedChanged += _ => count++;

            lifecycle.SetFocused(true);

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void NotifyQuitting_SetsIsQuittingAndNotifiesOnlyOnce()
        {
            var lifecycle = new AppLifecycle();
            var count = 0;
            lifecycle.Quitting += () => count++;

            lifecycle.NotifyQuitting();
            lifecycle.NotifyQuitting();

            Assert.That(lifecycle.IsQuitting, Is.True);
            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void UnsubscribedHandler_IsNotNotified()
        {
            var lifecycle = new AppLifecycle();
            var count = 0;
            Action<bool> handler = _ => count++;
            lifecycle.IsPausedChanged += handler;
            lifecycle.IsPausedChanged -= handler;

            lifecycle.SetPaused(true);

            Assert.That(count, Is.EqualTo(0));
        }
    }
}
