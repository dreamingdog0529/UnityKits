using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace UnityKits.Foundation.Progress
{
    /// <summary>
    /// 複数の子進捗を重み付き平均で合成し、単一の進捗値（0〜1）として通知する進捗アグリゲータ。
    /// </summary>
    public sealed class CompositeProgress
    {
        private const float DefaultWeight = 1f;
        private const float MinProgress = 0f;
        private const float MaxProgress = 1f;

        private readonly IProgress<float>? _target;
        private readonly List<ProgressEntry> _entries = new List<ProgressEntry>();
        private readonly object _lock = new object();
        private List<CompositeProgress>? _childComposites;
        private double _totalWeight;
        private float _currentValue;
        private bool _isNotifying;
        private bool _hasPendingNotification;
        private float _pendingValue;
        private float _lastNotifiedValue;
        private bool _hasNotified;

        /// <summary>
        /// <see cref="CompositeProgress"/> の新しいインスタンスを初期化する。
        /// </summary>
        /// <param name="target">合成後の進捗値を転送する出力先。不要な場合は <see langword="null"/>。</param>
        public CompositeProgress(IProgress<float>? target = null)
        {
            _target = target;
        }

        /// <summary>
        /// 現在の合成進捗値（0〜1）を取得する。
        /// </summary>
        public float CurrentValue => Volatile.Read(ref _currentValue);

        /// <summary>
        /// 登録されている子進捗の数を取得する。
        /// </summary>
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

        /// <summary>
        /// 合成進捗値が更新されたときに発生するイベント。
        /// </summary>
        public event Action<float>? ProgressChanged;

        /// <summary>
        /// 指定した重みを持つ子進捗を作成する。
        /// </summary>
        /// <param name="weight">子進捗の重み（正の有限数）。既定値は 1。</param>
        /// <returns>作成された子進捗の <see cref="IProgress{T}"/>。</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="weight"/> が正の有限数でない場合。</exception>
        public IProgress<float> CreateChild(float weight = DefaultWeight)
        {
            Throw.IfArgumentNotPositiveFinite(weight);

            int index;
            var shouldDrain = false;
            var valueToNotify = MinProgress;

            lock (_lock)
            {
                var hadProgress = _currentValue > MinProgress;
                index = _entries.Count;
                _entries.Add(new ProgressEntry(MinProgress, weight));
                _totalWeight += weight;

                if (hadProgress)
                {
                    valueToNotify = RecalculateCurrentValueLocked();
                    shouldDrain = TryBeginOrQueueNotificationLocked(valueToNotify);
                }
            }

            if (shouldDrain)
            {
                DrainNotifications(valueToNotify, initialNotifyTarget: true);
            }

            return new ChildProgress(this, index);
        }

        /// <summary>
        /// 指定した重みを持つ入れ子の子 <see cref="CompositeProgress"/> を作成する。
        /// </summary>
        /// <param name="weight">子進捗の重み（正の有限数）。既定値は 1。</param>
        /// <returns>親へ自動報告する新しい子 <see cref="CompositeProgress"/>。</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="weight"/> が正の有限数でない場合。</exception>
        public CompositeProgress CreateChildComposite(float weight = DefaultWeight)
        {
            var childTarget = CreateChild(weight);
            var childComposite = new CompositeProgress(childTarget);

            lock (_lock)
            {
                _childComposites ??= new List<CompositeProgress>();
                _childComposites.Add(childComposite);
            }

            return childComposite;
        }

        /// <summary>
        /// 自身およびすべての子コンポジットの進捗値を 0 にリセットする。
        /// </summary>
        public void Reset()
        {
            ResetCore(notifyTarget: true);
        }

        private void ResetCore(bool notifyTarget)
        {
            CompositeProgress[]? childComposites;
            lock (_lock)
            {
                childComposites = _childComposites is { Count: > 0 } ? _childComposites.ToArray() : null;
            }

            List<Exception>? exceptions = null;
            if (childComposites is not null)
            {
                for (var i = 0; i < childComposites.Length; i++)
                {
                    try
                    {
                        childComposites[i].ResetCore(notifyTarget: false);
                    }
                    catch (Exception ex)
                    {
                        exceptions ??= new List<Exception>();
                        exceptions.Add(ex);
                    }
                }
            }

            var shouldDrain = false;
            lock (_lock)
            {
                var count = _entries.Count;
                for (var i = 0; i < count; i++)
                {
                    _entries[i] = new ProgressEntry(MinProgress, _entries[i].Weight);
                }

                var hadProgress = _currentValue > MinProgress;
                Volatile.Write(ref _currentValue, MinProgress);

                if (hadProgress)
                {
                    shouldDrain = TryBeginOrQueueNotificationLocked(MinProgress);
                }
            }

            if (shouldDrain)
            {
                try
                {
                    DrainNotifications(MinProgress, notifyTarget);
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(ex);
                }
            }

            if (exceptions is not null)
            {
                if (exceptions.Count == 1)
                {
                    ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
                }

                throw new AggregateException(exceptions);
            }
        }

        private void ReportChild(int index, float value)
        {
            Throw.IfArgumentNaN(value);

            var clamped =
                value <= MinProgress ? MinProgress
                : value >= MaxProgress ? MaxProgress
                : value;

            float combinedValue;
            bool shouldDrain;

            lock (_lock)
            {
                var current = _entries[index];
                _entries[index] = new ProgressEntry(clamped, current.Weight);
                combinedValue = RecalculateCurrentValueLocked();
                shouldDrain = TryBeginOrQueueNotificationLocked(combinedValue);
            }

            if (shouldDrain)
            {
                DrainNotifications(combinedValue, initialNotifyTarget: true);
            }
        }

        private float RecalculateCurrentValueLocked()
        {
            if (_totalWeight <= 0d)
            {
                Volatile.Write(ref _currentValue, MinProgress);
                return MinProgress;
            }

            // 重みと加重和は double で積む。float のままだと大きな有限重みでオーバーフローして NaN になる。
            var weightedSum = 0d;
            var count = _entries.Count;

            for (var i = 0; i < count; i++)
            {
                var entry = _entries[i];
                weightedSum += (double)entry.Current * entry.Weight;
            }

            var combinedValue = (float)(weightedSum / _totalWeight);
            Volatile.Write(ref _currentValue, combinedValue);
            return combinedValue;
        }

        private bool TryBeginOrQueueNotificationLocked(float value)
        {
            if (_isNotifying)
            {
                if (_hasNotified && _lastNotifiedValue == value)
                {
                    _hasPendingNotification = false;
                    return false;
                }

                _hasPendingNotification = true;
                _pendingValue = value;
                return false;
            }

            _isNotifying = true;
            _lastNotifiedValue = value;
            _hasNotified = true;
            return true;
        }

        private void DrainNotifications(float initialValue, bool initialNotifyTarget)
        {
            var valueToNotify = initialValue;
            var notifyTarget = initialNotifyTarget;

            while (true)
            {
                var completedNormally = false;
                bool hasNext;

                try
                {
                    Exception? targetException = null;
                    if (notifyTarget)
                    {
                        try
                        {
                            _target?.Report(valueToNotify);
                        }
                        catch (Exception ex)
                        {
                            targetException = ex;
                        }
                    }

                    Exception? eventException = null;
                    try
                    {
                        ProgressChanged?.Invoke(valueToNotify);
                    }
                    catch (Exception ex)
                    {
                        eventException = ex;
                    }

                    if (targetException is not null && eventException is not null)
                    {
                        throw new AggregateException(targetException, eventException);
                    }

                    if (targetException is not null)
                    {
                        ExceptionDispatchInfo.Capture(targetException).Throw();
                    }

                    if (eventException is not null)
                    {
                        ExceptionDispatchInfo.Capture(eventException).Throw();
                    }

                    completedNormally = true;
                }
                finally
                {
                    lock (_lock)
                    {
                        if (!completedNormally || !_hasPendingNotification)
                        {
                            _isNotifying = false;
                            if (!completedNormally)
                            {
                                _hasPendingNotification = false;
                            }

                            hasNext = false;
                        }
                        else
                        {
                            valueToNotify = _pendingValue;
                            _hasPendingNotification = false;
                            _lastNotifiedValue = valueToNotify;
                            _hasNotified = true;
                            notifyTarget = true;
                            hasNext = true;
                        }
                    }
                }

                if (!hasNext)
                {
                    return;
                }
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
