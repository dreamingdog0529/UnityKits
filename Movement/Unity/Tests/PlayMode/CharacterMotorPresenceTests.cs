using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorPresenceTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<string> _closestPointWarnings = new List<string>();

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
        public IEnumerator Presence_DisableDetachesAndReenableReattaches()
        {
            var floor = new GameObject("Floor");
            _created.Add(floor);
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.AddComponent<BoxCollider>().size = new Vector3(20f, 1f, 20f);

            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            var capsule = motor.GetComponent<CapsuleCollider>();
            Assert.That(capsule, Is.Not.Null);
            Assert.That(capsule.enabled, Is.True);
            Assert.That(motor.IsGrounded, Is.True);

            motor.gameObject.SetActive(false);
            Assert.That(capsule.enabled, Is.False, "無効化で presence が外れること");

            motor.gameObject.SetActive(true);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(capsule.enabled, Is.True, "再有効化で presence が付き直すこと");
            Assert.That(motor.IsGrounded, Is.True);
        }

        [Test]
        public void Destroy_NeverEnabledMotor_DoesNotThrow()
        {
            var obj = new GameObject("NeverEnabledMotor");
            obj.SetActive(false);
            obj.AddComponent<CharacterMotor>();

            Assert.DoesNotThrow(() => UnityEngine.Object.DestroyImmediate(obj));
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
