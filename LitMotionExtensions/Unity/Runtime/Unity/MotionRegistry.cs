using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LitMotion;
using UnityEngine;

namespace UnityKits.LitMotionExtensions
{
    /// <summary>
    /// <see cref="MotionRegistry"/> の構築用 Fluent ビルダー。
    /// </summary>
    public sealed class MotionRegistryBuilder
    {
        private int _initialSweepThreshold = MotionSlotRegistry<
            EntityId,
            MotionHandle,
            LitMotionHandleAdapter
        >.DefaultInitialSweepThreshold;
        private int _maxReentrancyDepth = MotionSlotRegistry<
            EntityId,
            MotionHandle,
            LitMotionHandleAdapter
        >.DefaultMaxReentrancyDepth;

        internal MotionRegistryBuilder() { }

        /// <summary>
        /// 非アクティブエントリの自動回収を開始する初期しきい値を設定する。
        /// </summary>
        public MotionRegistryBuilder WithInitialSweepThreshold(int threshold)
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
        public MotionRegistryBuilder WithMaxReentrancyDepth(int maxDepth)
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
        /// 設定内容で <see cref="MotionRegistry"/> を生成する。
        /// </summary>
        public MotionRegistry Build()
        {
            return new MotionRegistry(_initialSweepThreshold, _maxReentrancyDepth);
        }
    }

