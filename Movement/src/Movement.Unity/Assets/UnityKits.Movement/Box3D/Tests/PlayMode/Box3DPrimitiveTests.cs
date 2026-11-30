using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Box3D.Tests
{
    // 問い合わせの基本操作の検証。鏡のある箱に対して PhysX 側と同じ
    // 座標・法線・面が返ることを確かめる。
    public sealed class Box3DPrimitiveTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                Object.DestroyImmediate(obj);
            }

            _created.Clear();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            Box3DScene.DestroyWorld();
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            var motor = Box3DScene.CreateMotor(position);
            _created.Add(motor.gameObject);
            return motor;
        }

        private GameObject CreateBox(Vector3 position, Vector3 size)
        {
            var box = Box3DScene.CreateMirroredBox(position, size);
            _created.Add(box);
            return box;
        }

        [UnityTest]
        public IEnumerator CastCapsule_DownOntoBox_ReportsHit()
        {
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            CreateBox(new Vector3(0f, 0f, 0f), new Vector3(10f, 1f, 10f));
            yield return Box3DScene.WaitSteps(2);

            var hits = new MotorHit[8];
            var count = motor.Backend.CastCapsule(
                new Vector3(0f, 3.5f, 0f),
                new Vector3(0f, 2.5f, 0f),
                0.5f,
                Vector3.down,
                5f,
                motor.Settings,
                hits
            );

            Assert.That(count, Is.EqualTo(1));
            Assert.That(hits[0].Point.y, Is.EqualTo(0.5f).Within(0.02f));
            Assert.That(hits[0].Normal.y, Is.GreaterThan(0.99f));
            Assert.That(hits[0].Distance, Is.EqualTo(1.5f).Within(0.02f));
        }

        [UnityTest]
        public IEnumerator CastRay_DownOntoBox_ReportsHit()
        {
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            CreateBox(new Vector3(0f, 0f, 0f), new Vector3(10f, 1f, 10f));
            yield return Box3DScene.WaitSteps(2);

            var hits = new MotorHit[8];
            var count = motor.Backend.CastRay(
                new Vector3(0f, 3f, 0f),
                Vector3.down,
                5f,
                motor.Settings,
                hits
            );

            Assert.That(count, Is.EqualTo(1));
            Assert.That(hits[0].Point.y, Is.EqualTo(0.5f).Within(0.02f));
            Assert.That(hits[0].Normal.y, Is.GreaterThan(0.99f));
        }

        [UnityTest]
        public IEnumerator OverlapCapsule_OnBox_ReportsSurface()
        {
            var motor = CreateMotor(new Vector3(0f, 1.2f, 0f));
            var box = CreateBox(new Vector3(0f, 0f, 0f), new Vector3(10f, 1f, 10f));
            yield return Box3DScene.WaitSteps(2);

            var surfaces = new IMotorSurface[8];
            var count = motor.Backend.OverlapCapsule(
                new Vector3(0f, 1.7f, 0f),
                new Vector3(0f, 0.7f, 0f),
                0.5f,
                motor.Settings,
                surfaces
            );

            Assert.That(count, Is.EqualTo(1));
            Assert.That(surfaces[0].Collider, Is.SameAs(box.GetComponent<BoxCollider>()));
        }

        [UnityTest]
        public IEnumerator Primitives_SkipOwnPresenceAndIgnored()
        {
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            yield return Box3DScene.WaitSteps(2);

            var surfaces = new IMotorSurface[8];
            var overlapCount = motor.Backend.OverlapCapsule(
                new Vector3(0f, 3.5f, 0f),
                new Vector3(0f, 2.5f, 0f),
                0.5f,
                motor.Settings,
                surfaces
            );
            Assert.That(overlapCount, Is.EqualTo(0));

            var box = CreateBox(new Vector3(0f, 0f, 0f), new Vector3(10f, 1f, 10f));
            yield return Box3DScene.WaitSteps(2);
            motor.IgnoreCollision(box.GetComponent<BoxCollider>());

            var hits = new MotorHit[8];
            var castCount = motor.Backend.CastCapsule(
                new Vector3(0f, 3.5f, 0f),
                new Vector3(0f, 2.5f, 0f),
                0.5f,
                Vector3.down,
                5f,
                motor.Settings,
                hits
            );
            Assert.That(castCount, Is.EqualTo(0));
        }
    }
}
