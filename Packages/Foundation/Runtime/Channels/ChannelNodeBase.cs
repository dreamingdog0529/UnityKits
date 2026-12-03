namespace UnityKits.Foundation.Channels
{
    // チャンネル定義の入れ子の型が継承する土台。名前と完全パスと親は結び付け時に決まる
    public abstract class ChannelNodeBase : IChannel
    {
        private string _name;
        private string _path;

        public string Name => _name ?? GetType().Name;

        public string Path => _path ?? Name;

        public IChannel Parent { get; private set; }

        public bool IsBound => Parent != null || _path != null;

        // 木の結び付け専用。利用側が呼ぶものではない
        public void BindIdentity(string name, string path, IChannel parent)
        {
            _name = name;
            _path = path;
            Parent = parent;
        }
    }
}
