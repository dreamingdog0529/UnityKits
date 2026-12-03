using System;
using R3;
using UnityKits.Foundation.Channels;

namespace UnityKits.Foundation.Time
{
    // チャンネル定義の入れ子の型が継承する操作対象。Time へ結び付くと操作できるようになる
    public abstract class TimeChannelNode : ChannelNodeBase, ITimeChannel
    {
        private ITimeChannelState _state;

        ITimeChannel ITimeChannel.Parent => (ITimeChannel)Parent;

        public ITimeChannelState State => _state ?? throw new InvalidOperationException($"チャンネル '{Path}' は Time へ結び付いていません");

        public ReadOnlyReactiveProperty<float> Scale => State.Scale;

        public ReadOnlyReactiveProperty<float> EffectiveScale => State.EffectiveScale;

        public ReadOnlyReactiveProperty<bool> IsPaused => State.IsPaused;

        public ReadOnlyReactiveProperty<bool> IsEffectivelyPaused => State.IsEffectivelyPaused;

        public float DeltaTime => State.DeltaTime.CurrentValue;

        public float ElapsedTime => State.ElapsedTime.CurrentValue;

        public void Pause() => State.SetPaused(true);

        public void Resume() => State.SetPaused(false);

        public void SetPaused(bool paused) => State.SetPaused(paused);

        public void SetScale(float scale) => State.SetScale(scale);

        internal void BindState(ITimeChannelState state) => _state = state;
    }
}
