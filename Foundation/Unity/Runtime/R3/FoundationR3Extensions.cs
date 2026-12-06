using System;
using System.Threading;
using R3;

namespace UnityKits.Foundation.Progress
{
    public static class CompositeProgressR3Extensions
    {
        public static Observable<float> ObserveProgress(this CompositeProgress progress, bool replayCurrent = true)
        {
            if (progress is null)
            {
                throw new ArgumentNullException(nameof(progress));
            }

            return new ProgressObservable(progress, replayCurrent);
        }
    }
}

namespace UnityKits.Foundation.Threading
{
    public static class ReusableCancellationTokenSourceR3Extensions
    {
        public static Observable<CancellationToken> ObserveGeneration(
            this ReusableCancellationTokenSource source,
            bool replayCurrent = true
        )
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return new GenerationObservable(source, replayCurrent);
        }
    }
}
