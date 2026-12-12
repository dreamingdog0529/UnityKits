using NUnit.Framework;
using Unity.Mathematics;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.Crowd;
using UnityKits.Pathfinding.Crowd.Avoidance;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class CrowdAvoidanceAndTierTests
    {
        [Test]
        public void SurfaceAvoidanceTierController_AutoSwitchesHysteresisBackoffAndLocksAfter3Oscillations()
        {
            var settings = new CrowdWorldSettings
            {
                SurfaceAutoSwitchAgentThreshold = 750,
                SurfaceAutoSwitchRecoveryAgentThreshold = 600,
                SurfaceAutoSwitchCpuThresholdMs = 0.95f,
                SurfaceAutoSwitchWindowFrames = 10,
                SurfaceAutoSwitchCooldownFrames = 30,
            }.Validate();

            var controller = new SurfaceAvoidanceTierController(settings);
            Assert.That(controller.ActiveTier, Is.EqualTo(CrowdSurfaceAvoidanceTier.Orca));

            // Exceeding 750 agents immediately downgrades to SoftRepulsion
            Assert.That(controller.EvaluateBeforeStep(750), Is.EqualTo(CrowdSurfaceAvoidanceTier.SoftRepulsion));
            Assert.That(controller.SwitchCount, Is.EqualTo(1));

            // Dropping to 650 (> 600 recovery threshold) must NOT recover even after cooldown
            for (var i = 0; i < 40; i++)
            {
                controller.RecordFrameAndEvaluate(650, 0.30);
            }

            Assert.That(controller.ActiveTier, Is.EqualTo(CrowdSurfaceAvoidanceTier.SoftRepulsion));

            // Dropping to 550 (<= 600) with low CPU recovers to Orca after cooldown completes
            controller.RecordFrameAndEvaluate(550, 0.30);
            Assert.That(controller.ActiveTier, Is.EqualTo(CrowdSurfaceAvoidanceTier.Orca));

            // Rapid re-triggers within 120 frames double cooldown (30 -> 60 -> 120) and lock on 3rd oscillation
            for (var osc = 1; osc <= 3; osc++)
            {
                controller.EvaluateBeforeStep(760);
                Assert.That(controller.ActiveTier, Is.EqualTo(CrowdSurfaceAvoidanceTier.SoftRepulsion));
                var waitFrames = osc == 1 ? 65 : (osc == 2 ? 125 : 200);
                for (var f = 0; f < waitFrames; f++)
                {
                    controller.RecordFrameAndEvaluate(500, 0.25);
                }
            }

            Assert.That(controller.IsLockedToSoftRepulsion, Is.True, "3rd rapid re-trigger must lock SoftRepulsion");
            Assert.That(controller.ActiveTier, Is.EqualTo(CrowdSurfaceAvoidanceTier.SoftRepulsion));
        }

        [Test]
        public void CrowdNavigationWorld_Ground4mOverpass_ZeroCrossLayerOrcaInterference()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));
            // Lower floor y=0 (air y=1), upper bridge y=5 (air y=6 -> 5m separation > 4m overpass spec)
            vol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(0, 5, 10), new int3(31, 5, 20), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var settings = new CrowdWorldSettings()
                .WithPhysicsFootholdRaycast(false)
                .WithVelocitySmoothing(0f)
                .WithStaticBoundaryConstraints(false);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            world.SetGoals(
                new[]
                {
                    CrowdGoalDescriptor.Create(1, new NavVec3(26.5f, 1.0f, 15.5f)).WithPriority(200),
                    CrowdGoalDescriptor.Create(2, new NavVec3(4.5f, 6.0f, 15.5f)).WithPriority(190),
                }
            );

            // Place lower agent and upper agent directly on top of each other (same XZ, 5m vertical gap), moving opposite
            var lower = world.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(12.5f, 1.0f, 15.5f)).WithGoalId(1)
            );
            var upper = world.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(14.5f, 6.0f, 15.5f)).WithGoalId(2)
            );

            for (var f = 0; f < 25; f++)
            {
                world.Step(1f / 30f);
            }

            Assert.That(world.TryGetAgentState(lower, out var lowState), Is.True);
            Assert.That(world.TryGetAgentState(upper, out var upState), Is.True);

            // Both agents must cross straight along X without any lateral Z deflection caused by the other layer
            Assert.That(
                math.abs(lowState.Position.Z - 15.5f),
                Is.LessThan(0.35f),
                "Lower agent deflected by upper layer"
            );
            Assert.That(
                math.abs(upState.Position.Z - 15.5f),
                Is.LessThan(0.35f),
                "Upper agent deflected by lower layer"
            );
            Assert.That(lowState.Position.X, Is.GreaterThan(15.0f));
            Assert.That(upState.Position.X, Is.LessThan(12.0f));
        }

        [Test]
        public void CrowdNavigationWorld_OptInLowAltitudeSurface_YieldsOneWayToGroundWithoutPerturbingGround()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 0, 1));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var settings = new CrowdWorldSettings()
                .WithLowAltitudeGroundSurfaceAvoidance(true)
                .WithPhysicsFootholdRaycast(false)
                .WithVelocitySmoothing(0f);
            using var world = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            world.SetGoals(
                new[]
                {
                    CrowdGoalDescriptor.Create(1, new NavVec3(26.5f, 1.0f, 15.5f)).WithPriority(200),
                    CrowdGoalDescriptor.Create(2, new NavVec3(4.5f, 1.05f, 15.5f)).WithPriority(190),
                }
            );

            var groundAgent = world.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(12.5f, 1.0f, 15.5f)).WithGoalId(1)
            );
            var surfaceAgent = world.AddAgent(
                CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), new NavVec3(15.0f, 1.05f, 15.5f))
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithAvoidance(enabled: true, lowAltitudeGroundAvoidance: true)
                    .WithGoalId(2)
            );

            var maxGroundLateralZ = 0f;
            var maxSurfaceLateralZ = 0f;
            for (var f = 0; f < 30; f++)
            {
                world.Step(1f / 30f);
                world.TryGetAgentState(groundAgent, out var gs);
                world.TryGetAgentState(surfaceAgent, out var ss);
                maxGroundLateralZ = math.max(maxGroundLateralZ, math.abs(gs.Position.Z - 15.5f));
                maxSurfaceLateralZ = math.max(maxSurfaceLateralZ, math.abs(ss.Position.Z - 15.5f));
            }

            // Ground does NOT see Surface in Ground 2D XZ hash -> Ground holds straight line while Surface yields laterally!
            Assert.That(maxGroundLateralZ, Is.LessThan(0.25f), "Ground must not be perturbed by Surface agents");
            Assert.That(
                maxSurfaceLateralZ,
                Is.GreaterThan(0.20f),
                "Opt-in low-altitude Surface must yield around Ground"
            );
        }

        [Test]
        public void LocalAvoidanceSimulation_WiresVelocitySmoothingAndStaticBoundaryConstraints()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(0, 0, 0));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            vol.SetStaticBox(new int3(10, 1, 0), new int3(10, 4, 15), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var withBounds = new AvoidanceSettings().WithStaticBoundaryConstraints(true).WithVelocitySmoothing(0.5f);
            var noBounds = new AvoidanceSettings().WithStaticBoundaryConstraints(false).WithVelocitySmoothing(0.5f);
            using var simOn = new LocalAvoidanceSimulation(withBounds);
            using var simOff = new LocalAvoidanceSimulation(noBounds);

            var desc = new AvoidanceAgentDescriptor(
                new NavVec3(9.4f, 1.0f, 8.0f),
                new NavVec3(3.0f, 0f, 0f),
                new NavVec3(4.0f, 0f, 0f),
                radius: 0.4f,
                height: 1.8f,
                maxSpeed: 4.0f
            );
            var hOn = simOn.AddAgent(desc);
            var hOff = simOff.AddAgent(desc);

            var ro = vol.AsReadOnly();
            simOn.Step(0.05f, in ro);
            simOff.Step(0.05f, in ro);

            Assert.That(simOn.TryGetSafeVelocity(hOn, out float3 vOn), Is.True);
            Assert.That(simOff.TryGetSafeVelocity(hOff, out float3 vOff), Is.True);

            Assert.That(
                vOn.x,
                Is.LessThan(vOff.x - 0.5f),
                "Static boundary constraint must clamp velocity into solid wall"
            );
            Assert.That(
                vOff.x,
                Is.GreaterThan(3.0f),
                "Disabling EnableStaticBoundaryConstraints must skip wall clamping"
            );
        }
    }
}
