using UnityEngine;

namespace EaseChain.Unity
{
    public static class CanvasGroupExtensions
    {
        public static TweenHandle TweenAlpha(
            this CanvasGroup canvasGroup,
            float to,
            float duration,
            Ease ease = Ease.Linear,
            bool relative = false
        )
        {
            return Tween
                .Create(canvasGroup.alpha, to, duration)
                .SetEase(ease)
                .SetRelative(relative)
                .SetConflictKey(canvasGroup, TweenPropertyIds.Alpha)
                .Start(canvasGroup, static (value, target) => target.alpha = value);
        }
    }
}
