using UnityEngine;

namespace EaseChain.Unity
{
    public static class TransformExtensions
    {
        public static TweenHandle TweenPosition(
            this Transform transform,
            Vector3 to,
            float duration,
            Ease ease = Ease.Linear,
            bool relative = false
        )
        {
            return Tween
                .Create<Vector3, Vector3Interpolator>(transform.position, to, duration)
                .SetEase(ease)
                .SetRelative(relative)
                .SetConflictKey(transform, TweenPropertyIds.Position)
                .Start(transform, static (value, target) => target.position = value);
        }

        public static TweenHandle TweenLocalPosition(
            this Transform transform,
            Vector3 to,
            float duration,
            Ease ease = Ease.Linear,
            bool relative = false
        )
        {
            return Tween
                .Create<Vector3, Vector3Interpolator>(transform.localPosition, to, duration)
                .SetEase(ease)
                .SetRelative(relative)
                .SetConflictKey(transform, TweenPropertyIds.LocalPosition)
                .Start(transform, static (value, target) => target.localPosition = value);
        }

        public static TweenHandle TweenRotation(
            this Transform transform,
            Vector3 toEuler,
            float duration,
            Ease ease = Ease.Linear,
            bool relative = false
        )
        {
            return Tween
                .Create<Vector3, Vector3Interpolator>(transform.eulerAngles, toEuler, duration)
                .SetEase(ease)
                .SetRelative(relative)
                .SetConflictKey(transform, TweenPropertyIds.Rotation)
                .Start(transform, static (value, target) => target.eulerAngles = value);
        }

        public static TweenHandle TweenLocalRotation(
            this Transform transform,
            Vector3 toEuler,
            float duration,
            Ease ease = Ease.Linear,
            bool relative = false
        )
        {
            return Tween
                .Create<Vector3, Vector3Interpolator>(transform.localEulerAngles, toEuler, duration)
                .SetEase(ease)
                .SetRelative(relative)
                .SetConflictKey(transform, TweenPropertyIds.LocalRotation)
                .Start(transform, static (value, target) => target.localEulerAngles = value);
        }

        public static TweenHandle TweenScale(
            this Transform transform,
            Vector3 to,
            float duration,
            Ease ease = Ease.Linear,
            bool relative = false
        )
        {
            return Tween
                .Create<Vector3, Vector3Interpolator>(transform.localScale, to, duration)
                .SetEase(ease)
                .SetRelative(relative)
                .SetConflictKey(transform, TweenPropertyIds.Scale)
                .Start(transform, static (value, target) => target.localScale = value);
        }
    }
}
