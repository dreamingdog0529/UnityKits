using System;
using UnityEngine;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    public static class TweenComponentExtensions
    {
        public static TweenHandle TweenAlpha(
            this CanvasGroup target,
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
                TargetBindingKind.CanvasGroupAlpha,
                TweenProperty.Alpha
            );
        }

        public static TweenHandle TweenFloat(
            this Material target,
            int propertyId,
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
                TargetBindingKind.MaterialFloat,
                TweenProperty.MaterialProperty,
                propertyId
            );
        }

        public static TweenHandle TweenFloat(
            this Material target,
            string propertyName,
            float to,
            float duration,
            TweenRunner? runner = null
        ) => TweenFloat(target, Shader.PropertyToID(propertyName), to, duration, runner);

        public static TweenHandle TweenColor(
            this Material target,
            int propertyId,
            Color to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundColor(
                target,
                to,
                duration,
                TargetBindingKind.MaterialColor,
                TweenProperty.Color,
                propertyId
            );
        }

        public static TweenHandle TweenColor(
            this Material target,
            string propertyName,
            Color to,
            float duration,
            TweenRunner? runner = null
        ) => TweenColor(target, Shader.PropertyToID(propertyName), to, duration, runner);

        public static TweenHandle TweenVector(
            this Material target,
            int propertyId,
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
                TargetBindingKind.MaterialVector,
                TweenProperty.MaterialProperty,
                propertyId
            );
        }

        public static TweenHandle TweenVector(
            this Material target,
            string propertyName,
            Vector3 to,
            float duration,
            TweenRunner? runner = null
        ) => TweenVector(target, Shader.PropertyToID(propertyName), to, duration, runner);

        public static TweenHandle TweenColor(
            this SpriteRenderer target,
            Color to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundColor(
                target,
                to,
                duration,
                TargetBindingKind.SpriteRendererColor,
                TweenProperty.Color
            );
        }

        public static TweenHandle TweenAlpha(
            this SpriteRenderer target,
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
                TargetBindingKind.SpriteRendererAlpha,
                TweenProperty.Alpha
            );
        }

        public static TweenHandle TweenFieldOfView(
            this Camera target,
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
                TargetBindingKind.CameraFieldOfView,
                TweenProperty.FieldOfView
            );
        }

        public static TweenHandle TweenOrthographicSize(
            this Camera target,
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
                TargetBindingKind.CameraOrthographicSize,
                TweenProperty.OrthographicSize
            );
        }

        public static TweenHandle TweenBackgroundColor(
            this Camera target,
            Color to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundColor(
                target,
                to,
                duration,
                TargetBindingKind.CameraBackgroundColor,
                TweenProperty.BackgroundColor
            );
        }

        public static TweenHandle TweenIntensity(
            this Light target,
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
                TargetBindingKind.LightIntensity,
                TweenProperty.Intensity
            );
        }

        public static TweenHandle TweenColor(this Light target, Color to, float duration, TweenRunner? runner = null)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default).StartBoundColor(
                target,
                to,
                duration,
                TargetBindingKind.LightColor,
                TweenProperty.Color
            );
        }

        public static TweenHandle TweenVolume(
            this AudioSource target,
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
                TargetBindingKind.AudioSourceVolume,
                TweenProperty.Volume
            );
        }

        public static TweenHandle TweenPitch(
            this AudioSource target,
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
                TargetBindingKind.AudioSourcePitch,
                TweenProperty.Pitch
            );
        }
    }
}
