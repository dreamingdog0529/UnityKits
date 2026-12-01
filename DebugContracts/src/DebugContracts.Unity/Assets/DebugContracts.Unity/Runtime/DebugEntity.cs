#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace DebugContracts
{
    /// <summary>エンティティの位置（ワールド座標）。Unity の型に依存しない形で公開する</summary>
    public sealed class DebugEntityPosition
    {
        public DebugEntityPosition(double x, double y, double z)
        {
            DebugFiniteValue.Require(x, nameof(x));
            DebugFiniteValue.Require(y, nameof(y));
            DebugFiniteValue.Require(z, nameof(z));

            X = x;
            Y = y;
            Z = z;
        }

        public double X { get; }
        public double Y { get; }
        public double Z { get; }
    }

    public sealed class DebugEntityState
    {
        public DebugEntityState(
            string id,
            string kind,
            DebugEntityPosition? position = null,
            double? life = null,
            double? maxLife = null,
            string? state = null
        )
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));
            if (kind is null)
                throw new ArgumentNullException(nameof(kind));

            DebugFiniteValue.Require(life, nameof(life));
            DebugFiniteValue.Require(maxLife, nameof(maxLife));

            Id = id;
            Kind = kind;
            Position = position;
            Life = life;
            MaxLife = maxLife;
            State = state;
        }

        public string Id { get; }

        public string Kind { get; }

        public DebugEntityPosition? Position { get; }

        public double? Life { get; }

        public double? MaxLife { get; }

        public string? State { get; }
    }

    public sealed class DebugEntitiesState
    {
        public DebugEntitiesState(IReadOnlyList<DebugEntityState> items)
        {
            if (items is null)
                throw new ArgumentNullException(nameof(items));

            // 呼び出し側のリストを保持すると、構築後の変更で Count と Items が食い違うためコピーする
            var copy = new List<DebugEntityState>(items).AsReadOnly();
            Items = copy;
            Count = copy.Count;
        }

        public int Count { get; }

        public IReadOnlyList<DebugEntityState> Items { get; }

        public static DebugEntitiesState Capture(IDebugEntityRegistry registry)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));

            var items = new List<DebugEntityState>();
            foreach (var entity in registry.Entities)
            {
                items.Add(entity.CaptureState());
            }

            return new DebugEntitiesState(items);
        }
    }

    /// <summary>
    /// 呼び出しはゲームのメインスレッドで行われる前提で、スレッドセーフ化はしない。
    /// </summary>
    public interface IDebugEntity
    {
        string Id { get; }

        DebugEntityState CaptureState();
    }

    public interface IDebugEntityRegistry
    {
        IDisposable Register(IDebugEntity entity);

        bool TryGet(string id, [NotNullWhen(true)] out IDebugEntity? entity);

        IReadOnlyList<IDebugEntity> Entities { get; }
    }

    public sealed class DebugEntityRegistry : IDebugEntityRegistry
    {
        private readonly Dictionary<string, IDebugEntity> _entities = new(StringComparer.Ordinal);

        public IDisposable Register(IDebugEntity entity)
        {
            if (entity is null)
                throw new ArgumentNullException(nameof(entity));

            if (_entities.ContainsKey(entity.Id))
            {
                throw new InvalidOperationException(
                    $"A debug entity is already registered: {entity.Id}"
                );
            }

            _entities.Add(entity.Id, entity);
            return new Registration(this, entity);
        }

        public bool TryGet(string id, [NotNullWhen(true)] out IDebugEntity? entity)
        {
            return _entities.TryGetValue(id, out entity);
        }

        public IReadOnlyList<IDebugEntity> Entities
        {
            get
            {
                var list = new List<IDebugEntity>(_entities.Values);
                list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                return list;
            }
        }

        private void Unregister(IDebugEntity entity)
        {
            // 解除後に同じ ID が別対象で再登録されていた場合は、そちらを消さない
            if (
                _entities.TryGetValue(entity.Id, out var current)
                && ReferenceEquals(current, entity)
            )
            {
                _entities.Remove(entity.Id);
            }
        }

        private sealed class Registration : IDisposable
        {
            private DebugEntityRegistry? _registry;
            private readonly IDebugEntity _entity;

            public Registration(DebugEntityRegistry registry, IDebugEntity entity)
            {
                _registry = registry;
                _entity = entity;
            }

            public void Dispose()
            {
                _registry?.Unregister(_entity);
                _registry = null;
            }
        }
    }
}
