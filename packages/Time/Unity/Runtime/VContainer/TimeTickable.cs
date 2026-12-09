using VContainer.Unity;

namespace UnityKits.Time
{
    internal sealed class TimeTickable<TChannels> : ITickable
        where TChannels : class, ITimeChannelSet, new()
    {
        private const float MinDeltaTime = 0f;

        private readonly Time<TChannels> _time;
        private readonly float _maxDeltaTime;

        public TimeTickable(Time<TChannels> time, TimeRegistrationOptions<TChannels> options)
        {
            _time = time;
            _maxDeltaTime = options.MaxDeltaTime;
        }

        public void Tick()
        {
            var rawDelta = UnityEngine.Time.unscaledDeltaTime;
            float delta;
            if (float.IsNaN(rawDelta) || rawDelta < MinDeltaTime)
            {
                delta = MinDeltaTime;
            }
            else if (float.IsPositiveInfinity(rawDelta))
            {
                delta = float.IsPositiveInfinity(_maxDeltaTime) ? MinDeltaTime : _maxDeltaTime;
            }
            else if (rawDelta > _maxDeltaTime)
            {
                delta = _maxDeltaTime;
            }
            else
            {
                delta = rawDelta;
            }

            _time.Tick(delta);
        }
    }
}
