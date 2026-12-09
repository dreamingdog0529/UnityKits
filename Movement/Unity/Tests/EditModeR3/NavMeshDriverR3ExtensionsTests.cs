using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace UnityKits.Movement.R3.Tests
{
    public sealed class NavMeshDriverR3ExtensionsTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                if (obj != null)
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }
            }

            _created.Clear();
        }

        private NavMeshDriver CreateDriver()
        {
            var obj = new GameObject("Driver");
            _created.Add(obj);
            return obj.AddComponent<NavMeshDriver>();
        }

        private static void InvokeSetNavigating(NavMeshDriver driver, bool value)
        {
            typeof(NavMeshDriver)
                .GetMethod("SetNavigating", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(driver, new object[] { value });
        }

        private static Delegate GetNavigatingChangedDelegate(NavMeshDriver driver)
        {
            return typeof(NavMeshDriver)
                    .GetField(nameof(NavMeshDriver.NavigatingChanged), BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(driver) as Delegate;
        }

        [Test]
        public void NullDriver_ThrowsArgumentNullException()
        {
            NavMeshDriver driver = null;
            Assert.Throws<ArgumentNullException>(() => driver.ObserveIsNavigating());
        }

        [Test]
        public void ObserveIsNavigating_ReplayCurrentBehavior()
        {
            var driver = CreateDriver();

            var replayed = new List<bool>();
            using (driver.ObserveIsNavigating(replayCurrent: true).Subscribe(v => replayed.Add(v)))
            {
                Assert.That(replayed, Is.EqualTo(new[] { false }));
            }

            var notReplayed = new List<bool>();
            using (driver.ObserveIsNavigating(replayCurrent: false).Subscribe(v => notReplayed.Add(v)))
            {
                Assert.That(notReplayed, Is.Empty);
            }
        }

        [Test]
        public void ObserveIsNavigating_ReceivesChangesStopsAfterDisposeAndDoubleDisposeIsSafe()
        {
            var driver = CreateDriver();
            var values = new List<bool>();
            var sub = driver.ObserveIsNavigating(replayCurrent: false).Subscribe(v => values.Add(v));

            InvokeSetNavigating(driver, true);
            InvokeSetNavigating(driver, false);
            Assert.That(values, Is.EqualTo(new[] { true, false }));

            sub.Dispose();
            Assert.DoesNotThrow(() => sub.Dispose());

            InvokeSetNavigating(driver, true);
            Assert.That(values, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void ObserveIsNavigating_DisposeAfterDriverDestroyed_UnsubscribesSafely()
        {
            var driver = CreateDriver();
            var sub = driver.ObserveIsNavigating(replayCurrent: false).Subscribe(_ => { });
            Assert.That(GetNavigatingChangedDelegate(driver), Is.Not.Null);

            UnityEngine.Object.DestroyImmediate(driver.gameObject);

            Assert.DoesNotThrow(() => sub.Dispose());
            Assert.That(GetNavigatingChangedDelegate(driver), Is.Null);
        }
    }
}
