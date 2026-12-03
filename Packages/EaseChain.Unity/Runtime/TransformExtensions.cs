using UnityEngine;

namespace UnityKits.EaseChain.Unity
{
    public static class TransformExtensions
    {
        public static TweenHandle TweenPosition(this Transform transform, Vector3 to, float duration, Ease ease = Ease.Linear, bool relative = false)
        {
            return Start(transform, transform.position, to, duration, ease, relative, TweenPropertyIds.Position, static (value, target) => target.position = value);
        }

        public static TweenHandle TweenLocalPosition(this Transform transform, Vector3 to, float duration, Ease ease = Ease.Linear, bool relative = false)
        {
            return Start(transform, transform.localPosition, to, duration, ease, relative, TweenPropertyIds.LocalPosition, static (value, target) => target.localPosition = value);
        }

        public static TweenHandle TweenRotation(this Transform transform, Vector3 toEuler, float duration, Ease ease = Ease.Linear, bool relative = false)
        {
            return Start(transform, transform.eulerAngles, toEuler, duration, ease, relative, TweenPropertyIds.Rotation, static (value, target) => target.eulerAngles = value);
        }

        public static TweenHandle TweenLocalRotation(this Transform transform, Vector3 toEuler, float duration, Ease ease = Ease.Linear, bool relative = false)
        {
            return Start(transform, transform.localEulerAngles, toEuler, duration, ease, relative, TweenPropertyIds.LocalRotation, static (value, target) => target.localEulerAngles = value);
        }

        public static TweenHandle TweenScale(this Transform transform, Vector3 to, float duration, Ease ease = Ease.Linear, bool relative = false)
        {
            return Start(transform, transform.localScale, to, duration, ease, relative, TweenPropertyIds.Scale, static (value, target) => target.localScale = value);
        }

        private static TweenHandle Start(Transform transform, Vector3 from, Vector3 to, float duration, Ease ease, bool relative, int property, TweenUpdateCallback<Vector3, Transform> onUpdate)
        {
            if (relative)
            {
                return Tween.CreateRelative<Vector3, Vector3Interpolator>(from, to, duration).SetEase(ease).Start(transform, onUpdate);
            }
            return Tween.Create<Vector3, Vector3Interpolator>(from, to, duration).SetEase(ease).ReplacePrevious(transform, property).Start(transform, onUpdate);
        }
    }
}
