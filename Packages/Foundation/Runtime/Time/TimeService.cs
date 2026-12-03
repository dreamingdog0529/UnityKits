using System;
using System.Collections.Generic;
using R3;

namespace UnityKits.Foundation.Time
{
    public sealed class TimeService : ITimeService, IDisposable
    {
        private readonly Dictionary<ITimeChannel, ChannelState> _channels = new();

        // 観測者がリアクティブプロパティの更新中にチャンネルを作っても列挙が壊れないよう、列挙は開始時点の配列で行う。
        // 配列の作り直しはチャンネル生成時だけにし、毎フレームの割り当てはしない
        private ChannelState[] _channelSnapshot = Array.Empty<ChannelState>();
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
            var snapshot = _channelSnapshot;
            for (var i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Advance(unscaledDeltaTime, globallyPaused);
            }
        }

        public void StepFrame(float deltaTime)
        {
            ValidateTimeValue(deltaTime, nameof(deltaTime));
            var snapshot = _channelSnapshot;
            for (var i = 0; i < snapshot.Length; i++)
            {
                snapshot[i].Step(deltaTime);
            }
        }

        public void Dispose()
        {
            var snapshot = _channelSnapshot;
            for (var i = 0; i < snapshot.Length; i++)
                snapshot[i].Dispose();
            _isGloballyPaused.Dispose();
        }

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
            var snapshot = new ChannelState[_channels.Count];
            _channels.Values.CopyTo(snapshot, 0);
            _channelSnapshot = snapshot;
            return state;
        }

        // 自分の倍率と停止の状態を持ち、親の実効値を購読して実効値を再計算する。
        // 実効倍率は祖先の倍率の積で、停止が立った段から下は倍率が 0 になる。実効の停止は親子の論理和である
        private sealed class ChannelState : ITimeChannelState, IDisposable
        {
            private readonly List<IDisposable> _subscriptions = new();
            private readonly ReactiveProperty<float> _scale = new(1f);
            private readonly ReactiveProperty<bool> _isPaused = new(false);
            private readonly ReactiveProperty<float> _effectiveScale;
            private readonly ReactiveProperty<bool> _isEffectivelyPaused;
            private readonly ReactiveProperty<float> _deltaTime = new(0f);
            private readonly ReactiveProperty<float> _elapsedTime = new(0f);

            public ChannelState(ITimeChannel channel, ChannelState parentState)
            {
                Channel = channel;
                ParentState = parentState;

                _effectiveScale = new ReactiveProperty<float>(ComputeEffectiveScale());
                _isEffectivelyPaused = new ReactiveProperty<bool>(ComputeEffectivelyPaused());
                _subscriptions.Add(_scale.Subscribe(_ => RefreshEffectiveScale()));
                _subscriptions.Add(_isPaused.Subscribe(_ => RefreshEffectiveScale()));
                _subscriptions.Add(_isPaused.Subscribe(_ => RefreshEffectivelyPaused()));
                if (parentState != null)
                {
                    _subscriptions.Add(parentState.EffectiveScale.Subscribe(_ => RefreshEffectiveScale()));
                    _subscriptions.Add(parentState.IsEffectivelyPaused.Subscribe(_ => RefreshEffectivelyPaused()));
                }
            }

            public ITimeChannel Channel { get; }

            public ChannelState ParentState { get; }

            public ITimeChannel Parent => Channel.Parent;

            public ReadOnlyReactiveProperty<float> Scale => _scale;

            public ReadOnlyReactiveProperty<float> EffectiveScale => _effectiveScale;

            public ReadOnlyReactiveProperty<bool> IsPaused => _isPaused;

            public ReadOnlyReactiveProperty<bool> IsEffectivelyPaused => _isEffectivelyPaused;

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
                var delta = globallyPaused ? 0f : unscaledDeltaTime * EffectiveScale.CurrentValue;
                _deltaTime.Value = delta;
                _elapsedTime.Value += delta;
            }

            public void Step(float deltaTime)
            {
                var product = 1f;
                for (var state = this; state != null; state = state.ParentState)
                {
                    product *= state.Scale.CurrentValue;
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
                _isEffectivelyPaused.Dispose();
                _deltaTime.Dispose();
                _elapsedTime.Dispose();
            }

            private float ComputeEffectiveScale()
            {
                var own = _isPaused.CurrentValue ? 0f : _scale.CurrentValue;
                return ParentState == null ? own : own * ParentState.EffectiveScale.CurrentValue;
            }

            private void RefreshEffectiveScale() => _effectiveScale.Value = ComputeEffectiveScale();

            private bool ComputeEffectivelyPaused() => _isPaused.CurrentValue || (ParentState != null && ParentState.IsEffectivelyPaused.CurrentValue);

            private void RefreshEffectivelyPaused() => _isEffectivelyPaused.Value = ComputeEffectivelyPaused();
        }
    }
}
