using System;
using System.Collections.Generic;

namespace UnityKits.DebugContracts
{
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
        public DebugEntityState(string id, string kind, DebugEntityPosition? position = null, double? life = null, double? maxLife = null, string? state = null)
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

        public static DebugEntitiesState Capture(IDebugRegistry<IDebugEntity> registry)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));

            var items = new List<DebugEntityState>();
            foreach (var entity in registry.Items)
            {
                items.Add(entity.CaptureState());
            }

            return new DebugEntitiesState(items);
        }
    }

    public interface IDebugEntity : IDebugItem
    {
        DebugEntityState CaptureState();
    }
}
