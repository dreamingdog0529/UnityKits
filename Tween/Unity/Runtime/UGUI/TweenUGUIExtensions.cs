using System;
using UnityEngine;
using UnityEngine.UI;

namespace UnityKits.Tween
{
    public static class TweenUGUIExtensions
    {
        public static TweenHandle TweenColor(this Graphic target, Color to, float duration, TweenRunner? runner = null)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default)
                .To(target, static g => g.color, to, duration, static (g, c) => g.color = c)
                .SetLink(target)
                .SetProperty(TweenProperty.Color);
        }

        public static TweenHandle TweenAlpha(this Graphic target, float to, float duration, TweenRunner? runner = null)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default)
                .To(
                    target,
                    static g => g.color.a,
                    to,
                    duration,
                    static (g, a) =>
                    {
                        var c = g.color;
                        c.a = a;
                        g.color = c;
                    }
                )
                .SetLink(target)
                .SetProperty(TweenProperty.Alpha);
        }

        public static TweenHandle TweenFillAmount(
            this Image target,
            float to,
            float duration,
            TweenRunner? runner = null
        )
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return (runner ?? TweenRunner.Default)
                .To(target, static img => img.fillAmount, to, duration, static (img, v) => img.fillAmount = v)
                .SetLink(target)
                .SetProperty(TweenProperty.FillAmount);
        }
    }
}
