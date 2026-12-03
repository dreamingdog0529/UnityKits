using System;
using R3;

namespace UnityKits.Audio
{
    // チャンネル定義の入れ子の型が継承する操作対象。名前と完全パスと親は結び付け時に決まる。Audio へ結び付くと操作できるようになる
    public abstract partial class AudioChannelNode : IAudioChannel
    {
        private string _name = null!;
        private string _path = null!;
        private IAudioChannelState _state = null!;

        public string Name => _name ?? GetType().Name;

        public string Path => _path ?? Name;

        public IAudioChannel Parent { get; private set; } = null!;

        public bool IsBound => Parent != null || _path != null;

        // 木の結び付け専用。利用側が呼ぶものではない
        public void BindIdentity(string name, string path, IAudioChannel parent)
        {
            _name = name;
            _path = path;
            Parent = parent;
        }

        // Stream チャンネルの切り替えで使う既定のクロスフェード時間。チャンネル宣言で上書きできる。定義側にフェードが指定された場合はそちらが優先される
        public virtual TimeSpan DefaultCrossfadeDuration => TimeSpan.Zero;

        public IAudioChannelState State => _state ?? throw new InvalidOperationException($"チャンネル {Path} は Audio へ結び付いていません");

        public ReadOnlyReactiveProperty<float> Volume => State.Volume;

        public ReadOnlyReactiveProperty<float> EffectiveVolume => State.EffectiveVolume;

        public ReadOnlyReactiveProperty<bool> IsMuted => State.IsMuted;

        public ReadOnlyReactiveProperty<bool> IsEffectivelyMuted => State.IsEffectivelyMuted;

        public void SetVolume(float volume) => State.SetVolume(volume);

        public void Mute() => State.SetMuted(true);

        public void Unmute() => State.SetMuted(false);

        public void SetMuted(bool muted) => State.SetMuted(muted);

        internal void BindState(IAudioChannelState state) => _state = state;
    }
}
