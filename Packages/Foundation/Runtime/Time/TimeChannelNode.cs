using System;
using R3;

namespace UnityKits.Foundation.Time
{
    // チャンネル定義の入れ子の型が継承する操作対象。名前と完全パスと親は結び付け時に決まる。Time へ結び付くと操作できるようになる
    public abstract class TimeChannelNode : ITimeChannel
    {
        private string _name;
        private string _path;
        private ITimeChannelState _state;

        public string Name => _name ?? GetType().Name;

        public string Path => _path ?? Name;

        public ITimeChannel Parent { get; private set; }

        public bool IsBound => Parent != null || _path != null;

        // 木の結び付け専用。利用側が呼ぶものではない
        public void BindIdentity(string name, string path, ITimeChannel parent)
        {
            _name = name;
            _path = path;
            Parent = parent;
        }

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
