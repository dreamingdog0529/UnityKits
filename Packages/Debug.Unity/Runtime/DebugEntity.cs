using System;
using System.Collections.Generic;

namespace UnityKits.Debug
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

    public sealed class DebugEntitySnapshot
    {
        public DebugEntitySnapshot(string id, string kind, DebugEntityPosition? position = null, double? life = null, double? maxLife = null, string? status = null)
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
            Status = status;
        }

        public string Id { get; }

        public string Kind { get; }

        public DebugEntityPosition? Position { get; }

        public double? Life { get; }

        public double? MaxLife { get; }

        public string? Status { get; }
    }

    public sealed class DebugEntitySnapshotList
    {
        public DebugEntitySnapshotList(IReadOnlyList<DebugEntitySnapshot> items)
        {
            if (items is null)
                throw new ArgumentNullException(nameof(items));

            // 呼び出し側のリストを保持すると、構築後の変更で Count と Items が食い違うためコピーする
            var copy = new List<DebugEntitySnapshot>(items).AsReadOnly();
            Items = copy;
            Count = copy.Count;
        }

        public int Count { get; }

        public IReadOnlyList<DebugEntitySnapshot> Items { get; }

        public static DebugEntitySnapshotList Capture(IDebugRegistry<IDebugEntity> registry)
        {
            if (registry is null)
                throw new ArgumentNullException(nameof(registry));

            var items = new List<DebugEntitySnapshot>();
            foreach (var entity in registry.Items)
            {
                items.Add(entity.CaptureSnapshot());
            }

            return new DebugEntitySnapshotList(items);
        }
    }

    public interface IDebugEntity : IDebugItem
    {
        DebugEntitySnapshot CaptureSnapshot();
    }
}
