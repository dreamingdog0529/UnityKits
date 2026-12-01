using System;
using System.Collections.Generic;
using R3;

namespace UnityKits.Time
{
    /// <inheritdoc cref="ITimeService"/>
    public sealed class TimeService : ITimeService, IDisposable
    {
        private readonly Dictionary<TimeChannel, ChannelState> _channels = new();
        private readonly ReactiveProperty<bool> _isGloballyPaused = new(false);

        public ReadOnlyReactiveProperty<bool> IsGloballyPaused => _isGloballyPaused;

        public ITimeChannelState GetChannel(TimeChannel channel) =>
            GetOrCreate(channel, null, null);

        public ITimeChannelState CreateChannel(TimeChannel channel, TimeChannel parent)
        {
            ValidateName(channel, nameof(channel));
            ValidateName(parent, nameof(parent));
            if (channel == parent)
            {
                throw new ArgumentException("自分自身を親にはできません", nameof(parent));
            }

            if (_channels.TryGetValue(channel, out var existing))
            {
                if (existing.Parent != parent)
                {
                    throw new InvalidOperationException(
                        $"チャンネル '{channel}' の親は作成時に決まっていて、後から変えられません"
                    );
                }

                return existing;
            }

            var parentState = GetOrCreate(parent, null, null);

            // 親の祖先に自分が含まれていると循環になるので、作成時点で防ぐ
            for (var ancestor = parentState; ancestor != null; ancestor = ancestor.ParentState)
            {
                if (ancestor.Channel == channel)
                {
                    throw new InvalidOperationException(
                        $"チャンネル '{channel}' の子孫を親にすることはできません（循環します）"
                    );
                }
            }

            return GetOrCreate(channel, parent, parentState);
        }

        public float GetDeltaTime(TimeChannel channel) =>
            GetOrCreate(channel, null, null).DeltaTime.CurrentValue;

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
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    "有限の0以上の値で指定してください"
                );
            }
        }

        private ChannelState GetOrCreate(
            TimeChannel channel,
            TimeChannel? parent,
            ChannelState parentState
        )
        {
            ValidateName(channel, nameof(channel));

            if (!_channels.TryGetValue(channel, out var state))
            {
                state = new ChannelState(channel, parent, parentState);
                _channels.Add(channel, state);
            }

            return state;
        }

        private static void ValidateName(TimeChannel channel, string paramName)
        {
            if (channel.Name == null)
            {
                throw new ArgumentException("名前のないチャンネルは使えません", paramName);
            }
        }

        private sealed class ChannelState : ITimeChannelState, IDisposable
        {
            private readonly List<IDisposable> _subscriptions = new();
            private readonly ReactiveProperty<float> _scale = new(1f);
            private readonly ReactiveProperty<bool> _isPaused = new(false);
            private readonly ReactiveProperty<float> _effectiveScale;
            private readonly ReactiveProperty<float> _deltaTime = new(0f);
            private readonly ReactiveProperty<float> _elapsedTime = new(0f);

            public ChannelState(TimeChannel channel, TimeChannel? parent, ChannelState parentState)
            {
                Channel = channel;
                Parent = parent;
                ParentState = parentState;

                _effectiveScale = new ReactiveProperty<float>(ComputeEffectiveScale());
                _subscriptions.Add(_scale.Subscribe(_ => RefreshEffectiveScale()));
                _subscriptions.Add(_isPaused.Subscribe(_ => RefreshEffectiveScale()));
                if (parentState != null)
                {
                    _subscriptions.Add(
                        parentState.EffectiveScale.Subscribe(_ => RefreshEffectiveScale())
                    );
                }
            }

            public TimeChannel Channel { get; }

            public TimeChannel? Parent { get; }

            public ChannelState ParentState { get; }

            public ReadOnlyReactiveProperty<float> Scale => _scale;

            public ReadOnlyReactiveProperty<float> EffectiveScale => _effectiveScale;

            public ReadOnlyReactiveProperty<bool> IsPaused => _isPaused;

            public ReadOnlyReactiveProperty<float> DeltaTime => _deltaTime;

            public ReadOnlyReactiveProperty<float> ElapsedTime => _elapsedTime;

            public void SetScale(float scale)
            {
                ValidateTimeValue(scale, nameof(scale));
                _scale.Value = scale;
            }

            public void SetPaused(bool paused) => _isPaused.Value = paused;

            public void Advance(float unscaledDeltaTime, bool globallyPaused)
            {
                var delta = globallyPaused ? 0f : unscaledDeltaTime * _effectiveScale.CurrentValue;
                _deltaTime.Value = delta;
                _elapsedTime.Value += delta;
            }

            public void Step(float deltaTime)
            {
                // 停止は無視するので、実効倍率ではなく倍率だけの掛け算で進める
                var product = 1f;
                for (var state = this; state != null; state = state.ParentState)
                {
                    product *= state._scale.CurrentValue;
                }

                var delta = deltaTime * product;
                _deltaTime.Value = delta;
                _elapsedTime.Value += delta;
            }

            public void Dispose()
            {
                foreach (var subscription in _subscriptions)
                    subscription.Dispose();
                _scale.Dispose();
                _isPaused.Dispose();
                _effectiveScale.Dispose();
                _deltaTime.Dispose();
                _elapsedTime.Dispose();
            }

            private float ComputeEffectiveScale()
            {
                var own = _isPaused.CurrentValue ? 0f : _scale.CurrentValue;
                return ParentState == null ? own : own * ParentState.EffectiveScale.CurrentValue;
            }

            private void RefreshEffectiveScale() => _effectiveScale.Value = ComputeEffectiveScale();
        }
    }
}
