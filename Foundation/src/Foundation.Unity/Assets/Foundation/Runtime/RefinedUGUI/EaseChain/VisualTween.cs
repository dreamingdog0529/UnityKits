#if REFINEDUGUI_SUPPORT_EASECHAIN
using EaseChain;
using EaseChain.Unity;
using UnityEngine;
using UnityEngine.UI;

namespace RefinedUGUI
{
    internal static class VisualTween
    {
        // 独自の採番にすると EaseChain.Unity の拡張と同一プロパティで競合できず、互いのトゥイーンが打ち消し合わないため、拡張側の ID に合わせる
        private const int ScaleProperty = 5;

        private const int AnchoredPositionProperty = 6;

        private const int ColorProperty = 9;

        public static TweenHandle StartColor(Graphic graphic, Color to, float duration, Ease ease)
        {
            return Tween.Create<Color, ColorInterpolator>(graphic.color, to, duration).SetEase(ease).SetConflictKey(graphic, ColorProperty).Start(graphic, static (value, target) => target.color = value);
        }

        public static TweenHandle StartScale(RectTransform rectTransform, Vector3 to, float duration, Ease ease)
        {
            return Tween.Create<Vector3, Vector3Interpolator>(rectTransform.localScale, to, duration).SetEase(ease).SetConflictKey(rectTransform, ScaleProperty).Start(rectTransform, static (value, target) => target.localScale = value);
        }

        public static TweenHandle StartAnchoredPosition(RectTransform rectTransform, Vector2 to, float duration, Ease ease)
        {
            return Tween.Create<Vector2, Vector2Interpolator>(rectTransform.anchoredPosition, to, duration).SetEase(ease).SetConflictKey(rectTransform, AnchoredPositionProperty).Start(rectTransform, static (value, target) => target.anchoredPosition = value);
        }
    }
}
#endif
