using System;
using System.Collections.Generic;
using System.Threading;

namespace UnityKits.Foundation.Progress
{
    public sealed class CompositeProgress
    {
        private const float DefaultWeight = 1f;
        private const float MinProgress = 0f;
        private const float MaxProgress = 1f;

        private readonly IProgress<float>? _target;
        private readonly List<ProgressEntry> _entries = new List<ProgressEntry>();
        private readonly object _lock = new object();
        private readonly object _reportLock = new object();
        private float _currentValue;
        private long _version;
        private long _lastReportedVersion;

        public CompositeProgress(IProgress<float>? target = null)
        {
            _target = target;
        }

        public float CurrentValue => Volatile.Read(ref _currentValue);

        public int ChildCount
        {
            get
            {
                lock (_lock)
                {
                    return _entries.Count;
                }
            }
        }

        public event Action<float>? ProgressChanged;

        public IProgress<float> CreateChild(float weight = DefaultWeight)
        {
            Throw.IfArgumentNotPositiveFinite(weight);

            int index;
            lock (_lock)
            {
                index = _entries.Count;
                _entries.Add(new ProgressEntry(MinProgress, weight));
            }

            return new ChildProgress(this, index);
        }

        public CompositeProgress AddChild(out IProgress<float> child, float weight = DefaultWeight)
        {
            child = CreateChild(weight);
            return this;
        }

        public CompositeProgress CreateChildComposite(float weight = DefaultWeight)
        {
            return new CompositeProgress(CreateChild(weight));
        }

        public CompositeProgress Reset()
        {
            long version;
            bool shouldNotify;

            lock (_lock)
            {
                var count = _entries.Count;
                for (var i = 0; i < count; i++)
                {
                    _entries[i] = new ProgressEntry(MinProgress, _entries[i].Weight);
                }

                shouldNotify = _currentValue > MinProgress;
                Volatile.Write(ref _currentValue, MinProgress);
                version = ++_version;
            }

            if (shouldNotify)
            {
                NotifySerialized(MinProgress, version);
            }

            return this;
        }

        private void ReportChild(int index, float value)
        {
            if (float.IsNaN(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Progress value must not be NaN.");
            }

            var clamped =
                value < MinProgress ? MinProgress
                : value > MaxProgress ? MaxProgress
                : value;

            float combinedValue;
            long version;

            lock (_lock)
            {
                var current = _entries[index];
                _entries[index] = new ProgressEntry(clamped, current.Weight);

                // 重みと加重和は double で積む。float のままだと大きな有限重みでオーバーフローして NaN になる。
                var totalWeight = 0d;
                var weightedSum = 0d;
                var count = _entries.Count;

                for (var i = 0; i < count; i++)
                {
                    var entry = _entries[i];
                    totalWeight += entry.Weight;
                    weightedSum += (double)entry.Current * entry.Weight;
                }

                combinedValue = totalWeight > 0d ? (float)(weightedSum / totalWeight) : MinProgress;
                Volatile.Write(ref _currentValue, combinedValue);
                version = ++_version;
            }

            NotifySerialized(combinedValue, version);
        }

        private void NotifySerialized(float value, long version)
        {
            // 通知は直列化して古い版による巻き戻りを防ぐ。状態ロックは保持しないため、通知先からの再入でも詰まらない。
            lock (_reportLock)
            {
                if (version <= _lastReportedVersion)
                {
                    return;
                }

                _lastReportedVersion = version;
                _target?.Report(value);
                ProgressChanged?.Invoke(value);
            }
        }

        private sealed class ChildProgress : IProgress<float>
        {
            private readonly CompositeProgress _parent;
            private readonly int _index;

            public ChildProgress(CompositeProgress parent, int index)
            {
                _parent = parent;
                _index = index;
            }

            public void Report(float value)
            {
                _parent.ReportChild(_index, value);
            }
        }

        private readonly struct ProgressEntry
        {
            public ProgressEntry(float current, float weight)
            {
                Current = current;
                Weight = weight;
            }

            public float Current { get; }

            public float Weight { get; }
        }
    }
}
