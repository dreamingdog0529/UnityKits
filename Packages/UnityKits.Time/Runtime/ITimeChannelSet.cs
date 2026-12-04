using System.ComponentModel;

namespace UnityKits.Time
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    public interface ITimeChannelSet
    {
        TimeChannel[] GetRootChannels();
    }
}
