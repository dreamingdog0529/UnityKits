using System;
using System.Collections.Generic;
using R3;
using UnityKits.Foundation.Channels;

namespace UnityKits.Foundation.Time
{
    public sealed class TimeService : ITimeService, IDisposable
    {
        private readonly Dictionary<ITimeChannel, ChannelState> _channels = new();
        private readonly ReactiveProperty<bool> _isGloballyPaused = new(false);

        public ReadOnlyReactiveProperty<bool> IsGloballyPaused => _isGloballyPaused;

        public ITimeChannelState GetChannel(ITimeChannel channel) => GetOrCreate(channel);

        public float GetDeltaTime(ITimeChannel channel) => GetOrCreate(channel).DeltaTime.CurrentValue;

        public void PauseAll() => _isGloballyPaused.Value = true;

        public void ResumeAll() => _isGloballyPaused.Value = false;

        public void Tick(float unscaledDeltaTime)
        {
            ValidateTimeValue(unscaledDeltaTime, nameof(unscaledDeltaTime));
            var globallyPaused = _isGloballyPaused.CurrentValue;
            foreach (var state in SnapshotChannels())
            {
                state.Advance(unscaledDeltaTime, globallyPaused);
            }
        }

        public void StepFrame(float deltaTime)
        {
            ValidateTimeValue(deltaTime, nameof(deltaTime));
            foreach (var state in SnapshotChannels())
            {
                state.Step(deltaTime);
            }
        }

        public void Dispose()
        {
            foreach (var state in SnapshotChannels())
                state.Dispose();
            _isGloballyPaused.Dispose();
        }

        // 観測者がリアクティブプロパティの更新中にチャンネルを作っても列挙が壊れないよう、
        // 毎回スナップショットを列挙する
        private List<ChannelState> SnapshotChannels() => new(_channels.Values);

        private static void ValidateTimeValue(float value, string paramName)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
            {
                throw new ArgumentOutOfRangeException(paramName, value, "有限の0以上の値で指定してください");
            }
        }

        // 親は定義が持つため、初回アクセス時に定義から再帰的に作る
        private ChannelState GetOrCreate(ITimeChannel channel)
        {
            if (channel == null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            if (channel.Name == null)
            {
                throw new ArgumentException("名前のないチャンネルは使えません", nameof(channel));
            }

            if (_channels.TryGetValue(channel, out var state))
            {
                return state;
            }

            var parentState = channel.Parent != null ? GetOrCreate(channel.Parent) : null;
            state = new ChannelState(channel, parentState);
            _channels.Add(channel, state);
            return state;
        }

        private sealed class ChannelState : ChannelStateBase, ITimeChannelState
        {
            private readonly ReactiveProperty<float> _deltaTime = new(0f);
            private readonly ReactiveProperty<float> _elapsedTime = new(0f);

            public ChannelState(ITimeChannel channel, ChannelState parentState)
                : base(parentState)
            {
                Channel = channel;
            }

            public ITimeChannel Channel { get; }

            public ITimeChannel Parent => Channel.Parent;

            public ReadOnlyReactiveProperty<float> Scale => Amount;

            public ReadOnlyReactiveProperty<float> EffectiveScale => EffectiveAmount;

            public ReadOnlyReactiveProperty<bool> IsPaused => IsBlocked;

            public ReadOnlyReactiveProperty<bool> IsEffectivelyPaused => IsEffectivelyBlocked;

            public ReadOnlyReactiveProperty<float> DeltaTime => _deltaTime;

            public ReadOnlyReactiveProperty<float> ElapsedTime => _elapsedTime;

            public void SetScale(float scale)
            {
                ValidateTimeValue(scale, nameof(scale));
                SetAmount(scale);
            }

            public void SetPaused(bool paused) => SetBlocked(paused);

            public void Advance(float unscaledDeltaTime, bool globallyPaused)
            {
                var delta = globallyPaused ? 0f : unscaledDeltaTime * EffectiveScale.CurrentValue;
                _deltaTime.Value = delta;
                _elapsedTime.Value += delta;
            }

            public void Step(float deltaTime)
            {
                var product = 1f;
                for (var state = this; state != null; state = state.ParentState as ChannelState)
                {
                    product *= state.Amount.CurrentValue;
                }

                var delta = deltaTime * product;
                _deltaTime.Value = delta;
                _elapsedTime.Value += delta;
            }

            public override void Dispose()
            {
                _deltaTime.Dispose();
                _elapsedTime.Dispose();
                base.Dispose();
            }

            protected override float ValidateAmount(float amount)
            {
                ValidateTimeValue(amount, nameof(amount));
                return amount;
            }
        }
    }
}
