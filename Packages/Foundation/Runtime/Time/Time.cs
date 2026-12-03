using System;
using System.Collections.Generic;
using R3;

namespace UnityKits.Foundation.Time
{
    // チャンネル定義を結び付けた時間の入口。チャンネルの操作は Channels の入れ子経由で行う
    public sealed class Time<TChannels> : IDisposable
        where TChannels : class, new()
    {
        private readonly ITimeService _service;
        private readonly bool _ownsService;
        private readonly IReadOnlyList<TimeChannelNode> _allChannels;

        public Time()
            : this(new TimeService(), ownsService: true) { }

        public Time(ITimeService service)
            : this(service, ownsService: false) { }

        private Time(ITimeService service, bool ownsService)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _ownsService = ownsService;
            Channels = new TChannels();
            _allChannels = TimeChannelTree.Bind(Channels, _service);
        }

        public TChannels Channels { get; }

        public ITimeService Service => _service;

        public IReadOnlyList<TimeChannelNode> AllChannels => _allChannels;

        public ReadOnlyReactiveProperty<bool> IsGloballyPaused => _service.IsGloballyPaused;

        // 逆引きはドット区切りの完全パスで引く。入れ子では葉の名前が重なり得るため、葉の名前だけでは引けない
        public bool TryFind(string path, out TimeChannelNode channel)
        {
            foreach (var candidate in _allChannels)
            {
                if (string.Equals(candidate.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    channel = candidate;
                    return true;
                }
            }

            channel = null;
            return false;
        }

        public void PauseAll() => _service.PauseAll();

        public void ResumeAll() => _service.ResumeAll();

        public void Tick(float unscaledDeltaTime) => _service.Tick(unscaledDeltaTime);

        public void StepFrame(float deltaTime) => _service.StepFrame(deltaTime);

        public void Dispose()
        {
            if (_ownsService && _service is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
