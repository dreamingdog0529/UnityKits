using UnityEngine;

namespace UnityKits.EaseChain.Unity
{
    public static class RectTransformExtensions
    {
        public static TweenHandle TweenAnchoredPosition(this RectTransform rectTransform, Vector2 to, float duration, Ease ease = Ease.Linear, bool relative = false)
        {
            return Start(rectTransform, rectTransform.anchoredPosition, to, duration, ease, relative, TweenPropertyIds.AnchoredPosition, static (value, target) => target.anchoredPosition = value);
        }

        public static TweenHandle TweenSizeDelta(this RectTransform rectTransform, Vector2 to, float duration, Ease ease = Ease.Linear, bool relative = false)
        {
            return Start(rectTransform, rectTransform.sizeDelta, to, duration, ease, relative, TweenPropertyIds.SizeDelta, static (value, target) => target.sizeDelta = value);
        }

        private static TweenHandle Start(RectTransform rectTransform, Vector2 from, Vector2 to, float duration, Ease ease, bool relative, int property, TweenUpdateCallback<Vector2, RectTransform> onUpdate)
        {
            if (relative)
            {
                return Tween.CreateRelative<Vector2, Vector2Interpolator>(from, to, duration).SetEase(ease).Start(rectTransform, onUpdate);
            }
            return Tween.Create<Vector2, Vector2Interpolator>(from, to, duration).SetEase(ease).ReplacePrevious(rectTransform, property).Start(rectTransform, onUpdate);
        }
    }
}
