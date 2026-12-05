using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Movement.Physics;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorPresenceTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<string> _closestPointWarnings = new List<string>();

        private sealed class FlakyBackend : IMovementBackend
        {
            public bool FailAttach = true;
            public int AttachCount;
            public int DetachCount;

            public int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits) => 0;

            public int CastSphere(Vector3 center, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits) => 0;

            public int CastRay(Vector3 origin, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits) => 0;

            public int OverlapCapsule(Vector3 top, Vector3 bottom, float radius, MovementQueryFilter filter, Span<IMovementSurface> surfaces) => 0;

            public void AttachPresence(Vector3 position, Quaternion rotation, float radius, float height)
            {
                AttachCount++;
                if (FailAttach)
                {
                    throw new InvalidOperationException("Attach failed in test backend.");
                }
            }

            public void SyncPose(Vector3 position, Quaternion rotation, float height) { }

            public void DetachPresence() => DetachCount++;

            public void Dispose() { }
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLogMessageReceived;
            foreach (var obj in _created)
            {
                UnityEngine.Object.Destroy(obj);
            }

            _created.Clear();
            _closestPointWarnings.Clear();
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = position;
            return obj.AddComponent<CharacterMotor>();
        }

        [UnityTest]
        public IEnumerator AttachPresence_WhenBackendAttachThrows_DetachIsSkippedAndRetryAttaches()
        {
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return null;

            var backend = new FlakyBackend();
            Assert.Throws<InvalidOperationException>(() => motor.SetBackend(backend));
            Assert.That(backend.AttachCount, Is.EqualTo(1));
            Assert.That(backend.DetachCount, Is.EqualTo(0), "生成に失敗した presence へ DetachPresence を呼んではいけない");

            backend.FailAttach = false;
            motor.gameObject.SetActive(false);
            motor.gameObject.SetActive(true);

            Assert.That(backend.DetachCount, Is.EqualTo(0), "付いていない presence へ DetachPresence を呼んではいけない");
            Assert.That(backend.AttachCount, Is.EqualTo(2), "失敗した付着は次回の有効化でやり直されること");

            UnityEngine.Object.DestroyImmediate(motor.gameObject);
            Assert.That(backend.DetachCount, Is.EqualTo(1), "付いた presence は破棄時に外されること");
        }

        [UnityTest]
        public IEnumerator Step_PenetratingTerrain_DoesNotLogClosestPointWarning()
        {
            var terrainData = new TerrainData { size = new Vector3(20f, 1f, 20f) };
            terrainData.SetHeights(0, 0, new float[terrainData.heightmapResolution, terrainData.heightmapResolution]);
            var terrainObject = new GameObject("Terrain");
            _created.Add(terrainObject);
            terrainObject.transform.position = new Vector3(-10f, 0f, -10f);
            terrainObject.AddComponent<Terrain>().terrainData = terrainData;
            var terrainCollider = terrainObject.AddComponent<TerrainCollider>();
            terrainCollider.terrainData = terrainData;

            var motor = CreateMotor(new Vector3(0f, 0.9f, 0f));
            _closestPointWarnings.Clear();
            Application.logMessageReceived += OnLogMessageReceived;

            for (var i = 0; i < 10; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Application.logMessageReceived -= OnLogMessageReceived;
            Assert.That(motor.IsGrounded, Is.True, "地形へ接地してめり込み解消の経路を通ること");
            Assert.That(_closestPointWarnings, Is.Empty, "ClosestPoint 非対応コライダーへの ClosestPoint 呼び出し警告が出ないこと");
        }

        private void OnLogMessageReceived(string condition, string stackTrace, LogType type)
        {
            if (condition.Contains("Physics.ClosestPoint"))
            {
                _closestPointWarnings.Add(condition);
            }
        }
    }
}
