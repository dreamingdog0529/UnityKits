using NUnit.Framework;
using Unity.Mathematics;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class LocalAvoidanceTests
    {
        [Test]
        public void TwoAgentsHeadOn_PassWithoutCollisionOrDeadlock()
        {
            using var sim = new LocalAvoidanceSimulation();
            var posA = new float3(-4f, 0f, 0f);
            var posB = new float3(4f, 0f, 0f);
            var goalA = new float3(4f, 0f, 0f);
            var goalB = new float3(-4f, 0f, 0f);
            const float radius = 0.45f;
            const float maxSpeed = 3.0f;

            var handleA = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    posA.ToNavVec3(),
                    NavVec3.Zero,
                    new NavVec3(maxSpeed, 0f, 0f),
                    radius,
                    1.8f,
                    maxSpeed
                )
            );
            var handleB = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    posB.ToNavVec3(),
                    NavVec3.Zero,
                    new NavVec3(-maxSpeed, 0f, 0f),
                    radius,
                    1.8f,
                    maxSpeed
                )
            );

            var velA = float3.zero;
            var velB = float3.zero;
            const float dt = 0.05f;
            var minDist = float.MaxValue;

            for (var step = 0; step < 120; step++)
            {
                var prefA = math.normalizesafe(goalA - posA) * math.min(maxSpeed, math.distance(goalA, posA) / dt);
                var prefB = math.normalizesafe(goalB - posB) * math.min(maxSpeed, math.distance(goalB, posB) / dt);
                sim.UpdateAgentState(handleA, posA, velA, prefA);
                sim.UpdateAgentState(handleB, posB, velB, prefB);
                sim.Step(dt);

                sim.TryGetSafeVelocity(handleA, out velA);
                sim.TryGetSafeVelocity(handleB, out velB);
                posA += velA * dt;
                posB += velB * dt;

                var d = math.distance(posA, posB);
                if (d < minDist)
                {
                    minDist = d;
                }
            }

            Assert.That(minDist, Is.GreaterThanOrEqualTo(radius * 2f - 0.1f), "Agents should not penetrate each other");
            Assert.That(math.distance(posA, goalA), Is.LessThan(0.5f), "Agent A should reach goal");
            Assert.That(math.distance(posB, goalB), Is.LessThan(0.5f), "Agent B should reach goal");
        }

        [Test]
        public void AntipodalCircle_32Agents_AllReachGoalsWithoutCollision()
        {
            const int count = 32;
            const float circleRadius = 12f;
            const float agentRadius = 0.35f;
            const float dt = 0.025f;

            using var sim = new LocalAvoidanceSimulation();
            var handles = new AvoidanceAgentHandle[count];
            var positions = new float3[count];
            var velocities = new float3[count];
            var goals = new float3[count];
            var speeds = new float[count];

            for (var i = 0; i < count; i++)
            {
                var angle = (i / (float)count) * math.PI * 2f;
                var rOffset = (i & 1) == 0 ? 0f : 0.6f;
                positions[i] = new float3(
                    math.cos(angle) * (circleRadius + rOffset),
                    0f,
                    math.sin(angle) * (circleRadius + rOffset)
                );
                goals[i] = -positions[i];
                speeds[i] = (i & 1) == 0 ? 3.8f : 3.2f;
                handles[i] = sim.AddAgent(
                    new AvoidanceAgentDescriptor(
                        (positions[i]).ToNavVec3(),
                        (float3.zero).ToNavVec3(),
                        (float3.zero).ToNavVec3(),
                        agentRadius,
                        1.8f,
                        speeds[i],
                        timeHorizon: 2.0f,
                        neighborDistance: 5.0f,
                        maxNeighbors: 20
                    )
                );
            }

            var severePenetrations = 0;
            for (var step = 0; step < 720; step++)
            {
                for (var i = 0; i < count; i++)
                {
                    var toGoal = goals[i] - positions[i];
                    var dist = math.length(toGoal);
                    var pref = dist > 0.05f ? (toGoal / dist) * math.min(speeds[i], dist / dt) : float3.zero;
                    sim.UpdateAgentState(handles[i], positions[i], velocities[i], pref);
                }

                sim.Step(dt);

                for (var i = 0; i < count; i++)
                {
                    sim.TryGetSafeVelocity(handles[i], out velocities[i]);
                    positions[i] += velocities[i] * dt;
                }

                for (var i = 0; i < count; i++)
                {
                    for (var j = i + 1; j < count; j++)
                    {
                        if (math.distance(positions[i], positions[j]) < agentRadius * 1.5f)
                        {
                            severePenetrations++;
                        }
                    }
                }
            }

            Assert.That(severePenetrations, Is.EqualTo(0), "No severe overlaps during 32-agent antipodal crossing");
            for (var i = 0; i < count; i++)
            {
                Assert.That(
                    math.distance(positions[i], goals[i]),
                    Is.LessThan(0.8f),
                    $"Agent {i} did not reach antipodal goal"
                );
            }
        }

        [Test]
        public void PriorityDifference_HigherPriorityHoldsLine_LowerYields()
        {
            using var sim = new LocalAvoidanceSimulation();
            var posHigh = new float3(-3f, 0f, 0f);
            var posLow = new float3(3f, 0f, 0f);
            const float maxSpeed = 3.0f;
            const float dt = 0.05f;

            // Priority 0 (highest) vs Priority 90 (low)
            var highHandle = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    posHigh.ToNavVec3(),
                    new NavVec3(maxSpeed, 0f, 0f),
                    new NavVec3(maxSpeed, 0f, 0f),
                    0.5f,
                    1.8f,
                    maxSpeed,
                    priority: 0
                )
            );
            var lowHandle = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    posLow.ToNavVec3(),
                    new NavVec3(-maxSpeed, 0f, 0f),
                    new NavVec3(-maxSpeed, 0f, 0f),
                    0.5f,
                    1.8f,
                    maxSpeed,
                    priority: 90
                )
            );

            var velHigh = new float3(maxSpeed, 0f, 0f);
            var velLow = new float3(-maxSpeed, 0f, 0f);
            var maxLatHigh = 0f;
            var maxLatLow = 0f;

            for (var step = 0; step < 50; step++)
            {
                sim.UpdateAgentState(highHandle, posHigh, velHigh, new float3(maxSpeed, 0f, 0f));
                sim.UpdateAgentState(lowHandle, posLow, velLow, new float3(-maxSpeed, 0f, 0f));
                sim.Step(dt);

                sim.TryGetSafeVelocity(highHandle, out velHigh);
                sim.TryGetSafeVelocity(lowHandle, out velLow);
                posHigh += velHigh * dt;
                posLow += velLow * dt;

                maxLatHigh = math.max(maxLatHigh, math.abs(posHigh.z));
                maxLatLow = math.max(maxLatLow, math.abs(posLow.z));
            }

            Assert.That(
                maxLatLow,
                Is.GreaterThan(maxLatHigh + 0.3f),
                "Lower-priority agent should yield significantly more than higher-priority agent"
            );
        }

        [Test]
        public void SurfaceAgentsOnWall_AndAirAgentsIn3D_AvoidProperly()
        {
            // 1. Surface agents on a vertical wall (normal = -X, moving along +/- Y)
            using (var sim = new LocalAvoidanceSimulation())
            {
                var wallNormal = new float3(-1f, 0f, 0f);
                var posA = new float3(0f, -3f, 0f);
                var posB = new float3(0f, 3f, 0f);
                var goalA = new float3(0f, 3f, 0f);
                var goalB = new float3(0f, -3f, 0f);
                const float maxSpeed = 2.5f;
                const float dt = 0.05f;

                var hA = sim.AddAgent(
                    new AvoidanceAgentDescriptor(
                        (posA).ToNavVec3(),
                        (float3.zero).ToNavVec3(),
                        (float3.zero).ToNavVec3(),
                        0.4f,
                        0.5f,
                        maxSpeed,
                        mode: LocomotionMode.Surface,
                        surfaceNormal: wallNormal.ToNavVec3()
                    )
                );
                var hB = sim.AddAgent(
                    new AvoidanceAgentDescriptor(
                        (posB).ToNavVec3(),
                        (float3.zero).ToNavVec3(),
                        (float3.zero).ToNavVec3(),
                        0.4f,
                        0.5f,
                        maxSpeed,
                        mode: LocomotionMode.Surface,
                        surfaceNormal: wallNormal.ToNavVec3()
                    )
                );
                var vA = float3.zero;
                var vB = float3.zero;
                var minDist = float.MaxValue;

                for (var step = 0; step < 100; step++)
                {
                    sim.UpdateAgentState(hA, posA, vA, math.normalizesafe(goalA - posA) * maxSpeed, wallNormal);
                    sim.UpdateAgentState(hB, posB, vB, math.normalizesafe(goalB - posB) * maxSpeed, wallNormal);
                    sim.Step(dt);
                    sim.TryGetSafeVelocity(hA, out vA);
                    sim.TryGetSafeVelocity(hB, out vB);
                    posA += vA * dt;
                    posB += vB * dt;
                    minDist = math.min(minDist, math.distance(posA, posB));
                }

                // Stay on wall plane (x ~ 0) and avoid along Z
                Assert.That(math.abs(posA.x), Is.LessThan(0.05f));
                Assert.That(math.abs(posB.x), Is.LessThan(0.05f));
                Assert.That(minDist, Is.GreaterThanOrEqualTo(0.65f));
            }

            // 2. Air agents in 3D space
            using (var sim = new LocalAvoidanceSimulation())
            {
                var posA = new float3(-3f, 2f, 0f);
                var posB = new float3(3f, 2f, 0f);
                var goalA = new float3(3f, 2f, 0f);
                var goalB = new float3(-3f, 2f, 0f);
                const float maxSpeed = 3.0f;
                const float dt = 0.05f;

                var hA = sim.AddAgent(
                    new AvoidanceAgentDescriptor(
                        (posA).ToNavVec3(),
                        (float3.zero).ToNavVec3(),
                        (float3.zero).ToNavVec3(),
                        0.45f,
                        0.5f,
                        maxSpeed,
                        mode: LocomotionMode.Air
                    )
                );
                var hB = sim.AddAgent(
                    new AvoidanceAgentDescriptor(
                        (posB).ToNavVec3(),
                        (float3.zero).ToNavVec3(),
                        (float3.zero).ToNavVec3(),
                        0.45f,
                        0.5f,
                        maxSpeed,
                        mode: LocomotionMode.Air
                    )
                );
                var vA = float3.zero;
                var vB = float3.zero;
                var minDist = float.MaxValue;

                for (var step = 0; step < 100; step++)
                {
                    sim.UpdateAgentState(hA, posA, vA, math.normalizesafe(goalA - posA) * maxSpeed);
                    sim.UpdateAgentState(hB, posB, vB, math.normalizesafe(goalB - posB) * maxSpeed);
                    sim.Step(dt);
                    sim.TryGetSafeVelocity(hA, out vA);
                    sim.TryGetSafeVelocity(hB, out vB);
                    posA += vA * dt;
                    posB += vB * dt;
                    minDist = math.min(minDist, math.distance(posA, posB));
                }

                Assert.That(minDist, Is.GreaterThanOrEqualTo(0.75f));
                Assert.That(math.distance(posA, goalA), Is.LessThan(0.8f));
                Assert.That(math.distance(posB, goalB), Is.LessThan(0.8f));
            }
        }

        [Test]
        public void DeterministicExecution_IdenticalInputsProduceBitIdenticalVelocities()
        {
            var run1 = RunDeterministicSample();
            var run2 = RunDeterministicSample();

            Assert.That(run1.Length, Is.EqualTo(run2.Length));
            for (var i = 0; i < run1.Length; i++)
            {
                Assert.That(run1[i], Is.EqualTo(run2[i]));
            }
        }

        [Test]
        public void StaticBoundary_WallConstraintPreventsPushingIntoSolidWall()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, int3.zero, new int3(0, 0, 0));
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            // Solid wall at z=5 for x in [0..15]
            volume.SetStaticBox(new int3(0, 1, 5), new int3(15, 3, 5), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            using var world = new PathfindingWorld(volume);
            var ro = volume.AsReadOnly();
            // Place agent right next to the wall at z=6 (wall face is at z = 6 * 0.5 = 3.0m), trying to push into -Z
            var pos = ro.VoxelCenterToWorld(new int3(7, 1, 6));
            var h = world.Avoidance.AddAgent(
                new AvoidanceAgentDescriptor(
                    pos.ToNavVec3(),
                    new NavVec3(0f, 0f, -2f),
                    new NavVec3(0f, 0f, -3f),
                    radius: 0.25f,
                    height: 1.5f,
                    maxSpeed: 3f
                )
            );

            world.StepAvoidance(0.05f);
            Assert.That(world.Avoidance.TryGetSafeVelocity(h, out var safeVel), Is.True);
            // Safe velocity must clamp negative Z velocity so the agent doesn't penetrate the wall
            Assert.That(safeVel.z, Is.GreaterThan(-0.5f));
        }

        [Test]
        public void DistanceLodTiers_SwitchQualitiesAndPreventOverlap()
        {
            var settings = new AvoidanceSettings
            {
                LodTimeSliceDistance = 10f,
                LodSeparationDistance = 20f,
                TimeSliceIntervalFrames = 3,
            };
            using var sim = new LocalAvoidanceSimulation(settings);
            sim.FocusPosition = float3.zero;

            // Far agents (at x=50, beyond LodSeparationDistance -> SeparationOnly tier) overlapping slightly
            var hA = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    new NavVec3(50f, 0f, 0f),
                    NavVec3.Zero,
                    NavVec3.Zero,
                    radius: 0.5f,
                    height: 1.8f,
                    maxSpeed: 3f
                )
            );
            var hB = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    new NavVec3(50.5f, 0f, 0f),
                    NavVec3.Zero,
                    NavVec3.Zero,
                    radius: 0.5f,
                    height: 1.8f,
                    maxSpeed: 3f
                )
            );

            sim.Step(0.05f);
            Assert.That(sim.TryGetSafeVelocity(hA, out var vA), Is.True);
            Assert.That(sim.TryGetSafeVelocity(hB, out var vB), Is.True);
            // Should push apart along -X and +X respectively
            Assert.That(vA.x, Is.LessThan(-0.1f));
            Assert.That(vB.x, Is.GreaterThan(0.1f));
        }

        [Test]
        public void Step_WithNaNAndNegativeDeltaTime_IsSafeAndPreservesValidState()
        {
            using var sim = new LocalAvoidanceSimulation();
            var hA = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    new NavVec3(-2f, 0f, 0f),
                    new NavVec3(2f, 0f, 0f),
                    new NavVec3(2f, 0f, 0f),
                    0.45f,
                    1.8f,
                    3f
                )
            );
            var hB = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    new NavVec3(2f, 0f, 0f),
                    new NavVec3(-2f, 0f, 0f),
                    new NavVec3(-2f, 0f, 0f),
                    0.45f,
                    1.8f,
                    3f
                )
            );

            Assert.DoesNotThrow(() => sim.Step(float.NaN));
            Assert.DoesNotThrow(() => sim.Step(-1f));
            Assert.DoesNotThrow(() => sim.Step(0f));
            Assert.DoesNotThrow(() => sim.Step(float.PositiveInfinity));

            Assert.That(sim.TryGetSafeVelocity(hA, out var vA), Is.True);
            Assert.That(sim.TryGetSafeVelocity(hB, out var vB), Is.True);
            Assert.That(math.all(math.isfinite(vA)), Is.True);
            Assert.That(math.all(math.isfinite(vB)), Is.True);

            // Subsequent valid step still produces finite avoidance velocities
            sim.Step(0.05f);
            Assert.That(sim.TryGetSafeVelocity(hA, out vA), Is.True);
            Assert.That(sim.TryGetSafeVelocity(hB, out vB), Is.True);
            Assert.That(math.all(math.isfinite(vA)), Is.True);
            Assert.That(math.all(math.isfinite(vB)), Is.True);
        }

        [Test]
        public void RemoveAgent_InvalidatesHandleReusesSlotAndPreservesRemainingAgents()
        {
            using var sim = new LocalAvoidanceSimulation();
            var h0 = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    new NavVec3(0f, 0f, 0f),
                    NavVec3.Zero,
                    new NavVec3(2f, 0f, 0f),
                    0.4f,
                    1.8f,
                    3f
                )
            );
            var h1 = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    new NavVec3(5f, 0f, 0f),
                    NavVec3.Zero,
                    new NavVec3(-2f, 0f, 0f),
                    0.4f,
                    1.8f,
                    3f
                )
            );
            var h2 = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    new NavVec3(10f, 0f, 0f),
                    NavVec3.Zero,
                    new NavVec3(0f, 0f, 2f),
                    0.4f,
                    1.8f,
                    3f
                )
            );

            Assert.That(sim.ActiveAgentCount, Is.EqualTo(3));
            Assert.That(sim.SlotCount, Is.EqualTo(3));

            Assert.That(sim.RemoveAgent(h1), Is.True);
            Assert.That(sim.ActiveAgentCount, Is.EqualTo(2));
            Assert.That(sim.RemoveAgent(h1), Is.False, "Removing an already-removed handle must return false");
            Assert.That(sim.TryGetSafeVelocity(h1, out _), Is.False, "Removed handle must not resolve velocity");
            Assert.That(sim.UpdateAgentState(h1, float3.zero, float3.zero, float3.zero), Is.False);

            sim.Step(0.05f);
            Assert.That(sim.TryGetSafeVelocity(h0, out var v0), Is.True);
            Assert.That(sim.TryGetSafeVelocity(h2, out var v2), Is.True);
            Assert.That(math.all(math.isfinite(v0)), Is.True);
            Assert.That(math.all(math.isfinite(v2)), Is.True);

            // Adding a new agent must reuse the freed slot with a bumped generation
            var h3 = sim.AddAgent(
                new AvoidanceAgentDescriptor(
                    new NavVec3(-5f, 0f, 0f),
                    NavVec3.Zero,
                    new NavVec3(1f, 0f, 0f),
                    0.4f,
                    1.8f,
                    3f
                )
            );
            Assert.That(sim.ActiveAgentCount, Is.EqualTo(3));
            Assert.That(sim.SlotCount, Is.EqualTo(3), "Freed slot should be reused without growing SlotCount");
            Assert.That(h3, Is.Not.EqualTo(h1));
            Assert.That(sim.TryGetSafeVelocity(h1, out _), Is.False, "Stale handle must stay invalid after slot reuse");
            Assert.That(sim.TryGetSafeVelocity(h3, out _), Is.True);
        }

        private static float3[] RunDeterministicSample()
        {
            const int n = 12;
            using var sim = new LocalAvoidanceSimulation();
            var handles = new AvoidanceAgentHandle[n];
            for (var i = 0; i < n; i++)
            {
                var a = (i / (float)n) * math.PI * 2f;
                var p = new float3(math.cos(a) * 5f, 0f, math.sin(a) * 5f);
                var pref = math.normalizesafe(-p) * 3f;
                handles[i] = sim.AddAgent(
                    new AvoidanceAgentDescriptor(
                        (p).ToNavVec3(),
                        (pref).ToNavVec3(),
                        (pref).ToNavVec3(),
                        0.4f,
                        1.8f,
                        3f
                    )
                );
            }

            sim.Step(0.05f);
            var results = new float3[n];
            for (var i = 0; i < n; i++)
            {
                sim.TryGetSafeVelocity(handles[i], out results[i]);
            }

            return results;
        }
    }
}
