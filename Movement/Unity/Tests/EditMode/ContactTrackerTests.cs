using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Movement.Tests
{
    public sealed class ContactTrackerTests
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

        private MovementSurface CreateSurface(string name)
        {
            var obj = new GameObject(name);
            _created.Add(obj);
            return new MovementSurface(obj);
        }

        [Test]
        public void Update_EmitsEnterStayExitInOrder()
        {
            var tracker = new ContactTracker();
            var surface = CreateSurface("Wall");
            var hits = new List<MovementHit>();
            var events = new List<MotorContact>();

            hits.Add(new MovementHit(Vector3.right, Vector3.left, 0.1f, surface));
            tracker.Update(hits, c => events.Add(c));

            tracker.Update(hits, c => events.Add(c));

            hits.Clear();
            tracker.Update(hits, c => events.Add(c));

            Assert.That(events.Count, Is.EqualTo(3));
            Assert.That(events[0].Phase, Is.EqualTo(ContactPhase.Enter));
            Assert.That(events[0].GameObject, Is.SameAs(surface.GameObject));
            Assert.That(events[1].Phase, Is.EqualTo(ContactPhase.Stay));
            Assert.That(events[2].Phase, Is.EqualTo(ContactPhase.Exit));
        }

        [Test]
        public void Update_DeduplicatesSameGameObjectWithinStep()
        {
            var tracker = new ContactTracker();
            var surface = CreateSurface("Wall");
            var hits = new List<MovementHit>
            {
                new MovementHit(Vector3.right, Vector3.left, 0.1f, surface),
                new MovementHit(Vector3.right + Vector3.up, Vector3.left, 0.2f, surface),
            };
            var events = new List<MotorContact>();

            tracker.Update(hits, c => events.Add(c));

            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].Phase, Is.EqualTo(ContactPhase.Enter));
        }

        [Test]
        public void Clear_ResetsWithoutEmittingExit()
        {
            var tracker = new ContactTracker();
            var surface = CreateSurface("Wall");
            var hits = new List<MovementHit> { new MovementHit(Vector3.right, Vector3.left, 0.1f, surface) };
            var events = new List<MotorContact>();

            tracker.Update(hits, c => events.Add(c));
            tracker.Clear();

            hits.Clear();
            tracker.Update(hits, c => events.Add(c));

            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].Phase, Is.EqualTo(ContactPhase.Enter));
        }

        [Test]
        public void Update_CallbackExceptionDoesNotCorruptNextStep()
        {
            var tracker = new ContactTracker();
            var surface = CreateSurface("Wall");
            var hits = new List<MovementHit> { new MovementHit(Vector3.right, Vector3.left, 0.1f, surface) };

            Assert.Throws<InvalidOperationException>(() =>
                tracker.Update(hits, _ => throw new InvalidOperationException("boom"))
            );

            var events = new List<MotorContact>();
            tracker.Update(hits, c => events.Add(c));

            hits.Clear();
            tracker.Update(hits, c => events.Add(c));

            Assert.That(events.Count, Is.EqualTo(2));
            Assert.That(events[0].Phase, Is.EqualTo(ContactPhase.Stay));
            Assert.That(events[0].GameObject, Is.SameAs(surface.GameObject));
            Assert.That(events[1].Phase, Is.EqualTo(ContactPhase.Exit));
            Assert.That(events[1].GameObject, Is.SameAs(surface.GameObject));
        }

        [Test]
        public void Update_DestroyedGameObjectEmitsExitWithNullGameObject()
        {
            var tracker = new ContactTracker();
            var surface = CreateSurface("Wall");
            var hits = new List<MovementHit> { new MovementHit(Vector3.right, Vector3.left, 0.1f, surface) };
            var events = new List<MotorContact>();

            tracker.Update(hits, c => events.Add(c));

            UnityEngine.Object.DestroyImmediate(surface.GameObject);
            hits.Clear();
            tracker.Update(hits, c => events.Add(c));

            Assert.That(events.Count, Is.EqualTo(2));
            Assert.That(events[0].Phase, Is.EqualTo(ContactPhase.Enter));
            Assert.That(events[1].Phase, Is.EqualTo(ContactPhase.Exit));
            Assert.That(ReferenceEquals(events[1].GameObject, null), Is.True);
        }
    }
}
