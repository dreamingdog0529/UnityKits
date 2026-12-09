using System.Linq;
using NUnit.Framework;

namespace UnityKits.Movement.Tests
{
    public sealed class PublicApiSurfaceTests
    {
        [Test]
        public void ExportedTypes_MatchExpectedSurface()
        {
            var expected = new[]
            {
                typeof(AbilityContext),
                typeof(CharacterMotor),
                typeof(ContactPhase),
                typeof(CrouchBlob),
                typeof(CrouchSettings),
                typeof(GroundInfo),
                typeof(GroundingBlob),
                typeof(GroundingSettings),
                typeof(JumpBlob),
                typeof(JumpSettings),
                typeof(LandingInfo),
                typeof(LocomotionBlob),
                typeof(LocomotionSettings),
                typeof(MotorAuthoring),
                typeof(MotorAuthoringBaker),
                typeof(MotorColliderCache),
                typeof(MotorColliderSet),
                typeof(MotorConfig),
                typeof(MotorContact),
                typeof(MotorCrouchState),
                typeof(MotorEntityFactory),
                typeof(MotorEventFlags),
                typeof(MotorExternalForce),
                typeof(MotorGameplayState),
                typeof(MotorIgnoredEntity),
                typeof(MotorInput),
                typeof(MotorInputDriver),
                typeof(MotorJumpState),
                typeof(MotorMathBurst),
                typeof(MotorPendingMotion),
                typeof(MotorRootMotion),
                typeof(MotorSettings),
                typeof(MotorSettingsBlob),
                typeof(MotorShapeMeta),
                typeof(MotorShapeType),
                typeof(MovementAbility),
                typeof(MovementCharacterPhysicsUpdateSystem),
                typeof(MovementFixedStepSync),
                typeof(MovementGameObjectRef),
                typeof(MovementPrepareAndCrouchSystem),
                typeof(MovementSystemGroup),
                typeof(NavMeshDriver),
                typeof(PlatformBlob),
                typeof(PlatformSettings),
                typeof(RootMotionDriver),
                typeof(SlopeLimitOverride),
                typeof(SlopeLimitOverrideData),
                typeof(StepBlob),
                typeof(StepSettings),
                typeof(UnityKitsCharacterProcessor),
                typeof(UnityKitsCharacterUpdateContext),
            };

            var actual = typeof(CharacterMotor)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace != "Unity.Entities.CodeGeneratedRegistry" && !t.Name.StartsWith("__codegen_"))
                .OrderBy(t => t.FullName)
                .ToArray();
            var expectedSorted = expected.OrderBy(t => t.FullName).ToArray();

            Assert.That(actual, Is.EqualTo(expectedSorted));
        }
    }
}
