using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorPresenceTests
    {
        private DotsPhysicsTestWorld _world;
        private readonly List<string> _closestPointWarnings = new List<string>();
        private readonly List<TerrainData> _createdTerrainData = new List<TerrainData>();

        [SetUp]
        public void SetUp()
        {
            _world = new DotsPhysicsTestWorld();
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLogMessageReceived;
            _world?.Dispose();
            _world = null;
            for (var i = 0; i < _createdTerrainData.Count; i++)
            {
                if (_createdTerrainData[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_createdTerrainData[i]);
                }
            }

            _createdTerrainData.Clear();
            _closestPointWarnings.Clear();
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            return _world.CreateMotor(position);
        }

        [UnityTest]
        public IEnumerator Presence_DisableDetachesAndReenableReattaches()
        {
            _world.CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f), name: "Floor");

            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            Assert.That(motor.HasPresence, Is.True);
            Assert.That(motor.IsGrounded, Is.True);

            motor.gameObject.SetActive(false);
            Assert.That(motor.HasPresence, Is.False, "無効化で presence が外れること");

            motor.gameObject.SetActive(true);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.HasPresence, Is.True, "再有効化で presence が付き直すこと");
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
            _createdTerrainData.Add(terrainData);
            terrainData.SetHeights(0, 0, new float[terrainData.heightmapResolution, terrainData.heightmapResolution]);
            _world.CreateTerrain(new Vector3(-10f, 0f, -10f), terrainData);

            var motor = CreateMotor(new Vector3(0f, 0.9f, 0f));
            _closestPointWarnings.Clear();
            Application.logMessageReceived += OnLogMessageReceived;

            for (var i = 0; i < 10; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Application.logMessageReceived -= OnLogMessageReceived;
            Assert.That(motor.IsGrounded, Is.True, "地形へ接地してめり込み解消の経路を通ること");
            Assert.That(
                _closestPointWarnings,
                Is.Empty,
                "ClosestPoint 非対応コライダーへの ClosestPoint 呼び出し警告が出ないこと"
            );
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
