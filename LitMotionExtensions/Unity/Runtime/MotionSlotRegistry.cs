using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// <see cref="MotionSlotRegistry{TTargetKey, THandle, TAdapter}"/> を Fluent に生成するためのエントリーポイント。
    /// </summary>
    public static class MotionSlotRegistry
    {
        /// <summary>
        /// 指定した型構成の <see cref="MotionSlotRegistryBuilder{TTargetKey, THandle, TAdapter}"/> を開始する。
        /// </summary>
        public static MotionSlotRegistryBuilder<TTargetKey, THandle, TAdapter> Create<TTargetKey, THandle, TAdapter>(
            TAdapter adapter = default
        )
            where TTargetKey : IEquatable<TTargetKey>
            where THandle : struct, IEquatable<THandle>
            where TAdapter : struct, IMotionHandleAdapter<THandle>
        {
            return new MotionSlotRegistryBuilder<TTargetKey, THandle, TAdapter>(adapter);
        }
    }

    /// <summary>
    /// <see cref="MotionSlotRegistry{TTargetKey, THandle, TAdapter}"/> の構築用 Fluent ビルダー。
    /// </summary>
    public sealed class MotionSlotRegistryBuilder<TTargetKey, THandle, TAdapter>
        where TTargetKey : IEquatable<TTargetKey>
        where THandle : struct, IEquatable<THandle>
        where TAdapter : struct, IMotionHandleAdapter<THandle>
    {
        private readonly TAdapter _adapter;
        private int _initialSweepThreshold = MotionSlotRegistry<
            TTargetKey,
            THandle,
            TAdapter
        >.DefaultInitialSweepThreshold;
        private int _maxReentrancyDepth = MotionSlotRegistry<TTargetKey, THandle, TAdapter>.DefaultMaxReentrancyDepth;

        internal MotionSlotRegistryBuilder(TAdapter adapter)
        {
            _adapter = adapter;
        }

        /// <summary>
        /// 非アクティブエントリの自動回収を開始する初期しきい値を設定する。
        /// </summary>
        public MotionSlotRegistryBuilder<TTargetKey, THandle, TAdapter> WithInitialSweepThreshold(int threshold)
        {
            if (threshold < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(threshold),
                    threshold,
                    "Initial sweep threshold must be at least 1."
                );
            }

            _initialSweepThreshold = threshold;
            return this;
        }

        /// <summary>
        /// コールバックからの再入置換を許容する最大深さを設定する。
        /// </summary>
        public MotionSlotRegistryBuilder<TTargetKey, THandle, TAdapter> WithMaxReentrancyDepth(int maxDepth)
        {
            if (maxDepth < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDepth),
                    maxDepth,
                    "Max reentrancy depth must be at least 1."
                );
            }

            _maxReentrancyDepth = maxDepth;
            return this;
        }

        /// <summary>
        /// 設定内容で <see cref="MotionSlotRegistry{TTargetKey, THandle, TAdapter}"/> を生成する。
        /// </summary>
        public MotionSlotRegistry<TTargetKey, THandle, TAdapter> Build()
        {
            return new MotionSlotRegistry<TTargetKey, THandle, TAdapter>(
                _adapter,
                _initialSweepThreshold,
                _maxReentrancyDepth
            );
        }
    }

    /// <summary>
    /// 対象キーと <see cref="MotionProperty"/> の組ごとに最新のモーションハンドルを 1 件保持し、
    /// 前回モーションの同期的な置き換え・対象単位制御・イベント通知を行う Pure C# レジストリ。
    /// </summary>
    /// <typeparam name="TTargetKey">対象識別子の型。</typeparam>
    /// <typeparam name="THandle">モーションハンドルの値型。</typeparam>
    /// <typeparam name="TAdapter">ハンドル操作を行う構造体アダプタ。</typeparam>
    public sealed class MotionSlotRegistry<TTargetKey, THandle, TAdapter>
        : IMotionSlotEventSource<TTargetKey, THandle>,
            IMotionSlotRegistryDiagnostics,
            IDisposable
        where TTargetKey : IEquatable<TTargetKey>
        where THandle : struct, IEquatable<THandle>
        where TAdapter : struct, IMotionHandleAdapter<THandle>
    {
        public const int DefaultInitialSweepThreshold = 64;
        public const int DefaultMaxReentrancyDepth = 16;
        private const int SweepThresholdGrowthFactor = 2;

        private readonly struct SlotKey : IEquatable<SlotKey>
        {
            public readonly TTargetKey TargetKey;
            public readonly MotionProperty Property;

            public SlotKey(TTargetKey targetKey, MotionProperty property)
            {
                TargetKey = targetKey;
                Property = property;
            }

            public bool Equals(SlotKey other)
            {
                return TargetKey.Equals(other.TargetKey) && Property.Equals(other.Property);
            }

            public override bool Equals(object? obj)
            {
                return obj is SlotKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(TargetKey, Property);
            }
        }

        private sealed class SlotWaiter
        {
            public readonly TaskCompletionSource<bool> Source;
            public CancellationTokenRegistration Registration;

            public SlotWaiter()
            {
                Source = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        private readonly TAdapter _adapter;
        private readonly int _initialSweepThreshold;
        private readonly Dictionary<SlotKey, THandle> _handles = new();
        private readonly List<SlotKey> _sweepScratch = new();
        private readonly List<SlotKey> _batchScratch = new();
        private Dictionary<SlotKey, List<SlotWaiter>>? _waiters;
        private int _sweepThreshold;
        private int _activeStopDepth;
        private long _totalRegisteredCount;
        private long _totalReplacedCount;
        private long _totalCanceledCount;
        private long _totalCompletedCount;

        /// <summary>
        /// 既定の設定で新しいレジストリを生成する。
        /// </summary>
        public MotionSlotRegistry(
            TAdapter adapter = default,
            int initialSweepThreshold = DefaultInitialSweepThreshold,
            int maxReentrancyDepth = DefaultMaxReentrancyDepth
        )
        {
            if (initialSweepThreshold < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(initialSweepThreshold),
                    initialSweepThreshold,
                    "Initial sweep threshold must be at least 1."
                );
            }

            if (maxReentrancyDepth < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxReentrancyDepth),
                    maxReentrancyDepth,
                    "Max reentrancy depth must be at least 1."
                );
            }

            _adapter = adapter;
            _initialSweepThreshold = initialSweepThreshold;
            MaxReentrancyDepth = maxReentrancyDepth;
            _sweepThreshold = initialSweepThreshold;
        }

        /// <inheritdoc />
        public int EntryCount => _handles.Count;

        /// <inheritdoc />
        public int ActiveEntryCount
        {
            get
            {
                int count = 0;
                foreach (KeyValuePair<SlotKey, THandle> pair in _handles)
                {
                    if (_adapter.IsActive(pair.Value))
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <inheritdoc />
        public int SweepThreshold => _sweepThreshold;

        /// <summary>
        /// 自動回収の初期しきい値。
        /// </summary>
        public int InitialSweepThreshold => _initialSweepThreshold;

        /// <inheritdoc />
        public int MaxReentrancyDepth { get; }

        /// <inheritdoc />
        public long TotalRegisteredCount => _totalRegisteredCount;

        /// <inheritdoc />
        public long TotalReplacedCount => _totalReplacedCount;

        /// <inheritdoc />
        public long TotalCanceledCount => _totalCanceledCount;

        /// <inheritdoc />
        public long TotalCompletedCount => _totalCompletedCount;

        /// <inheritdoc />
        public event Action<MotionSlotEvent<TTargetKey, THandle>>? MotionRegistered;

        /// <inheritdoc />
        public event Action<MotionSlotEvent<TTargetKey, THandle>>? MotionReplaced;

        /// <inheritdoc />
        public event Action<MotionSlotEvent<TTargetKey, THandle>>? MotionStopped;

        /// <inheritdoc />
        public event Action<int>? EntryCountChanged;

        /// <summary>
        /// 指定したスロットに対して前回モーションを同期的に停止し、新しいハンドルを登録する。
        /// </summary>
        /// <param name="targetKey">対象キー。</param>
        /// <param name="property">プロパティ識別子。</param>
        /// <param name="newHandle">新しく登録するハンドル。</param>
        /// <param name="behavior">前回モーションの停止方法。</param>
        /// <param name="isTargetAlive">対象が生存しているか。false の場合は既存エントリを停止・削除し、新ハンドルは登録しない。</param>
        /// <returns>新しいハンドルが登録された場合は <see langword="true"/>。</returns>
        public bool Claim(
            TTargetKey targetKey,
            MotionProperty property,
            THandle newHandle,
            ReplaceBehavior behavior = ReplaceBehavior.Cancel,
            bool isTargetAlive = true
        )
        {
            ValidateProperty(property);
            ValidateBehavior(behavior);

            var key = new SlotKey(targetKey, property);

            if (!isTargetAlive || !_adapter.IsActive(newHandle))
            {
                StopAndRemoveExisting(key, behavior, preserveHandle: default, isReplacement: false, out _);
                return false;
            }

            THandle replacedHandle = default;
            bool hadActivePrevious = false;

            if (_handles.TryGetValue(key, out THandle existing))
            {
                if (existing.Equals(newHandle))
                {
                    return true;
                }

                if (_adapter.IsActive(existing))
                {
                    hadActivePrevious = StopAndRemoveExisting(
                        key,
                        behavior,
                        preserveHandle: newHandle,
                        isReplacement: true,
                        out replacedHandle
                    );
                }
            }

            if (!isTargetAlive || !_adapter.IsActive(newHandle))
            {
                return false;
            }

            int previousCount = _handles.Count;
            _handles[key] = newHandle;
            _totalRegisteredCount++;

            if (_handles.Count != previousCount)
            {
                NotifyEntryCountChanged();
            }

            MotionRegistered?.Invoke(new MotionSlotEvent<TTargetKey, THandle>(targetKey, property, newHandle));

            if (hadActivePrevious)
            {
                _totalReplacedCount++;
                MotionStopReason reason =
                    behavior == ReplaceBehavior.Complete
                        ? MotionStopReason.ReplacedByComplete
                        : MotionStopReason.ReplacedByCancel;
                MotionReplaced?.Invoke(
                    new MotionSlotEvent<TTargetKey, THandle>(targetKey, property, newHandle, replacedHandle, reason)
                );
            }

            if (_handles.Count >= _sweepThreshold)
            {
                Sweep();
            }

            return true;
        }

        /// <summary>
        /// 指定したスロットにアクティブなモーションが登録されている場合、そのハンドルを取得する。
        /// </summary>
        public bool TryGet(TTargetKey targetKey, MotionProperty property, out THandle handle)
        {
            ValidateProperty(property);

            var key = new SlotKey(targetKey, property);
            if (_handles.TryGetValue(key, out THandle candidate) && _adapter.IsActive(candidate))
            {
                handle = candidate;
                return true;
            }

            handle = default;
            return false;
        }

        /// <summary>
        /// 指定したスロットにアクティブなモーションが登録されているかどうかを返す。
        /// </summary>
        public bool IsActive(TTargetKey targetKey, MotionProperty property)
        {
            return TryGet(targetKey, property, out _);
        }

        /// <summary>
        /// 指定した対象に紐づくアクティブなハンドルを <paramref name="destination"/> へ追加する。
        /// </summary>
        public int CopyActiveHandles(TTargetKey targetKey, List<THandle> destination)
        {
            if (destination is null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            int added = 0;
            foreach (KeyValuePair<SlotKey, THandle> pair in _handles)
            {
                if (pair.Key.TargetKey.Equals(targetKey) && _adapter.IsActive(pair.Value))
                {
                    destination.Add(pair.Value);
                    added++;
                }
            }

            return added;
        }

        /// <summary>
        /// 指定したスロットのアクティブモーションをキャンセルする。
        /// </summary>
        public bool Cancel(TTargetKey targetKey, MotionProperty property)
        {
            ValidateProperty(property);
            return StopAndRemoveExisting(
                new SlotKey(targetKey, property),
                ReplaceBehavior.Cancel,
                preserveHandle: default,
                isReplacement: false,
                out _
            );
        }

        /// <summary>
        /// 指定したスロットのアクティブモーションを完了させる。
        /// </summary>
        public bool Complete(TTargetKey targetKey, MotionProperty property)
        {
            ValidateProperty(property);
            return StopAndRemoveExisting(
                new SlotKey(targetKey, property),
                ReplaceBehavior.Complete,
                preserveHandle: default,
                isReplacement: false,
                out _
            );
        }

        /// <summary>
        /// 指定した対象に登録されている全アクティブモーションをキャンセルする。
        /// </summary>
        public int CancelAll(TTargetKey targetKey)
        {
            return StopAllForTarget(targetKey, ReplaceBehavior.Cancel);
        }

        /// <summary>
        /// 指定した対象に登録されている全アクティブモーションを完了させる。
        /// </summary>
        public int CompleteAll(TTargetKey targetKey)
        {
            return StopAllForTarget(targetKey, ReplaceBehavior.Complete);
        }

        /// <inheritdoc />
        public int CancelAll()
        {
            return StopAll(ReplaceBehavior.Cancel);
        }

        /// <inheritdoc />
        public int CompleteAll()
        {
            return StopAll(ReplaceBehavior.Complete);
        }

        /// <summary>
        /// 指定したスロットのモーションがレジストリ操作（置換・キャンセル・完了・クリア）によって
        /// 停止するまで待機する。すでに非アクティブな場合は同期的に完了した <see cref="ValueTask"/> を返す。
        /// </summary>
        public ValueTask WaitUntilSlotStoppedAsync(
            TTargetKey targetKey,
            MotionProperty property,
            CancellationToken cancellationToken = default
        )
        {
            ValidateProperty(property);

            if (!IsActive(targetKey, property))
            {
                return default;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask(Task.FromCanceled(cancellationToken));
            }

            var key = new SlotKey(targetKey, property);
            var waiter = new SlotWaiter();

            _waiters ??= new Dictionary<SlotKey, List<SlotWaiter>>();
            if (!_waiters.TryGetValue(key, out List<SlotWaiter>? list))
            {
                list = new List<SlotWaiter>();
                _waiters[key] = list;
            }

            list.Add(waiter);

            if (cancellationToken.CanBeCanceled)
            {
                waiter.Registration = cancellationToken.Register(
                    state =>
                    {
                        var pair = (KeyValuePair<SlotKey, SlotWaiter>)state!;
                        CancelWaiter(pair.Key, pair.Value, cancellationToken);
                    },
                    new KeyValuePair<SlotKey, SlotWaiter>(key, waiter)
                );
            }

            return new ValueTask(waiter.Source.Task);
        }

        /// <inheritdoc />
        public int Sweep()
        {
            _sweepScratch.Clear();
            foreach (KeyValuePair<SlotKey, THandle> pair in _handles)
            {
                if (!_adapter.IsActive(pair.Value))
                {
                    _sweepScratch.Add(pair.Key);
                }
            }

            int removed = _sweepScratch.Count;
            for (int i = 0; i < removed; i++)
            {
                SlotKey key = _sweepScratch[i];
                _handles.Remove(key);
                CompleteWaiters(key);
            }

            _sweepScratch.Clear();
            _sweepThreshold = Math.Max(_initialSweepThreshold, _handles.Count * SweepThresholdGrowthFactor);

            if (removed > 0)
            {
                NotifyEntryCountChanged();
            }

            return removed;
        }

        /// <summary>
        /// 登録エントリ・統計・待機者をすべてリセットし、しきい値を初期値へ戻す。
        /// 既存モーションのキャンセルは行わない（キャンセルしたい場合は <see cref="CancelAll()"/> または <see cref="Dispose"/> を呼ぶ）。
        /// </summary>
        public void Clear()
        {
            bool hadEntries = _handles.Count > 0;
            _handles.Clear();
            _sweepScratch.Clear();
            _batchScratch.Clear();
            _sweepThreshold = _initialSweepThreshold;
            _totalRegisteredCount = 0;
            _totalReplacedCount = 0;
            _totalCanceledCount = 0;
            _totalCompletedCount = 0;
            CompleteAllWaiters();

            if (hadEntries)
            {
                NotifyEntryCountChanged();
            }
        }

        /// <summary>
        /// 登録中の全アクティブモーションをキャンセルし、レジストリを初期化する。
        /// </summary>
        public void Dispose()
        {
            CancelAll();
            Clear();
        }

        private int StopAllForTarget(TTargetKey targetKey, ReplaceBehavior behavior)
        {
            _batchScratch.Clear();
            foreach (KeyValuePair<SlotKey, THandle> pair in _handles)
            {
                if (pair.Key.TargetKey.Equals(targetKey))
                {
                    _batchScratch.Add(pair.Key);
                }
            }

            int stopped = 0;
            // 再入で _batchScratch が書き換わらないよう、ネスト時のみローカル配列へ退避する
            if (_batchScratch.Count == 0)
            {
                return 0;
            }

            SlotKey[] keys = _batchScratch.ToArray();
            _batchScratch.Clear();
            for (int i = 0; i < keys.Length; i++)
            {
                if (StopAndRemoveExisting(keys[i], behavior, preserveHandle: default, isReplacement: false, out _))
                {
                    stopped++;
                }
            }

            return stopped;
        }

        private int StopAll(ReplaceBehavior behavior)
        {
            if (_handles.Count == 0)
            {
                return 0;
            }

            _batchScratch.Clear();
            foreach (SlotKey key in _handles.Keys)
            {
                _batchScratch.Add(key);
            }

            SlotKey[] keys = _batchScratch.ToArray();
            _batchScratch.Clear();
            int stopped = 0;
            for (int i = 0; i < keys.Length; i++)
            {
                if (StopAndRemoveExisting(keys[i], behavior, preserveHandle: default, isReplacement: false, out _))
                {
                    stopped++;
                }
            }

            return stopped;
        }

        private bool StopAndRemoveExisting(
            SlotKey key,
            ReplaceBehavior behavior,
            THandle preserveHandle,
            bool isReplacement,
            out THandle firstStoppedHandle
        )
        {
            firstStoppedHandle = default;
            bool stoppedAny = false;
            int stopCount = 0;
            bool hasPreserve = !preserveHandle.Equals(default);

            while (_handles.TryGetValue(key, out THandle current))
            {
                if (hasPreserve && current.Equals(preserveHandle))
                {
                    break;
                }

                _handles.Remove(key);
                NotifyEntryCountChanged();

                if (!_adapter.IsActive(current))
                {
                    CompleteWaiters(key);
                    break;
                }

                if (stopCount >= MaxReentrancyDepth || _activeStopDepth >= MaxReentrancyDepth)
                {
                    throw new InvalidOperationException(
                        $"Re-entrant motion replacement for property '{key.Property}' exceeded the limit of {MaxReentrancyDepth}."
                    );
                }

                if (!stoppedAny)
                {
                    firstStoppedHandle = current;
                }

                stoppedAny = true;
                stopCount++;
                _activeStopDepth++;
                try
                {
                    if (behavior == ReplaceBehavior.Complete)
                    {
                        _totalCompletedCount++;
                        _adapter.Complete(current);
                    }
                    else
                    {
                        _totalCanceledCount++;
                        _adapter.Cancel(current);
                    }
                }
                finally
                {
                    _activeStopDepth--;
                }

                MotionStopReason reason = ResolveStopReason(behavior, isReplacement);
                MotionStopped?.Invoke(
                    new MotionSlotEvent<TTargetKey, THandle>(key.TargetKey, key.Property, current, stopReason: reason)
                );
                CompleteWaiters(key);
            }

            return stoppedAny;
        }

        private static MotionStopReason ResolveStopReason(ReplaceBehavior behavior, bool isReplacement)
        {
            if (isReplacement)
            {
                return behavior == ReplaceBehavior.Complete
                    ? MotionStopReason.ReplacedByComplete
                    : MotionStopReason.ReplacedByCancel;
            }

            return behavior == ReplaceBehavior.Complete ? MotionStopReason.Completed : MotionStopReason.Canceled;
        }

        private void NotifyEntryCountChanged()
        {
            EntryCountChanged?.Invoke(_handles.Count);
        }

        private void CompleteWaiters(SlotKey key)
        {
            if (_waiters is null || !_waiters.TryGetValue(key, out List<SlotWaiter>? list))
            {
                return;
            }

            _waiters.Remove(key);
            for (int i = 0; i < list.Count; i++)
            {
                SlotWaiter waiter = list[i];
                waiter.Registration.Dispose();
                waiter.Source.TrySetResult(true);
            }
        }

        private void CompleteAllWaiters()
        {
            if (_waiters is null || _waiters.Count == 0)
            {
                return;
            }

            foreach (List<SlotWaiter> list in _waiters.Values)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    SlotWaiter waiter = list[i];
                    waiter.Registration.Dispose();
                    waiter.Source.TrySetResult(true);
                }
            }

            _waiters.Clear();
        }

        private void CancelWaiter(SlotKey key, SlotWaiter waiter, CancellationToken token)
        {
            if (_waiters is not null && _waiters.TryGetValue(key, out List<SlotWaiter>? list))
            {
                list.Remove(waiter);
                if (list.Count == 0)
                {
                    _waiters.Remove(key);
                }
            }

            waiter.Registration.Dispose();
            waiter.Source.TrySetCanceled(token);
        }

        private static void ValidateProperty(MotionProperty property)
        {
            if (!property.IsValid)
            {
                throw new ArgumentException("MotionProperty must not be default.", nameof(property));
            }
        }

        private static void ValidateBehavior(ReplaceBehavior behavior)
        {
            if (behavior != ReplaceBehavior.Cancel && behavior != ReplaceBehavior.Complete)
            {
                throw new ArgumentOutOfRangeException(nameof(behavior), behavior, "Unsupported ReplaceBehavior.");
            }
        }
    }
}
