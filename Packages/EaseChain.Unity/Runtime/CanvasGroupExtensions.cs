using UnityEngine;

namespace UnityKits.EaseChain.Unity
{
    public static class CanvasGroupExtensions
    {
        public static TweenHandle TweenAlpha(this CanvasGroup canvasGroup, float to, float duration, Ease ease = Ease.Linear, bool relative = false)
        {
            if (relative)
            {
                return Tween.CreateRelative(canvasGroup.alpha, to, duration).SetEase(ease).Start(canvasGroup, static (value, target) => target.alpha = value);
            }
            return Tween.Create(canvasGroup.alpha, to, duration).SetEase(ease).ReplacePrevious(canvasGroup, TweenPropertyIds.Alpha).Start(canvasGroup, static (value, target) => target.alpha = value);
        }
    }
}
