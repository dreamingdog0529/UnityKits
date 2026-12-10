using Godot;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    /// <summary>
    /// <see cref="CanvasItem"/>（<see cref="Node2D"/> および <see cref="Control"/> 共通基底）の
    /// <see cref="CanvasItem.Modulate"/> / <see cref="CanvasItem.SelfModulate"/> を補間するための拡張メソッド群。
    /// </summary>
    public static class TweenCanvasItemExtensions
    {
        /// <summary>
        /// <see cref="CanvasItem.Modulate"/> を目標色へ補間する。
        /// </summary>
        public static TweenHandle TweenModulate(
            this CanvasItem target,
            Color to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartColor(
                target,
                runner,
                GodotTweenProperties.Modulate,
                static c => c.Modulate,
                to,
                duration,
                static (c, v) => c.Modulate = v
            );

        /// <summary>
        /// <see cref="CanvasItem.Modulate"/> のアルファ値を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenModulateAlpha(
            this CanvasItem target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                GodotTweenProperties.ModulateAlpha,
                static c => c.Modulate.A,
                to,
                duration,
                static (c, a) =>
                {
                    var color = c.Modulate;
                    color.A = a;
                    c.Modulate = color;
                }
            );

        /// <summary>
        /// <see cref="CanvasItem.SelfModulate"/> を目標色へ補間する。
        /// </summary>
        public static TweenHandle TweenSelfModulate(
            this CanvasItem target,
            Color to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartColor(
                target,
                runner,
                GodotTweenProperties.SelfModulate,
                static c => c.SelfModulate,
                to,
                duration,
                static (c, v) => c.SelfModulate = v
            );

        /// <summary>
        /// <see cref="CanvasItem.SelfModulate"/> のアルファ値を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenSelfModulateAlpha(
            this CanvasItem target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                GodotTweenProperties.SelfModulateAlpha,
                static c => c.SelfModulate.A,
                to,
                duration,
                static (c, a) =>
                {
                    var color = c.SelfModulate;
                    color.A = a;
                    c.SelfModulate = color;
                }
            );
    }
}
