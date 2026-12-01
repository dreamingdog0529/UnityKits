using UnityEngine;

namespace EaseChain.Unity
{
    public static class RectTransformExtensions
    {
        public static TweenHandle TweenAnchoredPosition(
            this RectTransform rectTransform,
            Vector2 to,
            float duration,
            Ease ease = Ease.Linear,
            bool relative = false
        )
        {
            return Tween
                .Create<Vector2, Vector2Interpolator>(rectTransform.anchoredPosition, to, duration)
                .SetEase(ease)
                .SetRelative(relative)
                .SetConflictKey(rectTransform, TweenPropertyIds.AnchoredPosition)
                .Start(rectTransform, static (value, target) => target.anchoredPosition = value);
        }

        public static TweenHandle TweenSizeDelta(
            this RectTransform rectTransform,
            Vector2 to,
            float duration,
            Ease ease = Ease.Linear,
            bool relative = false
        )
        {
            return Tween
                .Create<Vector2, Vector2Interpolator>(rectTransform.sizeDelta, to, duration)
                .SetEase(ease)
                .SetRelative(relative)
                .SetConflictKey(rectTransform, TweenPropertyIds.SizeDelta)
                .Start(rectTransform, static (value, target) => target.sizeDelta = value);
        }
    }
}
