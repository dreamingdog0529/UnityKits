#if REFINEDUGUI_SUPPORT_R3
using System.Threading;
using R3;
using UnityEngine;

namespace RefinedUGUI
{
    public static class RefinedScrollViewR3Extensions
    {
        public static Observable<Vector2> OnScrollPositionChangedAsObservable(this RefinedScrollView scrollView, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<Vector2>(scrollView, h => scrollView.ScrollPositionChanged += h, h => scrollView.ScrollPositionChanged -= h, cancellationToken);
        }
    }
}
#endif