    /// <summary>
    /// Unity の <see cref="UnityEngine.Object"/> と LitMotion の <see cref="MotionHandle"/> を扱うレジストリ。
    /// 既定の共有インスタンス <see cref="Default"/> に加え、DI や画面スコープ向けに独立インスタンスも生成できる。
    /// </summary>
    public sealed partial class MotionRegistry
        : IMotionSlotEventSource<EntityId, MotionHandle>,
            IMotionSlotRegistryDiagnostics,
            IDisposable
    {
        private readonly MotionSlotRegistry<EntityId, MotionHandle, LitMotionHandleAdapter> _inner;
        private readonly List<MotionHandle> _waitScratch = new();

        /// <summary>
        /// 既定の共有レジストリ。プレイモード開始時の <see cref="RuntimeInitializeLoadType.SubsystemRegistration"/> で初期化される。
        /// </summary>
        public static MotionRegistry Default { get; } = new();

        /// <summary>
        /// Fluent ビルダーを開始して新しい <see cref="MotionRegistry"/> を構成する。
        /// </summary>
        public static MotionRegistryBuilder Create()
        {
            return new MotionRegistryBuilder();
        }

        /// <summary>
        /// 新しい <see cref="MotionRegistry"/> を生成する。
        /// </summary>
        public MotionRegistry(
            int initialSweepThreshold =
                MotionSlotRegistry<EntityId, MotionHandle, LitMotionHandleAdapter>.DefaultInitialSweepThreshold,
            int maxReentrancyDepth =
                MotionSlotRegistry<EntityId, MotionHandle, LitMotionHandleAdapter>.DefaultMaxReentrancyDepth
        )
        {
            _inner = new MotionSlotRegistry<EntityId, MotionHandle, LitMotionHandleAdapter>(
                default,
                initialSweepThreshold,
                maxReentrancyDepth
            );
        }

        /// <inheritdoc />
        public int EntryCount => _inner.EntryCount;

        /// <inheritdoc />
        public int ActiveEntryCount => _inner.ActiveEntryCount;

        /// <inheritdoc />
        public int SweepThreshold => _inner.SweepThreshold;

        /// <summary>
        /// 自動回収の初期しきい値。
        /// </summary>
        public int InitialSweepThreshold => _inner.InitialSweepThreshold;

        /// <inheritdoc />
        public int MaxReentrancyDepth => _inner.MaxReentrancyDepth;

        /// <inheritdoc />
        public long TotalRegisteredCount => _inner.TotalRegisteredCount;

        /// <inheritdoc />
        public long TotalReplacedCount => _inner.TotalReplacedCount;

        /// <inheritdoc />
        public long TotalCanceledCount => _inner.TotalCanceledCount;

        /// <inheritdoc />
        public long TotalCompletedCount => _inner.TotalCompletedCount;

        /// <inheritdoc />
        public event Action<MotionSlotEvent<EntityId, MotionHandle>>? MotionRegistered
        {
            add => _inner.MotionRegistered += value;
            remove => _inner.MotionRegistered -= value;
        }

        /// <inheritdoc />
        public event Action<MotionSlotEvent<EntityId, MotionHandle>>? MotionReplaced
        {
            add => _inner.MotionReplaced += value;
            remove => _inner.MotionReplaced -= value;
        }

        /// <inheritdoc />
        public event Action<MotionSlotEvent<EntityId, MotionHandle>>? MotionStopped
        {
            add => _inner.MotionStopped += value;
            remove => _inner.MotionStopped -= value;
        }

        /// <inheritdoc />
        public event Action<int>? EntryCountChanged
        {
            add => _inner.EntryCountChanged += value;
            remove => _inner.EntryCountChanged -= value;
        }

        /// <summary>
        /// 指定した対象とプロパティに登録されている前回モーションを停止し、新しいハンドルを登録する。
        /// </summary>
        public bool Claim(
            UnityEngine.Object target,
            MotionProperty property,
            MotionHandle newHandle,
            ReplaceBehavior behavior = ReplaceBehavior.Cancel
        )
        {
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            return _inner.Claim(target.GetEntityId(), property, newHandle, behavior, isTargetAlive: (bool)target);
        }

        /// <summary>
        /// 特定の対象に対する操作を Fluent に行うための値型スコープを返す（ゼロアロケーション）。
        /// </summary>
        public MotionTargetScope ForTarget(UnityEngine.Object target)
        {
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            return new MotionTargetScope(this, target);
        }

        /// <summary>
        /// 指定した対象とプロパティにアクティブなモーションが登録されている場合、そのハンドルを取得する。
        /// </summary>
        public bool TryGet(UnityEngine.Object target, MotionProperty property, out MotionHandle handle)
        {
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            return _inner.TryGet(target.GetEntityId(), property, out handle);
        }

        /// <summary>
        /// 指定した対象とプロパティにアクティブなモーションが登録されているかどうかを返す。
        /// </summary>
        public bool IsActive(UnityEngine.Object target, MotionProperty property)
        {
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            return _inner.IsActive(target.GetEntityId(), property);
        }

        /// <summary>
        /// 指定した対象とプロパティのアクティブモーションをキャンセルする。
        /// </summary>
        public bool Cancel(UnityEngine.Object target, MotionProperty property)
        {
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            return _inner.Cancel(target.GetEntityId(), property);
        }

        /// <summary>
        /// 指定した対象とプロパティのアクティブモーションを完了させる。
        /// </summary>
        public bool Complete(UnityEngine.Object target, MotionProperty property)
        {
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            return _inner.Complete(target.GetEntityId(), property);
        }

        /// <summary>
        /// 指定した対象に登録されている全アクティブモーションをキャンセルする。
        /// </summary>
        public int CancelAll(UnityEngine.Object target)
        {
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            return _inner.CancelAll(target.GetEntityId());
        }

        /// <summary>
        /// 指定した対象に登録されている全アクティブモーションを完了させる。
        /// </summary>
        public int CompleteAll(UnityEngine.Object target)
        {
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            return _inner.CompleteAll(target.GetEntityId());
        }

        /// <inheritdoc />
        public int CancelAll()
        {
            return _inner.CancelAll();
        }

        /// <inheritdoc />
        public int CompleteAll()
        {
            return _inner.CompleteAll();
        }

        /// <summary>
        /// 指定した対象とプロパティに登録されているアクティブモーションの終了を <see cref="ValueTask"/> で待機する。
        /// 登録されていないか非アクティブな場合は同期的に完了する。
        /// </summary>
        public ValueTask WaitAsync(
            UnityEngine.Object target,
            MotionProperty property,
            CancellationToken cancellationToken = default
        )
        {
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (!_inner.TryGet(target.GetEntityId(), property, out MotionHandle handle))
            {
                return default;
            }

            return handle.ToValueTask(cancellationToken);
        }

        /// <summary>
        /// 指定した対象に登録されている現在の全アクティブモーションの終了を <see cref="ValueTask"/> で待機する。
        /// アクティブなモーションがない場合は同期的に完了する。
        /// </summary>
        public ValueTask WaitAllAsync(UnityEngine.Object target, CancellationToken cancellationToken = default)
        {
            if (ReferenceEquals(target, null))
            {
                throw new ArgumentNullException(nameof(target));
            }

            _waitScratch.Clear();
            int count = _inner.CopyActiveHandles(target.GetEntityId(), _waitScratch);
            if (count == 0)
            {
                return default;
            }

            if (count == 1)
            {
                MotionHandle single = _waitScratch[0];
                _waitScratch.Clear();
                return single.ToValueTask(cancellationToken);
            }

            MotionHandle[] handles = _waitScratch.ToArray();
            _waitScratch.Clear();
            return AwaitAllAsync(handles, cancellationToken);
        }

        /// <inheritdoc />
        public int Sweep()
        {
            return _inner.Sweep();
        }

        /// <summary>
        /// レジストリのエントリと統計を初期化する。
        /// </summary>
        public void Clear()
        {
            _inner.Clear();
        }

        /// <summary>
        /// 登録中の全アクティブモーションをキャンセルし、レジストリを初期化する。
        /// </summary>
        public void Dispose()
        {
            _inner.Dispose();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        [OnExitingPlayMode]
        private static void ResetDefaultOnSubsystemRegistration()
        {
            Default.Clear();
        }

        private static async ValueTask AwaitAllAsync(MotionHandle[] handles, CancellationToken cancellationToken)
        {
            for (int i = 0; i < handles.Length; i++)
            {
                if (handles[i].IsActive())
                {
                    await handles[i].ToValueTask(cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }
}
