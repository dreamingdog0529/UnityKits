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

        public static TweenHandle TweenScaleX(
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
                TargetBindingKind.VisualElementScaleX,
                TweenProperty.ScaleX
            );
        }

        public static TweenHandle TweenScaleY(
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
                TargetBindingKind.VisualElementScaleY,
                TweenProperty.ScaleY
            );
        }

        public static TweenHandle TweenWidth(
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
                TargetBindingKind.VisualElementWidth,
                TweenProperty.Width
            );
        }

        public static TweenHandle TweenHeight(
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
                TargetBindingKind.VisualElementHeight,
                TweenProperty.Height
            );
        }

        public static TweenHandle TweenSize(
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
                TargetBindingKind.VisualElementSize,
                TweenProperty.Size
            );
        }

        public static TweenHandle TweenLeft(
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
                TargetBindingKind.VisualElementLeft,
                TweenProperty.Left
            );
        }

        public static TweenHandle TweenTop(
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
                TargetBindingKind.VisualElementTop,
                TweenProperty.Top
            );
        }

        public static TweenHandle TweenRight(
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
                TargetBindingKind.VisualElementRight,
                TweenProperty.Right
            );
        }

        public static TweenHandle TweenBottom(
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
                TargetBindingKind.VisualElementBottom,
                TweenProperty.Bottom
            );
        }

        public static TweenHandle TweenMarginTop(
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
                TargetBindingKind.VisualElementMarginTop,
                TweenProperty.MarginTop
            );
        }

        public static TweenHandle TweenMarginBottom(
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
                TargetBindingKind.VisualElementMarginBottom,
                TweenProperty.MarginBottom
            );
        }

        public static TweenHandle TweenMarginLeft(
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
                TargetBindingKind.VisualElementMarginLeft,
                TweenProperty.MarginLeft
            );
        }

        public static TweenHandle TweenMarginRight(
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
                TargetBindingKind.VisualElementMarginRight,
                TweenProperty.MarginRight
            );
        }

        public static TweenHandle TweenPaddingTop(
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
                TargetBindingKind.VisualElementPaddingTop,
                TweenProperty.PaddingTop
            );
        }

        public static TweenHandle TweenPaddingBottom(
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
                TargetBindingKind.VisualElementPaddingBottom,
                TweenProperty.PaddingBottom
            );
        }

        public static TweenHandle TweenPaddingLeft(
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
                TargetBindingKind.VisualElementPaddingLeft,
                TweenProperty.PaddingLeft
            );
        }

        public static TweenHandle TweenPaddingRight(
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
                TargetBindingKind.VisualElementPaddingRight,
                TweenProperty.PaddingRight
            );
        }

        public static TweenHandle TweenBorderColor(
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
                TargetBindingKind.VisualElementBorderColor,
                TweenProperty.BorderColor
            );
        }

        public static TweenHandle TweenBorderRadius(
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
                TargetBindingKind.VisualElementBorderRadius,
                TweenProperty.BorderRadius
            );
        }

        public static TweenHandle TweenBorderWidth(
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
                TargetBindingKind.VisualElementBorderWidth,
                TweenProperty.BorderWidth
            );
        }

        public static TweenHandle TweenFontSize(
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
                TargetBindingKind.VisualElementFontSize,
                TweenProperty.FontSize
            );
        }
    }
}
