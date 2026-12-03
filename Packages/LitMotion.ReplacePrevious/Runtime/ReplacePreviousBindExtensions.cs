using LitMotion;
using LitMotion.Extensions;
using UnityEngine;

namespace UnityKits.LitMotion
{
    public static class ReplacePreviousTransformExtensions
    {
        public static MotionHandle BindToPosition<TOptions, TAdapter>(this ReplacePreviousBuilder<Vector3, TOptions, TAdapter> builder, Transform transform)
            where TOptions : unmanaged, IMotionOptions
            where TAdapter : unmanaged, IMotionAdapter<Vector3, TOptions>
        {
            return builder.Start(b => b.BindToPosition(transform));
        }

        public static MotionHandle BindToLocalPosition<TOptions, TAdapter>(this ReplacePreviousBuilder<Vector3, TOptions, TAdapter> builder, Transform transform)
            where TOptions : unmanaged, IMotionOptions
            where TAdapter : unmanaged, IMotionAdapter<Vector3, TOptions>
        {
            return builder.Start(b => b.BindToLocalPosition(transform));
        }

        public static MotionHandle BindToRotation<TOptions, TAdapter>(this ReplacePreviousBuilder<Quaternion, TOptions, TAdapter> builder, Transform transform)
            where TOptions : unmanaged, IMotionOptions
            where TAdapter : unmanaged, IMotionAdapter<Quaternion, TOptions>
        {
            return builder.Start(b => b.BindToRotation(transform));
        }

        public static MotionHandle BindToScale<TOptions, TAdapter>(this ReplacePreviousBuilder<Vector3, TOptions, TAdapter> builder, Transform transform)
            where TOptions : unmanaged, IMotionOptions
            where TAdapter : unmanaged, IMotionAdapter<Vector3, TOptions>
        {
            return builder.Start(b => b.BindToLocalScale(transform));
        }
    }

    public static class ReplacePreviousRectTransformExtensions
    {
        public static MotionHandle BindToAnchoredPosition<TOptions, TAdapter>(this ReplacePreviousBuilder<Vector2, TOptions, TAdapter> builder, RectTransform rectTransform)
            where TOptions : unmanaged, IMotionOptions
            where TAdapter : unmanaged, IMotionAdapter<Vector2, TOptions>
        {
            return builder.Start(b => b.BindToAnchoredPosition(rectTransform));
        }

        public static MotionHandle BindToSizeDelta<TOptions, TAdapter>(this ReplacePreviousBuilder<Vector2, TOptions, TAdapter> builder, RectTransform rectTransform)
            where TOptions : unmanaged, IMotionOptions
            where TAdapter : unmanaged, IMotionAdapter<Vector2, TOptions>
        {
            return builder.Start(b => b.BindToSizeDelta(rectTransform));
        }
    }

    public static class ReplacePreviousCanvasGroupExtensions
    {
        public static MotionHandle BindToAlpha<TOptions, TAdapter>(this ReplacePreviousBuilder<float, TOptions, TAdapter> builder, CanvasGroup canvasGroup)
            where TOptions : unmanaged, IMotionOptions
            where TAdapter : unmanaged, IMotionAdapter<float, TOptions>
        {
            return builder.Start(b => b.BindToAlpha(canvasGroup));
        }
    }
}
