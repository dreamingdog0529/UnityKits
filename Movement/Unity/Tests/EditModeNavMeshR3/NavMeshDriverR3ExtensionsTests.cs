using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace UnityKits.Movement.NavMesh.R3.Tests
{
    public sealed class NavMeshDriverR3ExtensionsTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }

            _created.Clear();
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
            var obj = new GameObject("Driver");
            _created.Add(obj);
            var driver = obj.AddComponent<NavMeshDriver>();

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
    }
}
