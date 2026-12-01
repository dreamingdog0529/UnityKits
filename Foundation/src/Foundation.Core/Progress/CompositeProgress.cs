using System;
using System.Collections.Generic;

namespace Foundation.Progress
{
    /// <summary>
    /// 複数の進捗を重み付きで 1 つに合成する。
    /// 子の進捗は <see cref="CreateSubProgress"/> で受け取り、報告されるたびに
    /// 重み付き平均を取り直して合成先へ流す。スレッドセーフ。
    /// </summary>
    /// <typeparam name="TValue">子が報告する値の型。割合への変換は定義が担う。</typeparam>
    public sealed class CompositeProgress<TValue>
    {
        private readonly IProgress<float> _combinedProgress;
        private readonly ProgressDefinition<TValue> _definition;
        private readonly List<ProgressInfo> _progressInfos = new List<ProgressInfo>();
        private readonly object _lock = new object();
        private readonly object _reportLock = new object();
        private long _version;
        private long _lastReportedVersion;

        public CompositeProgress(
            IProgress<float> combinedProgress,
            ProgressDefinition<TValue> definition
        )
        {
            Throw.IfArgumentNull(combinedProgress);
            Throw.IfArgumentNull(definition);

            _combinedProgress = combinedProgress;
            _definition = definition;
        }

        /// <summary>重みを指定して子の進捗を受け取る。重みは正の数でなければならない。</summary>
        public IProgress<TValue> CreateSubProgress(float weight = 1f)
        {
            if (float.IsNaN(weight) || float.IsInfinity(weight) || weight <= 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(weight),
                    weight,
                    "Weight must be a positive number."
                );
            }

            int index;
            lock (_lock)
            {
                index = _progressInfos.Count;
                _progressInfos.Add(new ProgressInfo { Current = 0f, Weight = weight });
            }

            return new SubProgress(this, index);
        }

        private void ReportSubProgress(int index, TValue value)
        {
            float fraction = _definition.Project(value);
            float combinedValue;
            long version;

            lock (_lock)
            {
                _progressInfos[index] = _progressInfos[index] with { Current = fraction };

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

        private sealed class SubProgress : IProgress<TValue>
        {
            private readonly CompositeProgress<TValue> _parent;
            private readonly int _index;

            public SubProgress(CompositeProgress<TValue> parent, int index)
            {
                _parent = parent;
                _index = index;
            }

            public void Report(TValue value)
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

    /// <summary>
    /// 0 から 1 の数値進捗を重み付きで合成する、<see cref="CompositeProgress{TValue}"/>
    /// の数値専用の形。報告値が 0 から 1 の範囲の外なら例外を投げる。
    /// </summary>
    public sealed class CompositeProgress
    {
        private readonly CompositeProgress<float> _engine;

        public CompositeProgress(IProgress<float> combinedProgress)
        {
            Throw.IfArgumentNull(combinedProgress);

            _engine = new CompositeProgress<float>(
                combinedProgress,
                new ProgressDefinition<float>(static value => value)
            );
        }

        /// <summary>重みを指定して子の進捗を受け取る。重みは正の数でなければならない。</summary>
        public IProgress<float> CreateSubProgress(float weight = 1f)
        {
            return new ValidatingProgress(_engine.CreateSubProgress(weight));
        }

        private sealed class ValidatingProgress : IProgress<float>
        {
            private readonly IProgress<float> _inner;

            public ValidatingProgress(IProgress<float> inner)
            {
                _inner = inner;
            }

            public void Report(float value)
            {
                Throw.IfArgumentOutOfRange(value, 0f, 1f);
                _inner.Report(value);
            }
        }
    }
}
