using System;
using UnityEngine;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    public static class TweenTransformExtensions
    {
        public static TweenHandle TweenPosition(
            this Transform target,
            Vector3 to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundVector3(
                target,
                to,
                duration,
                TargetBindingKind.TransformPosition,
                TweenProperty.Position
            );
        }

        public static TweenHandle TweenPositionX(
            this Transform target,
            float to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                to,
                duration,
                TargetBindingKind.TransformPositionX,
                TweenProperty.Position
            );
        }

        public static TweenHandle TweenPositionY(
            this Transform target,
            float to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                to,
                duration,
                TargetBindingKind.TransformPositionY,
                TweenProperty.Position
            );
        }

        public static TweenHandle TweenLocalPosition(
            this Transform target,
            Vector3 to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundVector3(
                target,
                to,
                duration,
                TargetBindingKind.TransformLocalPosition,
                TweenProperty.LocalPosition
            );
        }

        public static TweenHandle TweenLocalPositionX(
            this Transform target,
            float to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                to,
                duration,
                TargetBindingKind.TransformLocalPositionX,
                TweenProperty.LocalPosition
            );
        }

        public static TweenHandle TweenLocalPositionY(
            this Transform target,
            float to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                to,
                duration,
                TargetBindingKind.TransformLocalPositionY,
                TweenProperty.LocalPosition
            );
        }

        public static TweenHandle TweenRotation(
            this Transform target,
            Quaternion to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundQuaternion(
                target,
                to,
                duration,
                TargetBindingKind.TransformRotation,
                TweenProperty.Rotation
            );
        }

        public static TweenHandle TweenLocalRotation(
            this Transform target,
            Quaternion to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundQuaternion(
                target,
                to,
                duration,
                TargetBindingKind.TransformLocalRotation,
                TweenProperty.LocalRotation
            );
        }

        public static TweenHandle TweenLocalEulerAngles(
            this Transform target,
            Vector3 to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundVector3(
                target,
                to,
                duration,
                TargetBindingKind.TransformLocalEulerAngles,
                TweenProperty.LocalEulerAngles
            );
        }

        public static TweenHandle TweenLocalScale(
            this Transform target,
            Vector3 to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundVector3(
                target,
                to,
                duration,
                TargetBindingKind.TransformLocalScale,
                TweenProperty.LocalScale
            );
        }

        public static TweenHandle TweenLocalScaleX(
            this Transform target,
            float to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                to,
                duration,
                TargetBindingKind.TransformLocalScaleX,
                TweenProperty.LocalScale
            );
        }

        public static TweenHandle TweenLocalScaleY(
            this Transform target,
            float to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                to,
                duration,
                TargetBindingKind.TransformLocalScaleY,
                TweenProperty.LocalScale
            );
        }

        public static TweenHandle TweenAnchoredPosition(
            this RectTransform target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundVector2(
                target,
                to,
                duration,
                TargetBindingKind.RectTransformAnchoredPosition,
                TweenProperty.AnchoredPosition
            );
        }

        public static TweenHandle TweenAnchoredPositionX(
            this RectTransform target,
            float to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                to,
                duration,
                TargetBindingKind.RectTransformAnchoredPositionX,
                TweenProperty.AnchoredPosition
            );
        }

        public static TweenHandle TweenAnchoredPositionY(
            this RectTransform target,
            float to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                to,
                duration,
                TargetBindingKind.RectTransformAnchoredPositionY,
                TweenProperty.AnchoredPosition
            );
        }

        public static TweenHandle TweenSizeDelta(
            this RectTransform target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundVector2(
                target,
                to,
                duration,
                TargetBindingKind.RectTransformSizeDelta,
                TweenProperty.SizeDelta
            );
        }
    }
}
