using System;
using R3;
using UnityKits.Foundation.Channels;

namespace UnityKits.Audio
{
    // チャンネルごとの音量とミュートの状態。実効音量は祖先の音量の積で、実効ミュートは親子の論理和である
    public sealed class AudioChannelState : ChannelStateBase, IAudioChannelState
    {
        public AudioChannelState(IAudioChannel channel, AudioChannelState parentState)
            : base(parentState)
        {
            Channel = channel ?? throw new ArgumentNullException(nameof(channel));
        }

        public IAudioChannel Channel { get; }

        public IAudioChannel Parent => Channel.Parent;

        public ReadOnlyReactiveProperty<float> Volume => Amount;

        public ReadOnlyReactiveProperty<float> EffectiveVolume => EffectiveAmount;

        public ReadOnlyReactiveProperty<bool> IsMuted => IsBlocked;

        public ReadOnlyReactiveProperty<bool> IsEffectivelyMuted => IsEffectivelyBlocked;

        public void SetVolume(float volume) => SetAmount(volume);

        public void SetMuted(bool muted) => SetBlocked(muted);

        protected override float ValidateAmount(float amount)
        {
            if (float.IsNaN(amount) || float.IsInfinity(amount))
            {
                throw new ArgumentOutOfRangeException(nameof(amount), amount, "有限の値で指定してください");
            }

            if (amount < 0f)
            {
                return 0f;
            }

            if (amount > 1f)
            {
                return 1f;
            }

            return amount;
        }
    }
}
