using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityKits.Movement.Core;

namespace UnityKits.Movement.Tests
{
    public sealed class CoreKernelTests
    {
        [Test]
        public void MotorShapeMeta_CapsuleSphereBox_ComputesExpectedProperties()
        {
            var capsule = MotorShapeMeta.CreateCapsule(0.5f, 2.0f, 1.25f);
            Assert.That(capsule.Type, Is.EqualTo(MotorShapeType.Capsule));
            Assert.That(capsule.CanCrouch, Is.True);
            Assert.That(capsule.CharacterWidth, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(capsule.StandingFeetOffsetY, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(capsule.CrouchingFeetOffsetY, Is.EqualTo(0.625f).Within(1e-4f));

            var sphere = MotorShapeMeta.CreateSphere(0.5f);
            Assert.That(sphere.Type, Is.EqualTo(MotorShapeType.Sphere));
            Assert.That(sphere.CanCrouch, Is.False);
            Assert.That(sphere.CharacterWidth, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(sphere.StandingFeetOffsetY, Is.EqualTo(0.5f).Within(1e-4f));

            var box = MotorShapeMeta.CreateBox(new float3(0.8f, 1.8f, 1.0f), 1.1f, 0.01f);
            Assert.That(box.Type, Is.EqualTo(MotorShapeType.Box));
            Assert.That(box.CanCrouch, Is.True);
            Assert.That(box.CharacterWidth, Is.EqualTo(1.0f).Within(1e-4f));
            Assert.That(box.BevelRadius, Is.EqualTo(0.01f).Within(1e-4f));
        }

        [Test]
        public void MotorSettingsBlob_CreateBlob_PreservesDefaults()
        {
            var data = MotorSettingsBlob.CreateDefault();
            using var blob = MotorSettingsBlob.CreateBlob(in data, Allocator.Temp);
            Assert.That(blob.IsCreated, Is.True);
            Assert.That(blob.Value.Locomotion.MaxSpeed, Is.EqualTo(5f).Within(1e-4f));
            Assert.That(blob.Value.Step.MaxStepHeight, Is.EqualTo(0.45f).Within(1e-4f));
            Assert.That(blob.Value.SlopeLimitDegrees, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(blob.Value.SlopeLimitCos, Is.EqualTo(math.cos(math.radians(50f))).Within(1e-4f));
        }

        [Test]
        public void MotorJumpState_MultiJumpAndBuffer_BehavesDeterministically()
        {
            var settings = MotorSettingsBlob.CreateDefault().Jump;
            settings.BufferTime = 0.15f;
            var jump = default(MotorJumpState);
            jump.Reset(settings.MaxJumps);
            jump.OnGroundedChanged(true, in settings);
            Assert.That(jump.Remaining, Is.EqualTo(2));

            Assert.That(jump.PressJump(in settings), Is.True);
            Assert.That(jump.TryTakeJumpImpulse(in settings, out var impulse), Is.True);
            Assert.That(impulse, Is.EqualTo(settings.Impulse).Within(1e-4f));
            Assert.That(jump.Remaining, Is.EqualTo(1));

            jump.OnGroundedChanged(false, in settings);
            Assert.That(jump.PressJump(in settings), Is.True);
            Assert.That(jump.TryTakeJumpImpulse(in settings, out _), Is.True);
            Assert.That(jump.Remaining, Is.EqualTo(0));

            // Buffered jump while airborne triggers upon landing
            Assert.That(jump.PressJump(in settings), Is.False);
            jump.TickAfterStep(0.05f, false, in settings);
            jump.OnGroundedChanged(true, in settings);
            jump.TickAfterStep(0.02f, true, in settings);
            Assert.That(jump.TryTakeJumpImpulse(in settings, out var bufferedImpulse), Is.True);
            Assert.That(bufferedImpulse, Is.EqualTo(settings.Impulse).Within(1e-4f));
        }
    }
}
