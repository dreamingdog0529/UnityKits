namespace UnityKits.Audio
{
    // チャンネルの共通契約。Audio 側はこれだけを受け取る
    public interface IAudioChannel
    {
        string Name { get; }

        string Path { get; }

        IAudioChannel Parent { get; }
    }
}
