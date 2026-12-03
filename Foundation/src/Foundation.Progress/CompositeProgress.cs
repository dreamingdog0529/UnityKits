using System;
using System.Collections.Generic;

namespace UnityKits.Foundation.Progress
{
    public sealed class CompositeProgress
    {
        private readonly IProgress<float> _combinedProgress;
        private readonly List<ProgressInfo> _progressInfos = new List<ProgressInfo>();
        private readonly object _lock = new object();
        private readonly object _reportLock = new object();
        private long _version;
        private long _lastReportedVersion;

        public CompositeProgress(IProgress<float> combinedProgress)
        {
            Throw.IfArgumentNull(combinedProgress);

            _combinedProgress = combinedProgress;
        }

        public IProgress<float> CreateSubProgress(float weight = 1f)
        {
            if (float.IsNaN(weight) || float.IsInfinity(weight) || weight <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(weight), weight, "Weight must be a positive number.");
            }

            int index;
            lock (_lock)
            {
                index = _progressInfos.Count;
                _progressInfos.Add(new ProgressInfo { Current = 0f, Weight = weight });
            }

            return new SubProgress(this, index);
        }

        private void ReportSubProgress(int index, float value)
        {
            Throw.IfArgumentOutOfRange(value, 0f, 1f);

            float combinedValue;
            long version;

            lock (_lock)
            {
                _progressInfos[index] = _progressInfos[index] with { Current = value };

                // 重みと加重和は double で積む。float 同士だと大きな重みで
                // Infinity / Infinity になって NaN が出る。
                double totalWeight = 0d;
                double weightedSum = 0d;

                foreach (ProgressInfo info in _progressInfos)
                {
                    totalWeight += info.Weight;
                    weightedSum += (double)info.Current * info.Weight;
                }

                combinedValue = totalWeight > 0d ? (float)(weightedSum / totalWeight) : 0f;
                version = ++_version;
            }

            // 合成先への通知は直列化し、版の古い値を新しい値より後に流さない。
            // 状態のロックは通知中には持たないので、通知先からの再入でも詰まらない。
            lock (_reportLock)
            {
                if (version <= _lastReportedVersion)
                {
                    return;
                }

                _lastReportedVersion = version;
                _combinedProgress.Report(combinedValue);
            }
        }

        private sealed class SubProgress : IProgress<float>
        {
            private readonly CompositeProgress _parent;
            private readonly int _index;

            public SubProgress(CompositeProgress parent, int index)
            {
                _parent = parent;
                _index = index;
            }

            public void Report(float value)
            {
                _parent.ReportSubProgress(_index, value);
            }
        }

        private readonly record struct ProgressInfo
        {
            public float Current { get; init; }

            public float Weight { get; init; }
        }
    }
}
