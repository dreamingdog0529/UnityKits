#if UNITYKITS_HEALTH_DEBUG
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Unity.Collections;
using Unity.Entities;
using UnityKits.Debug.Signals;

namespace UnityKits.Health.Debug
{
    public readonly struct HealthDebugSummary
    {
        public bool WorldCreated { get; }
        public int TotalCount { get; }
        public int AliveCount { get; }
        public int DeadCount { get; }
        public int InvulnerableCount { get; }

        public HealthDebugSummary(
            bool worldCreated,
            int totalCount,
            int aliveCount,
            int deadCount,
            int invulnerableCount
        )
        {
            WorldCreated = worldCreated;
            TotalCount = totalCount;
            AliveCount = aliveCount;
            DeadCount = deadCount;
            InvulnerableCount = invulnerableCount;
        }
    }

    public readonly struct HealthEntitySnapshot
    {
        public Entity Entity { get; }
        public float Current { get; }
        public float Max { get; }
        public float Shield { get; }
        public float MaxShield { get; }
        public HealthLifeState LifeState { get; }
        public bool IsInvulnerable { get; }
        public bool HasPermanentInvulnerability { get; }
        public float InvulnerabilityRemaining { get; }
        public int ModifierCount { get; }

        public HealthEntitySnapshot(
            Entity entity,
            float current,
            float max,
            float shield,
            float maxShield,
            HealthLifeState lifeState,
            bool isInvulnerable,
            bool hasPermanentInvulnerability,
            float invulnerabilityRemaining,
            int modifierCount
        )
        {
            Entity = entity;
            Current = current;
            Max = max;
            Shield = shield;
            MaxShield = maxShield;
            LifeState = lifeState;
            IsInvulnerable = isInvulnerable;
            HasPermanentInvulnerability = hasPermanentInvulnerability;
            InvulnerabilityRemaining = invulnerabilityRemaining;
            ModifierCount = modifierCount;
        }
    }

    public sealed class HealthDebugProvider
    {
        public const int DefaultMaxSnapshotEntities = 64;
        private const double DefaultCommandAmount = 10.0;

        private readonly World _world;
        private readonly int _maxSnapshotEntities;
        private Entity _selectedEntity;
        private double _commandAmount = DefaultCommandAmount;

        public HealthDebugProvider(World world, int maxSnapshotEntities = DefaultMaxSnapshotEntities)
        {
            if (world is null || !world.IsCreated)
            {
                throw new ArgumentException("World must be created and non-null.", nameof(world));
            }

            if (maxSnapshotEntities < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxSnapshotEntities),
                    maxSnapshotEntities,
                    "Must be at least 1."
                );
            }

