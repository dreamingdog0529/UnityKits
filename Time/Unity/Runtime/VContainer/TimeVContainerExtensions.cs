using System;
using System.Collections.Generic;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Time
{
    /// <summary>
    /// <see cref="Time{TChannels}"/> を VContainer へ登録するための拡張メソッド群です。
    /// </summary>
    public static class TimeVContainerExtensions
    {
        /// <summary>
        /// <see cref="Time{TChannels}"/>、<typeparamref name="TChannels"/>、および毎フレーム更新用 <see cref="ITickable"/> を Singleton として登録します。
        /// </summary>
        /// <typeparam name="TChannels">チャネル定義型。</typeparam>
        /// <param name="builder">登録先のコンテナビルダー。</param>
        /// <param name="maxDeltaTime">1 フレームあたりに適用する非スケール経過時間の上限（秒）。既定は <see cref="float.PositiveInfinity"/>。</param>
        /// <returns>追加設定を行うためのビルダー。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="builder"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDeltaTime"/> が負数または <see cref="float.NaN"/> の場合。</exception>
        public static TimeRegistrationBuilder<TChannels> RegisterTime<TChannels>(
            this IContainerBuilder builder,
            float maxDeltaTime = float.PositiveInfinity
        )
            where TChannels : class, ITimeChannelSet, new()
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new TimeRegistrationOptions<TChannels>();
            options.SetMaxDeltaTime(maxDeltaTime);

            builder.Register(
                _ =>
                {
                    var time = new Time<TChannels>();
                    options.ApplyConfiguration(time);
                    return time;
                },
                Lifetime.Singleton
            );
            builder.Register(resolver => resolver.Resolve<Time<TChannels>>().Channels, Lifetime.Singleton);
            builder.RegisterEntryPoint(
                resolver => new TimeTickable<TChannels>(resolver.Resolve<Time<TChannels>>(), options),
                Lifetime.Singleton
            );

            return new TimeRegistrationBuilder<TChannels>(options);
        }
    }

    /// <summary>
    /// VContainer へ登録した <see cref="Time{TChannels}"/> の初期設定を行うビルダーです。
    /// </summary>
    /// <typeparam name="TChannels">チャネル定義型。</typeparam>
    public sealed class TimeRegistrationBuilder<TChannels>
        where TChannels : class, ITimeChannelSet, new()
    {
        private readonly TimeRegistrationOptions<TChannels> _options;

        internal TimeRegistrationBuilder(TimeRegistrationOptions<TChannels> options)
        {
            _options = options;
        }

        /// <summary>
        /// 毎フレーム適用する非スケール経過時間の上限（秒）を設定します。
        /// </summary>
        /// <param name="maxDeltaTime">非負の数値または <see cref="float.PositiveInfinity"/>。</param>
        /// <returns>メソッドチェーン用の自身のインスタンス。</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxDeltaTime"/> が負数または <see cref="float.NaN"/> の場合。</exception>
        /// <exception cref="InvalidOperationException"><see cref="Time{TChannels}"/> がコンテナから解決された後に呼び出された場合。</exception>
        public TimeRegistrationBuilder<TChannels> WithMaxDeltaTime(float maxDeltaTime)
        {
            _options.SetMaxDeltaTime(maxDeltaTime);
            return this;
        }

        /// <summary>
        /// <see cref="Time{TChannels}"/> の生成直後に実行する初期設定コールバックを追加します。
        /// </summary>
        /// <param name="configure">初期設定処理。</param>
        /// <returns>メソッドチェーン用の自身のインスタンス。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configure"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="InvalidOperationException"><see cref="Time{TChannels}"/> がコンテナから解決された後に呼び出された場合。</exception>
        public TimeRegistrationBuilder<TChannels> Configure(Action<Time<TChannels>> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _options.AddConfigure(configure);
            return this;
        }
    }

    internal sealed class TimeRegistrationOptions<TChannels>
        where TChannels : class, ITimeChannelSet, new()
    {
        private const float MinDeltaTime = 0f;

        private List<Action<Time<TChannels>>>? _configurers;
        private bool _applied;

        public float MaxDeltaTime { get; private set; } = float.PositiveInfinity;

        public void SetMaxDeltaTime(float maxDeltaTime)
        {
            ThrowIfApplied();
            if (float.IsNaN(maxDeltaTime) || maxDeltaTime < MinDeltaTime)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDeltaTime),
                    maxDeltaTime,
                    "Max delta time must be a non-negative number or positive infinity."
                );
            }

            MaxDeltaTime = maxDeltaTime;
        }

        public void AddConfigure(Action<Time<TChannels>> configure)
        {
            ThrowIfApplied();
            _configurers ??= new List<Action<Time<TChannels>>>(2);
            _configurers.Add(configure);
        }

        public void ApplyConfiguration(Time<TChannels> time)
        {
            _applied = true;
            var configurers = _configurers;
            _configurers = null;
            if (configurers is null)
            {
                return;
            }

            try
            {
                for (var i = 0; i < configurers.Count; i++)
                {
                    configurers[i](time);
                }
            }
            finally
            {
                configurers.Clear();
            }
        }

        private void ThrowIfApplied()
        {
            if (_applied)
            {
                throw new InvalidOperationException(
                    "Time registration options cannot be modified after Time has been resolved."
                );
            }
        }
    }
}
