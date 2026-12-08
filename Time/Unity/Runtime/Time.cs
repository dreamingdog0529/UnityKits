using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace UnityKits.Time
{
    /// <summary>
    /// チャネル階層セット <typeparamref name="TChannels"/> を所有し、全体の時間進行・一括ポーズ・検索を管理するルートコンテナ。
    /// 本クラスは単一スレッド（ゲームのメインスレッド）からの利用を前提とする。
    /// </summary>
    /// <typeparam name="TChannels"><see cref="TimeChannelsAttribute"/> により生成されたチャネル階層セット型。</typeparam>
    public sealed class Time<TChannels>
        where TChannels : class, ITimeChannelSet, new()
    {
        private const float MinDeltaTime = 0f;

        private static readonly ReadOnlyCollection<TimeChannel> _emptyChannels = Array.AsReadOnly(
            Array.Empty<TimeChannel>()
        );

        private readonly TimeChannel[] _channels;
        private readonly TimeChannel[] _rootChannels;
        private readonly ReadOnlyCollection<TimeChannel> _allChannels;
        private readonly Dictionary<string, TimeChannel> _channelsByPath;
        private bool _isGloballyPausedExplicit;
        private int _globalPauseScopeCount;

        /// <summary>
        /// <typeparamref name="TChannels"/> のインスタンスを生成し、チャネル階層を検証・初期化する。
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// ルートチャネル配列や子チャネルに <see langword="null"/> が含まれる場合、親子関係が不整合な場合、
        /// またはチャネルパスが重複している場合にスローされる。
        /// </exception>
        public Time()
        {
            Channels = new TChannels();
            var roots = Channels.GetRootChannels()
                ?? throw new InvalidOperationException(
                    $"Channel set '{typeof(TChannels).FullName}' returned null root channels."
                );
            _rootChannels = roots;

            var flattened = new List<TimeChannel>(roots.Length);
            var byPath = new Dictionary<string, TimeChannel>(roots.Length, StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < roots.Length; i++)
            {
                var root = roots[i];
                if (root is null)
                {
                    throw new InvalidOperationException(
                        $"Channel set '{typeof(TChannels).FullName}' contains a null root channel."
                    );
                }

                CollectChannel(root, expectedParent: null, flattened, byPath);
            }

            for (var i = 0; i < roots.Length; i++)
            {
                roots[i].InitializeEffectiveState();
            }

            _channels = flattened.Count == 0 ? Array.Empty<TimeChannel>() : flattened.ToArray();
            _allChannels = _channels.Length == 0 ? _emptyChannels : Array.AsReadOnly(_channels);
            _channelsByPath = byPath;
        }

        /// <summary>
        /// 型付きチャネル階層セットを取得する。
        /// </summary>
        public TChannels Channels { get; }

        /// <summary>
        /// 全チャネルをトポロジカル順（親が子より先）に並べた読み取り専用一覧を取得する。
        /// </summary>
        public IReadOnlyList<TimeChannel> AllChannels => _allChannels;

        /// <summary>
        /// 全体ポーズが有効かどうかを取得または設定する。
        /// 明示的なポーズ設定、またはアクティブな <see cref="PauseAllScope"/> が1つ以上存在する場合に <see langword="true"/> となる。
        /// </summary>
        public bool IsGloballyPaused
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _isGloballyPausedExplicit || _globalPauseScopeCount > 0;
            set
            {
                var wasPaused = IsGloballyPaused;
                _isGloballyPausedExplicit = value;
                NotifyGlobalPauseChangeIfNeeded(wasPaused);
            }
        }

        /// <summary>
        /// <see cref="IsGloballyPaused"/> の値が変化したときに発火するイベント。
        /// </summary>
        public event Action<bool>? IsGloballyPausedChanged;

        /// <summary>
        /// ドット区切りの完全パス（大文字小文字を区別しない）からチャネルを検索する。
        /// </summary>
        /// <param name="path">検索するチャネルの完全パス。</param>
        /// <param name="channel">見つかったチャネル。見つからない場合は <see langword="null"/>。</param>
        /// <returns>チャネルが見つかった場合は <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
        public bool TryGetChannel(string path, [NotNullWhen(true)] out TimeChannel? channel)
        {
            if (string.IsNullOrEmpty(path))
            {
                channel = null;
                return false;
            }

            return _channelsByPath.TryGetValue(path, out channel);
        }

        /// <summary>
        /// 全体の明示的ポーズを有効にする。
        /// </summary>
        public void PauseAll()
        {
            IsGloballyPaused = true;
        }

        /// <summary>
        /// 全体の明示的ポーズを解除する。アクティブな <see cref="PauseAllScope"/> が残っている場合はポーズ状態が維持される。
        /// </summary>
        public void ResumeAll()
        {
            IsGloballyPaused = false;
        }

        /// <summary>
        /// 全体の明示的ポーズおよび全チャネルの明示的な倍率（1.0）・ポーズ状態を初期化する。
        /// アクティブなスコープ（<see cref="PauseAllScope"/> / <see cref="TimeChannel.PauseScope"/> / <see cref="TimeChannel.ScaleScope"/>）
        /// および各チャネルの <see cref="TimeChannel.ElapsedTime"/> は維持される。
        /// </summary>
        public void ResetAll()
        {
            var wasGloballyPaused = IsGloballyPaused;
            _isGloballyPausedExplicit = false;
            var isNowGloballyPaused = IsGloballyPaused;
            var globalPauseChanged = wasGloballyPaused != isNowGloballyPaused;

            var channels = _channels;
            for (var i = 0; i < channels.Length; i++)
            {
                channels[i].ResetLocalState();
            }

            var roots = _rootChannels;
            for (var i = 0; i < roots.Length; i++)
            {
                roots[i].UpdateSubtreeStateAfterReset(TimeChannel.DefaultScale, isNowGloballyPaused, isRoot: true);
            }

            Exception? firstException = null;
            List<Exception>? additionalExceptions = null;

            if (globalPauseChanged)
            {
                TimeChannel.TryInvoke(
                    IsGloballyPausedChanged,
                    IsGloballyPaused,
                    ref firstException,
                    ref additionalExceptions
                );
            }

            for (var i = 0; i < roots.Length; i++)
            {
                roots[i].FlushPendingNotifications(ref firstException, ref additionalExceptions);
            }

            TimeChannel.ThrowIfExceptions(firstException, additionalExceptions);
        }

        /// <summary>
        /// 参照カウント付きの全体ポーズスコープを開始する。戻り値を <see cref="IDisposable.Dispose"/> すると解除される。
        /// 通知中に例外が発生した場合はスコープをロールバックして再スローする。
        /// </summary>
        /// <returns>スコープを解除するための <see cref="IDisposable"/> ハンドル。</returns>
        public IDisposable PauseAllScope()
        {
            var wasPaused = IsGloballyPaused;
            _globalPauseScopeCount++;
            try
            {
                NotifyGlobalPauseChangeIfNeeded(wasPaused);
            }
            catch (Exception ex)
            {
                var rollbackWasPaused = IsGloballyPaused;
                _globalPauseScopeCount--;
                try
                {
                    NotifyGlobalPauseChangeIfNeeded(rollbackWasPaused);
                }
                catch (Exception rollbackEx)
                {
                    throw TimeChannel.CombineExceptions(ex, rollbackEx);
                }

                ExceptionDispatchInfo.Capture(ex).Throw();
            }

            return new GlobalPauseScopeHandle(this);
        }

        /// <summary>
        /// 非スケーリング経過時間を用いて全チャネルを1フレーム進行させる。ポーズ中のチャネルは 0 秒進行する。
        /// </summary>
        /// <param name="unscaledDeltaTime">非負の有限な経過時間（秒）。</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="unscaledDeltaTime"/> が負数、<see cref="float.NaN"/>、または無限大の場合。</exception>
        public void Tick(float unscaledDeltaTime)
        {
            if (!(unscaledDeltaTime >= MinDeltaTime && unscaledDeltaTime < float.PositiveInfinity))
            {
                throw CreateInvalidDeltaTimeException(unscaledDeltaTime);
            }

            var channels = _channels;
            for (var i = 0; i < channels.Length; i++)
            {
                channels[i].Advance(unscaledDeltaTime);
            }
        }

        /// <summary>
        /// ポーズおよび全体ポーズを無視し、各チャネルの非ポーズ実効倍率を用いて全チャネルを1フレーム進行させる。
        /// </summary>
        /// <param name="unscaledDeltaTime">非負の有限な経過時間（秒）。</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="unscaledDeltaTime"/> が負数、<see cref="float.NaN"/>、または無限大の場合。</exception>
        public void StepFrame(float unscaledDeltaTime)
        {
            if (!(unscaledDeltaTime >= MinDeltaTime && unscaledDeltaTime < float.PositiveInfinity))
            {
                throw CreateInvalidDeltaTimeException(unscaledDeltaTime);
            }

            var channels = _channels;
            for (var i = 0; i < channels.Length; i++)
            {
                channels[i].Step(unscaledDeltaTime);
            }
        }

        private void ReleaseGlobalPauseScope()
        {
            var wasPaused = IsGloballyPaused;
            _globalPauseScopeCount--;
            NotifyGlobalPauseChangeIfNeeded(wasPaused);
        }

        private void NotifyGlobalPauseChangeIfNeeded(bool wasPaused)
        {
            var isNowPaused = IsGloballyPaused;
            if (wasPaused == isNowPaused)
            {
                return;
            }

            var roots = _rootChannels;
            for (var i = 0; i < roots.Length; i++)
            {
                roots[i].UpdateGlobalPausedState(isNowPaused);
            }

            Exception? firstException = null;
            List<Exception>? additionalExceptions = null;

            TimeChannel.TryInvoke(
                IsGloballyPausedChanged,
                IsGloballyPaused,
                ref firstException,
                ref additionalExceptions
            );

            for (var i = 0; i < roots.Length; i++)
            {
                roots[i].FlushPendingNotifications(ref firstException, ref additionalExceptions);
            }

            TimeChannel.ThrowIfExceptions(firstException, additionalExceptions);
        }

        private static void CollectChannel(
            TimeChannel channel,
            TimeChannel? expectedParent,
            List<TimeChannel> flattened,
            Dictionary<string, TimeChannel> byPath
        )
        {
            if (!ReferenceEquals(channel.Parent, expectedParent))
            {
                throw new InvalidOperationException(
                    expectedParent is null
                        ? $"Root channel '{channel.Path}' on '{typeof(TChannels).FullName}' must not have a parent."
                        : $"Child channel '{channel.Path}' on '{typeof(TChannels).FullName}' has mismatched parent."
                );
            }

            channel.MarkAttached();

            if (byPath.ContainsKey(channel.Path))
            {
                throw new InvalidOperationException(
                    $"Duplicate channel path '{channel.Path}' on '{typeof(TChannels).FullName}'."
                );
            }

            byPath.Add(channel.Path, channel);
            flattened.Add(channel);

            var children = channel.ChildArray;
            for (var i = 0; i < children.Length; i++)
            {
                var child = children[i];
                if (child is null)
                {
                    throw new InvalidOperationException(
                        $"Channel '{channel.Path}' on '{typeof(TChannels).FullName}' contains a null child channel."
                    );
                }

                CollectChannel(child, expectedParent: channel, flattened, byPath);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ArgumentOutOfRangeException CreateInvalidDeltaTimeException(float unscaledDeltaTime)
        {
            return new ArgumentOutOfRangeException(
                nameof(unscaledDeltaTime),
                unscaledDeltaTime,
                "Delta time must be a non-negative finite number."
            );
        }

        private sealed class GlobalPauseScopeHandle : IDisposable
        {
            private Time<TChannels>? _time;

            public GlobalPauseScopeHandle(Time<TChannels> time)
            {
                _time = time;
            }

            public void Dispose()
            {
                var time = Interlocked.Exchange(ref _time, null);
                time?.ReleaseGlobalPauseScope();
            }
        }
    }
}
