using UnityKits.Foundation.Channels;

namespace UnityKits.Foundation.Time
{
    // チャンネルの共通契約。Time 側はこれだけを受け取る
    public interface ITimeChannel : IChannel
    {
        new string Name { get; }

        new string Path { get; }

        new ITimeChannel Parent { get; }
    }
}
