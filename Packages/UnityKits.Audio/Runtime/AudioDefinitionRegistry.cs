using System;
using System.Collections.Generic;

namespace UnityKits.Audio
{
    // 音源定義のレジストリ。同じチャンネルと同じアドレスと同じ再生モデルの定義は1つだけ持ち、カタログを再読込しても既存の定義インスタンスをそのまま返す
    public sealed class AudioDefinitionRegistry
    {
        private readonly Dictionary<(IAudioChannel Channel, string Address, AudioPlaybackMode Mode), AudioDefinition> _definitions = new();

        public int Count => _definitions.Count;

        public IReadOnlyCollection<AudioDefinition> Definitions => _definitions.Values;

        public AudioDefinition Define(IAudioChannel channel, string address, AudioPlaybackMode mode, float volume = 1f, bool loop = false, TimeSpan? fadeIn = null, TimeSpan? fadeOut = null)
        {
            if (channel == null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            if (string.IsNullOrEmpty(address))
            {
                throw new ArgumentException("Address must not be empty", nameof(address));
            }

            var key = (channel, address, mode);
            if (_definitions.TryGetValue(key, out var existing))
            {
                return existing;
            }

            var definition = new AudioDefinition(channel, address, mode, volume, loop, fadeIn, fadeOut);
            _definitions.Add(key, definition);
            return definition;
        }

        public bool TryGet(IAudioChannel channel, string address, AudioPlaybackMode mode, out AudioDefinition definition)
        {
            if (channel == null || address == null)
            {
                definition = null!;
                return false;
            }

            return _definitions.TryGetValue((channel, address, mode), out definition);
        }
    }
}
