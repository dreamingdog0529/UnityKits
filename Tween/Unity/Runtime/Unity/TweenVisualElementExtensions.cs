using System;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    public static class TweenVisualElementExtensions
    {
        public static TweenHandle TweenOpacity(
            this VisualElement target,
            float to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target is null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                to,
                duration,
                TargetBindingKind.VisualElementOpacity,
                TweenProperty.Opacity
            );
        }

        public static TweenHandle TweenTranslate(
            this VisualElement target,
            Vector2 toPixels,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target is null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundVector2(
                target,
                toPixels,
                duration,
                TargetBindingKind.VisualElementTranslatePx,
                TweenProperty.Translate
            );
        }

        public static TweenHandle TweenTranslateX(
            this VisualElement target,
            float toPixels,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target is null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                toPixels,
                duration,
                TargetBindingKind.VisualElementTranslateX,
                TweenProperty.TranslateX
            );
        }

        public static TweenHandle TweenTranslateY(
            this VisualElement target,
            float toPixels,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target is null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                toPixels,
                duration,
                TargetBindingKind.VisualElementTranslateY,
                TweenProperty.TranslateY
            );
        }

        public static TweenHandle TweenScale(
            this VisualElement target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target is null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundVector2(
                target,
                to,
                duration,
                TargetBindingKind.VisualElementScale,
                TweenProperty.Scale
            );
        }

        public static TweenHandle TweenRotate(
            this VisualElement target,
            float toDegrees,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target is null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundFloat(
                target,
                toDegrees,
                duration,
                TargetBindingKind.VisualElementRotateDeg,
                TweenProperty.Rotate
            );
        }

        public static TweenHandle TweenColor(
            this VisualElement target,
            Color to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target is null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundColor(
                target,
                to,
                duration,
                TargetBindingKind.VisualElementColor,
                TweenProperty.Color
            );
        }

        public static TweenHandle TweenBackgroundColor(
            this VisualElement target,
            Color to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target is null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundColor(
                target,
                to,
                duration,
                TargetBindingKind.VisualElementBackgroundColor,
                TweenProperty.BackgroundColor
            );
        }
    }
}
