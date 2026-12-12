using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Audio.Godot
{
    /// <summary>
    /// アドレスから Godot の音声ストリームを非同期で読み込む境界。
    /// </summary>
    public interface IGodotAudioStreamLoader
    {
        /// <summary>
        /// 指定したアドレスに対応する音声ストリームのリースを読み込む。
        /// </summary>
        ValueTask<GodotAudioStreamLease> LoadAsync(string address, CancellationToken cancellationToken = default);
    }
}
