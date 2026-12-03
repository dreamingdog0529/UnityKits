using UnityKits.Foundation.Channels;

namespace UnityKits.Audio
{
    // チャンネルの共通契約。Audio 側はこれだけを受け取る
    public interface IAudioChannel : IChannel
    {
        new string Name { get; }

        new string Path { get; }

        new IAudioChannel Parent { get; }
    }
}
