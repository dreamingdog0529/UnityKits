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
                typeof(CrouchSettings),
                typeof(GroundInfo),
                typeof(GroundingSettings),
                typeof(JumpSettings),
                typeof(LandingInfo),
                typeof(LocomotionSettings),
                typeof(MotorContact),
                typeof(MotorSettings),
                typeof(MovementAbility),
                typeof(PlatformSettings),
                typeof(RootMotionDriver),
                typeof(SlopeLimitOverride),
                typeof(StepSettings),
            };

            var actual = typeof(CharacterMotor)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace != "Unity.Entities.CodeGeneratedRegistry")
                .OrderBy(t => t.FullName)
                .ToArray();
            var expectedSorted = expected.OrderBy(t => t.FullName).ToArray();

            Assert.That(actual, Is.EqualTo(expectedSorted));
        }
    }
}
