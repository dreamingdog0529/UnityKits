using System;
using System.Buffers;
using System.Text.Json;
using Unity.Entities;
using UnityKits.Debug.Signals;

namespace UnityKits.Projectiles.Debug
{
    public static class ProjectileDebugExtensions
    {
        public static IDisposable BindProjectilesDebug(
            this SignalHost host,
            World world,
            string sectionName = "projectiles",
            string controlPrefix = "projectiles"
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (world is null || !world.IsCreated)
            {
                throw new ArgumentException("World must be created and non-null.", nameof(world));
            }

            if (string.IsNullOrWhiteSpace(sectionName))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            if (string.IsNullOrWhiteSpace(controlPrefix))
            {
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
            }

            return host.Register(
                new ProjectilesDebugSection(world, sectionName),
                SignalNode.Slider(
                    $"{controlPrefix}.timeScale",
                    0.0,
                    4.0,
                    () => GetTimeScale(world).Scale,
                    v => SetTimeScale(world, (float)v, null),
                    step: 0.05,
                    label: "Time Scale",
                    isEnabled: () => world.IsCreated
                ),
                SignalNode.Toggle(
                    $"{controlPrefix}.paused",
                    () => GetTimeScale(world).IsPaused,
                    v => SetTimeScale(world, null, v),
                    label: "Paused",
                    isEnabled: () => world.IsCreated
                ),
                SignalNode.Button(
                    $"{controlPrefix}.clearAll",
                    () => ClearAllProjectiles(world),
                    label: "Clear All Projectiles",
                    isEnabled: () => world.IsCreated
                )
            );
        }

        private static ProjectileTimeScale GetTimeScale(World world)
        {
            if (!world.IsCreated)
            {
                return ProjectileTimeScale.Default;
            }

            var em = world.EntityManager;
            em.CompleteAllTrackedJobs();
            if (!ProjectileFactory.TryGetSingletonEntity(em, out var singleton))
            {
                return ProjectileTimeScale.Default;
            }

            return em.GetComponentData<ProjectileTimeScale>(singleton);
        }

        private static void SetTimeScale(World world, float? scale, bool? paused)
        {
            if (!world.IsCreated)
            {
                return;
            }

            var em = world.EntityManager;
            em.CompleteAllTrackedJobs();
            var singleton = ProjectileFactory.EnsureSingleton(em);
            var current = em.GetComponentData<ProjectileTimeScale>(singleton);
            if (scale.HasValue)
            {
                current.Scale = scale.Value;
            }

            if (paused.HasValue)
            {
                current.Paused = paused.Value ? (byte)1 : (byte)0;
            }

            em.SetComponentData(singleton, current);
        }

        private static void ClearAllProjectiles(World world)
        {
            if (!world.IsCreated)
            {
                return;
            }

            var em = world.EntityManager;
            em.CompleteAllTrackedJobs();
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<ProjectileTag>());
            if (!query.IsEmpty)
            {
                em.DestroyEntity(query);
            }
        }

        private static JsonElement WriteWorldNotCreatedJson()
        {
            var buffer = new ArrayBufferWriter<byte>(64);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteBoolean("worldCreated", false);
                writer.WriteEndObject();
            }

            using var doc = JsonDocument.Parse(buffer.WrittenMemory);
            return doc.RootElement.Clone();
        }

        private static JsonElement WriteSnapshotJson(
            int activeCount,
            int hitCount,
            int expiredCount,
            int beamSegmentCount,
            float timeScale,
            bool paused
        )
        {
            var buffer = new ArrayBufferWriter<byte>(256);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteBoolean("worldCreated", true);
                writer.WriteNumber("activeProjectiles", activeCount);
                writer.WriteNumber("lastStepHits", hitCount);
                writer.WriteNumber("lastStepExpired", expiredCount);
                writer.WriteNumber("lastStepBeamSegments", beamSegmentCount);
                writer.WriteNumber("timeScale", timeScale);
                writer.WriteBoolean("paused", paused);
                writer.WriteEndObject();
            }

            using var doc = JsonDocument.Parse(buffer.WrittenMemory);
            return doc.RootElement.Clone();
        }

        private sealed class ProjectilesDebugSection : ISignalSection
        {
            private readonly World _world;

            public ProjectilesDebugSection(World world, string name)
            {
                _world = world;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                if (!_world.IsCreated)
                {
                    return WriteWorldNotCreatedJson();
                }

                var em = _world.EntityManager;
                em.CompleteAllTrackedJobs();

                var timeScale = ProjectileTimeScale.Default;
                var hitCount = 0;
                var expiredCount = 0;
                var beamSegmentCount = 0;

                if (ProjectileFactory.TryGetSingletonEntity(em, out var singleton))
                {
                    timeScale = em.GetComponentData<ProjectileTimeScale>(singleton);
                    hitCount = em.GetBuffer<ProjectileHitEvent>(singleton).Length;
                    expiredCount = em.GetBuffer<ProjectileExpiredEvent>(singleton).Length;
                    beamSegmentCount = em.GetBuffer<ProjectileBeamSegment>(singleton).Length;
                }

                int activeCount;
                using (var query = em.CreateEntityQuery(ComponentType.ReadOnly<ProjectileTag>()))
                {
                    activeCount = query.CalculateEntityCount();
                }

                return WriteSnapshotJson(
                    activeCount,
                    hitCount,
                    expiredCount,
                    beamSegmentCount,
                    timeScale.Scale,
                    timeScale.IsPaused
                );
            }
        }
    }
}
