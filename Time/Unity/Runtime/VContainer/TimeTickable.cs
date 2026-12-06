using VContainer.Unity;

namespace UnityKits.Time
{
    internal sealed class TimeTickable<TChannels> : ITickable
        where TChannels : class, ITimeChannelSet, new()
    {
        private const float MinDeltaTime = 0f;

        private readonly Time<TChannels> _time;
        private readonly TimeRegistrationOptions<TChannels> _options;

        public TimeTickable(Time<TChannels> time, TimeRegistrationOptions<TChannels> options)
        {
            _time = time;
            _options = options;
        }

        public void Tick()
        {
            var delta = UnityEngine.Time.unscaledDeltaTime;
            var maxDeltaTime = _options.MaxDeltaTime;
            if (delta < MinDeltaTime)
            {
                delta = MinDeltaTime;
            }
            else if (delta > maxDeltaTime)
            {
                delta = maxDeltaTime;
            }

            _time.Tick(delta);
        }
    }
}
