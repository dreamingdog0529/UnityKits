using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Movement.Camera;

namespace UnityKits.Movement.Input.Tests
{
    public sealed class FollowCameraInputTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                Object.Destroy(obj);
            }

            _created.Clear();
        }

        private FollowCameraInput CreateInput(out FollowCamera followCamera)
        {
            var obj = new GameObject("CameraInput");
            _created.Add(obj);
            followCamera = obj.AddComponent<FollowCamera>();
            var input = obj.AddComponent<FollowCameraInput>();
            input.FollowCamera = followCamera;
            return input;
        }

        [Test]
        public void ApplyLook_RotatesAndClampsPitch()
        {
            var input = CreateInput(out var followCamera);
            var startYaw = followCamera.YawDegrees;

            for (var i = 0; i < 5; i++)
            {
                input.ApplyLook(new Vector2(10f, 1000f));
            }

            Assert.That(followCamera.YawDegrees, Is.GreaterThan(startYaw));
            Assert.That(followCamera.PitchDegrees, Is.EqualTo(FollowCameraMath.MaxPitchDegrees));
        }

        [Test]
        public void ApplyZoom_ClampsDistance()
        {
            var input = CreateInput(out var followCamera);

            input.ApplyZoom(1000f);
            Assert.That(followCamera.Distance, Is.EqualTo(FollowCameraMath.MinDistance));

            input.ApplyZoom(-1000f);
            Assert.That(followCamera.Distance, Is.EqualTo(FollowCameraMath.MaxDistance));
        }
    }
}