            _world = world;
            _maxSnapshotEntities = maxSnapshotEntities;
        }

        public Entity SelectedEntity
        {
            get => _selectedEntity;
            set => _selectedEntity = value;
        }

        public HealthDebugSummary CaptureSummary()
        {
            if (!_world.IsCreated)
            {
                return new HealthDebugSummary(false, 0, 0, 0, 0);
            }

            var em = _world.EntityManager;
            em.CompleteAllTrackedJobs();

            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<HealthState>());
            using var states = query.ToComponentDataArray<HealthState>(Allocator.Temp);

            var alive = 0;
            var dead = 0;
            var invulnerable = 0;

            for (var i = 0; i < states.Length; i++)
            {
                var s = states[i];
                if (s.IsDead)
                {
                    dead++;
                }
                else
                {
                    alive++;
                }

                if (s.IsInvulnerable)
                {
                    invulnerable++;
                }
            }

            return new HealthDebugSummary(true, states.Length, alive, dead, invulnerable);
        }

        public bool TryCaptureEntity(Entity entity, out HealthEntitySnapshot snapshot)
        {
            snapshot = default;
            if (!_world.IsCreated || entity == Entity.Null)
            {
                return false;
            }

            var em = _world.EntityManager;
            em.CompleteAllTrackedJobs();
            if (!em.Exists(entity) || !em.HasComponent<HealthState>(entity))
            {
                return false;
            }

            var s = em.GetComponentData<HealthState>(entity);
            var modCount = em.HasBuffer<HealthModifier>(entity) ? em.GetBuffer<HealthModifier>(entity).Length : 0;

            snapshot = new HealthEntitySnapshot(
                entity,
                s.Current,
                s.Max,
                s.Shield,
                s.MaxShield,
                s.LifeState,
                s.IsInvulnerable,
                s.HasPermanentInvulnerability,
                s.InvulnerabilityRemaining,
                modCount
            );
            return true;
        }

        public void CaptureEntities(List<HealthEntitySnapshot> destination)
        {
            if (destination is null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            destination.Clear();
            if (!_world.IsCreated)
            {
                return;
            }

            var em = _world.EntityManager;
            em.CompleteAllTrackedJobs();

            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<HealthState>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            using var states = query.ToComponentDataArray<HealthState>(Allocator.Temp);

            var count = Math.Min(entities.Length, _maxSnapshotEntities);
            for (var i = 0; i < count; i++)
            {
                var entity = entities[i];
                var s = states[i];
                var modCount = em.HasBuffer<HealthModifier>(entity) ? em.GetBuffer<HealthModifier>(entity).Length : 0;
                destination.Add(
                    new HealthEntitySnapshot(
                        entity,
                        s.Current,
                        s.Max,
                        s.Shield,
                        s.MaxShield,
                        s.LifeState,
                        s.IsInvulnerable,
                        s.HasPermanentInvulnerability,
                        s.InvulnerabilityRemaining,
                        modCount
                    )
                );
            }
        }

        public bool TryDamage(Entity entity, float amount, DamageFlags flags = DamageFlags.None, uint tag = 0)
        {
            if (!TryPrepareEntityBuffer<DamageRequest>(entity, out var buffer))
            {
                return false;
            }

            HealthCommands.EnqueueDamage(buffer, amount, Entity.Null, flags, tag);
            return true;
        }

        public bool TryHeal(Entity entity, float amount, HealFlags flags = HealFlags.None, uint tag = 0)
        {
            if (!TryPrepareEntityBuffer<HealRequest>(entity, out var buffer))
            {
                return false;
            }

            HealthCommands.EnqueueHeal(buffer, amount, Entity.Null, flags, tag);
            return true;
        }

        public bool TryKill(Entity entity, uint tag = 0)
        {
            if (!TryPrepareEntityBuffer<HealthLifecycleRequest>(entity, out var buffer))
            {
                return false;
            }

            HealthCommands.EnqueueKill(buffer, Entity.Null, tag);
            return true;
        }

        public bool TryRevive(Entity entity, float restoredHealth = 0f, uint tag = 0)
        {
            if (!TryPrepareEntityBuffer<HealthLifecycleRequest>(entity, out var buffer))
            {
                return false;
            }

            HealthCommands.EnqueueRevive(buffer, restoredHealth, Entity.Null, tag);
            return true;
        }

        public bool TrySetInvulnerable(Entity entity, bool invulnerable, uint tag = 0)
        {
            if (!TryPrepareEntityBuffer<HealthLifecycleRequest>(entity, out var buffer))
            {
                return false;
            }

            HealthCommands.EnqueueSetInvulnerable(buffer, invulnerable, Entity.Null, tag);
            return true;
        }

        public bool TryToggleInvulnerable(Entity entity, uint tag = 0)
        {
            if (!TryCaptureEntity(entity, out var snapshot))
            {
                return false;
            }

            return TrySetInvulnerable(entity, !snapshot.HasPermanentInvulnerability, tag);
        }

        public IDisposable Bind(SignalHost host, string sectionName = "health", string controlPrefix = "health")
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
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
                new HealthDebugSection(this, sectionName),
                SignalNode.Input(
                    $"{controlPrefix}.targetEntityIndex",
                    () =>
                        _selectedEntity == Entity.Null
                            ? string.Empty
                            : _selectedEntity.Index.ToString(CultureInfo.InvariantCulture),
                    SelectEntityByIndexString,
                    label: "Target Entity Index",
                    isEnabled: () => _world.IsCreated
                ),
                SignalNode.Slider(
                    $"{controlPrefix}.amount",
                    0.0,
                    1000.0,
                    () => _commandAmount,
                    v => _commandAmount = v,
                    step: 1.0,
                    label: "Amount",
                    isEnabled: () => _world.IsCreated
                ),
                SignalNode.Button(
                    $"{controlPrefix}.damage",
                    () => TryDamage(ResolveSelectedOrFirst(), (float)_commandAmount),
                    label: "Damage",
                    isEnabled: HasAnyHealthEntityLightweight
                ),
                SignalNode.Button(
                    $"{controlPrefix}.heal",
                    () => TryHeal(ResolveSelectedOrFirst(), (float)_commandAmount),
                    label: "Heal",
                    isEnabled: HasAnyHealthEntityLightweight
                ),
                SignalNode.Button(
                    $"{controlPrefix}.kill",
                    () => TryKill(ResolveSelectedOrFirst()),
                    label: "Kill",
                    isEnabled: HasAnyHealthEntityLightweight
                ),
                SignalNode.Button(
                    $"{controlPrefix}.revive",
                    () => TryRevive(ResolveSelectedOrFirst()),
                    label: "Revive",
                    isEnabled: HasAnyHealthEntityLightweight
                ),
                SignalNode.Toggle(
                    $"{controlPrefix}.invulnerable",
                    () => TryCaptureEntity(ResolveSelectedOrFirst(), out var snap) && snap.HasPermanentInvulnerability,
                    v => TrySetInvulnerable(ResolveSelectedOrFirst(), v),
                    label: "Permanent Invulnerable",
                    isEnabled: HasAnyHealthEntityLightweight
                )
            );
        }

        private bool TryPrepareEntityBuffer<T>(Entity entity, out DynamicBuffer<T> buffer)
            where T : unmanaged, IBufferElementData
        {
            buffer = default;
            if (!_world.IsCreated || entity == Entity.Null)
            {
                return false;
            }

            var em = _world.EntityManager;
            em.CompleteAllTrackedJobs();
            if (!em.Exists(entity) || !em.HasBuffer<T>(entity))
            {
                return false;
            }

            buffer = em.GetBuffer<T>(entity);
            return true;
        }

        private void SelectEntityByIndexString(string raw)
        {
            if (!_world.IsCreated || string.IsNullOrWhiteSpace(raw))
            {
                _selectedEntity = Entity.Null;
                return;
            }

            if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var targetIndex))
            {
                return;
            }

            var em = _world.EntityManager;
            em.CompleteAllTrackedJobs();
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<HealthState>());
            using var entities = query.ToEntityArray(Allocator.Temp);
            for (var i = 0; i < entities.Length; i++)
            {
                if (entities[i].Index == targetIndex)
                {
                    _selectedEntity = entities[i];
                    return;
                }
            }
        }

        private bool HasAnyHealthEntityLightweight()
        {
            if (!_world.IsCreated)
            {
                return false;
            }

            var em = _world.EntityManager;
            if (_selectedEntity != Entity.Null && em.Exists(_selectedEntity))
            {
                return true;
            }

            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<HealthState>());
            return !query.IsEmptyIgnoreFilter;
        }

        private Entity ResolveSelectedOrFirst()
        {
            if (!_world.IsCreated)
            {
                return Entity.Null;
            }

            var em = _world.EntityManager;
            em.CompleteAllTrackedJobs();

            if (
                _selectedEntity != Entity.Null
                && em.Exists(_selectedEntity)
                && em.HasComponent<HealthState>(_selectedEntity)
            )
            {
                return _selectedEntity;
            }

            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<HealthState>());
            if (query.IsEmptyIgnoreFilter)
            {
                return Entity.Null;
            }

            using var entities = query.ToEntityArray(Allocator.Temp);
            return entities.Length > 0 ? entities[0] : Entity.Null;
        }

        private JsonElement CaptureSectionJson()
        {
            var summary = CaptureSummary();
            var buffer = new ArrayBufferWriter<byte>(512);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteBoolean("worldCreated", summary.WorldCreated);
                if (summary.WorldCreated)
                {
                    writer.WriteNumber("totalCount", summary.TotalCount);
                    writer.WriteNumber("aliveCount", summary.AliveCount);
                    writer.WriteNumber("deadCount", summary.DeadCount);
                    writer.WriteNumber("invulnerableCount", summary.InvulnerableCount);

                    var entities = new List<HealthEntitySnapshot>();
                    CaptureEntities(entities);
                    writer.WriteStartArray("entities");
                    for (var i = 0; i < entities.Count; i++)
                    {
                        var e = entities[i];
                        writer.WriteStartObject();
                        writer.WriteNumber("entityIndex", e.Entity.Index);
                        writer.WriteNumber("entityVersion", e.Entity.Version);
                        writer.WriteNumber("current", e.Current);
                        writer.WriteNumber("max", e.Max);
                        writer.WriteNumber("shield", e.Shield);
                        writer.WriteNumber("maxShield", e.MaxShield);
                        writer.WriteString("lifeState", e.LifeState.ToString());
                        writer.WriteBoolean("isInvulnerable", e.IsInvulnerable);
                        writer.WriteNumber("invulnerabilityRemaining", e.InvulnerabilityRemaining);
                        writer.WriteNumber("modifierCount", e.ModifierCount);
                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                }

                writer.WriteEndObject();
            }

            using var doc = JsonDocument.Parse(buffer.WrittenMemory);
            return doc.RootElement.Clone();
        }

        private sealed class HealthDebugSection : ISignalSection
        {
            private readonly HealthDebugProvider _provider;

            public HealthDebugSection(HealthDebugProvider provider, string name)
            {
                _provider = provider;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => _provider.CaptureSectionJson();
        }
    }

    public static class HealthDebugExtensions
    {
        public static IDisposable BindHealthDebug(
            this SignalHost host,
            World world,
            string sectionName = "health",
            string controlPrefix = "health"
        )
        {
            var provider = new HealthDebugProvider(world);
            return provider.Bind(host, sectionName, controlPrefix);
        }
    }
}
#endif
