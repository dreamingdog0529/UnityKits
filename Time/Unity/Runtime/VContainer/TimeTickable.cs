using VContainer.Unity;

namespace UnityKits.Time
{
    internal sealed class TimeTickable<TChannels> : ITickable
        where TChannels : class, ITimeChannelSet, new()
    {
        private const float MinDeltaTime = 0f;

        private readonly Time<TChannels> _time;
        private readonly float _maxDeltaTime;

        public TimeTickable(Time<TChannels> time, float maxDeltaTime)
        {
            _time = time;
            _maxDeltaTime = maxDeltaTime;
        }

        public void Tick()
        {
            var delta = UnityEngine.Time.unscaledDeltaTime;
            if (delta < MinDeltaTime)
            {
                delta = MinDeltaTime;
            }
            else if (delta > _maxDeltaTime)
            {
                delta = _maxDeltaTime;
            }

            _time.Tick(delta);
        }
    }
}
