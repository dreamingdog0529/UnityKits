#if REFINEDUGUI_SUPPORT_R3
using System.Threading;
using R3;

namespace RefinedUGUI
{
    public static class RefinedScrollbarR3Extensions
    {
        public static Observable<float> OnValueChangedAsObservable(this RefinedScrollbar scrollbar, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<float>(scrollbar, h => scrollbar.ValueChanged += h, h => scrollbar.ValueChanged -= h, cancellationToken);
        }
    }
}
#endif
