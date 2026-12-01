using System;
using UnityEngine;

namespace EaseChain.Unity
{
    public static class CurveEaseExtensions
    {
        public static TweenBuilder<TValue, TInterpolator> SetCurve<TValue, TInterpolator>(
            this TweenBuilder<TValue, TInterpolator> builder,
            AnimationCurve curve
        )
            where TInterpolator : struct, ITweenInterpolator<TValue>
        {
            if (curve == null)
            {
                throw new ArgumentNullException(nameof(curve));
            }
            return builder.SetEase(curve.Evaluate);
        }
    }
}
