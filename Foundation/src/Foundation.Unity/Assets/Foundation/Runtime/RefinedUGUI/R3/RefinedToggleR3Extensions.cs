#if REFINEDUGUI_SUPPORT_R3
using System.Threading;
using R3;

namespace RefinedUGUI
{
    public static class RefinedToggleR3Extensions
    {
        public static Observable<bool> OnIsOnChangedAsObservable(this RefinedToggle toggle, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<bool>(toggle, h => toggle.IsOnChanged += h, h => toggle.IsOnChanged -= h, cancellationToken);
        }
    }
}
#endif
