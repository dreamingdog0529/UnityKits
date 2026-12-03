namespace UnityKits.Foundation.Time
{
    // チャンネルの共通契約。Time 側はこれだけを受け取る
    public interface ITimeChannel
    {
        string Name { get; }

        string Path { get; }

        ITimeChannel Parent { get; }
    }
}
