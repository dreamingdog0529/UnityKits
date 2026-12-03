namespace UnityKits.Foundation.Channels
{
    // チャンネルの共通契約。ドメイン側はこれだけを受け取る
    public interface IChannel
    {
        string Name { get; }

        string Path { get; }

        IChannel Parent { get; }
    }
}
