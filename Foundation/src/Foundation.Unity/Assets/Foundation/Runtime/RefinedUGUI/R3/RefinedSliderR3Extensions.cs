#if REFINEDUGUI_SUPPORT_R3
using System.Threading;
using R3;

namespace RefinedUGUI
{
    public static class RefinedSliderR3Extensions
    {
        public static Observable<float> OnValueChangedAsObservable(this RefinedSlider slider, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<float>(slider, h => slider.ValueChanged += h, h => slider.ValueChanged -= h, cancellationToken);
        }
    }
}
#endif
