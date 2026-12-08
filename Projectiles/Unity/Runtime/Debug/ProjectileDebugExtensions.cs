using System;
using System.Text.Json;
using Unity.Entities;
using UnityKits.Debug;

namespace UnityKits.Projectiles.Debug
{
    public static class ProjectileDebugExtensions
    {
        public static IDisposable BindProjectilesDebug(
            this DebugHub hub,
            World world,
            string sectionName = "projectiles",
            string controlPrefix = "projectiles"
        )
        {
            if (hub is null)
            {
                throw new ArgumentNullException(nameof(hub));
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

            return hub.Register(
                new ProjectilesDebugSection(world, sectionName),
                new DebugSlider(
                    $"{controlPrefix}.timeScale",
                    0.0,
                    4.0,
                    () => GetTimeScale(world).Scale,
                    v => SetTimeScale(world, (float)v, null),
                    step: 0.05,
                    label: "Time Scale",
                    isInteractable: () => world.IsCreated
                ),
                new DebugToggle(
                    $"{controlPrefix}.paused",
                    () => GetTimeScale(world).IsPaused,
                    v => SetTimeScale(world, null, v),
                    label: "Paused",
                    isInteractable: () => world.IsCreated
                ),
                new DebugButton(
                    $"{controlPrefix}.clearAll",
                    () => ClearAllProjectiles(world),
                    label: "Clear All Projectiles",
                    isInteractable: () => world.IsCreated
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
            var singleton = ProjectileFactory.EnsureSingleton(em);
            return em.GetComponentData<ProjectileTimeScale>(singleton);
        }

        private static void SetTimeScale(World world, float? scale, bool? paused)
        {
            if (!world.IsCreated)
            {
                return;
            }

            var em = world.EntityManager;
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

        private sealed class ProjectilesDebugSection : IDebugSection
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
                    return JsonSerializer.SerializeToElement(new { worldCreated = false });
                }

                var em = _world.EntityManager;
                var singleton = ProjectileFactory.EnsureSingleton(em);
                var timeScale = em.GetComponentData<ProjectileTimeScale>(singleton);
                var hitCount = em.GetBuffer<ProjectileHitEvent>(singleton).Length;
                var expiredCount = em.GetBuffer<ProjectileExpiredEvent>(singleton).Length;
                var beamSegmentCount = em.GetBuffer<ProjectileBeamSegment>(singleton).Length;

                int activeCount;
                using (var query = em.CreateEntityQuery(ComponentType.ReadOnly<ProjectileTag>()))
                {
                    activeCount = query.CalculateEntityCount();
                }

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        worldCreated = true,
                        activeProjectiles = activeCount,
                        lastStepHits = hitCount,
                        lastStepExpired = expiredCount,
                        lastStepBeamSegments = beamSegmentCount,
                        timeScale = timeScale.Scale,
                        paused = timeScale.IsPaused,
                    }
                );
            }
        }
    }
}
