using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Movement.Tests
{
    public sealed class MotorRuntimeStateTests
    {
        [Test]
        public void BeginStep_CapturesPreviousAndResetsPerStepFlags()
        {
            var state = new MotorRuntimeState();
            state.Initialize(Vector3.zero, 0f, 2f);
            state.IsGrounded = true;
            state.Ground = new GroundInfo(true, Vector3.zero, Vector3.up, null, 0f, true);
            state.SteppedUpThisStep = true;
            state.SnappedDownThisStep = true;
            state.PoseWarpedThisStep = true;

            state.BeginStep();

            Assert.That(state.WasGrounded, Is.True);
            Assert.That(state.PreviousGround, Is.EqualTo(state.Ground));
            Assert.That(state.SteppedUpThisStep, Is.False);
            Assert.That(state.SnappedDownThisStep, Is.False);
            Assert.That(state.PoseWarpedThisStep, Is.False);
        }

        [Test]
        public void GroundTransitionFlags_ReflectChangeFromPreviousStep()
        {
            var state = new MotorRuntimeState();
            state.Initialize(Vector3.zero, 0f, 2f);

            state.BeginStep();
            state.IsGrounded = true;
            Assert.That(state.HasBecomeGrounded, Is.True);
            Assert.That(state.HasBecomeUngrounded, Is.False);

            state.BeginStep();
            state.IsGrounded = false;
            Assert.That(state.HasBecomeGrounded, Is.False);
            Assert.That(state.HasBecomeUngrounded, Is.True);
        }

        [Test]
        public void Velocity_CombinesKinematicAndDynamic()
        {
            var state = new MotorRuntimeState
            {
                KinematicVelocity = new Vector3(3f, 0f, 4f),
                DynamicVelocity = new Vector3(1f, -5f, -2f),
            };

            Assert.That(state.Velocity, Is.EqualTo(new Vector3(4f, -5f, 2f)));
        }

        [Test]
        public void SyncGroundAfterTeleport_DoesNotTriggerHasBecomeGrounded()
        {
            var state = new MotorRuntimeState();
            state.Initialize(Vector3.zero, 0f, 2f);
            var ground = new GroundInfo(true, Vector3.zero, Vector3.up, null, 0f, true);

            state.SyncGroundAfterTeleport(ground, true);

            Assert.That(state.IsGrounded, Is.True);
            Assert.That(state.WasGrounded, Is.True);
            Assert.That(state.HasBecomeGrounded, Is.False);
        }
    }
}
