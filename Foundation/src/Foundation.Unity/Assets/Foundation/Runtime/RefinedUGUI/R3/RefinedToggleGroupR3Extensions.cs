#if REFINEDUGUI_SUPPORT_R3
using System.Threading;
using R3;

namespace RefinedUGUI
{
    public static class RefinedToggleGroupR3Extensions
    {
        public static Observable<RefinedToggle> OnSelectionChangedAsObservable(this RefinedToggleGroup group, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<RefinedToggle>(group, h => group.SelectionChanged += h, h => group.SelectionChanged -= h, cancellationToken);
        }
    }
}
#endif
