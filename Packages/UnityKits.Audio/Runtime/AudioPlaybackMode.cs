namespace UnityKits.Audio
{
    // 音源の再生モデル。Stream はチャンネルのデッキで1つを流し続け、Pooled はプールのソースで重ねて鳴らす
    public enum AudioPlaybackMode
    {
        Stream,
        Pooled,
    }
}
