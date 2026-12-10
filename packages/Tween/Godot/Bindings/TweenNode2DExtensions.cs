using Godot;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    /// <summary>
    /// <see cref="Node2D"/> の位置・回転・スケール等を補間するための拡張メソッド群。
    /// </summary>
    public static class TweenNode2DExtensions
    {
        /// <summary>
        /// <see cref="Node2D.Position"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPosition(
            this Node2D target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector2(
                target,
                runner,
                TweenProperty.Position,
                static n => n.Position,
                to,
                duration,
                static (n, v) => n.Position = v
            );

        /// <summary>
        /// <see cref="Node2D.Position"/> の X 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPositionX(
            this Node2D target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                TweenProperty.PositionX,
                static n => n.Position.X,
                to,
                duration,
                static (n, x) =>
                {
                    var p = n.Position;
                    p.X = x;
                    n.Position = p;
                }
            );

        /// <summary>
        /// <see cref="Node2D.Position"/> の Y 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPositionY(
            this Node2D target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                TweenProperty.PositionY,
                static n => n.Position.Y,
                to,
                duration,
                static (n, y) =>
                {
                    var p = n.Position;
                    p.Y = y;
                    n.Position = p;
                }
            );

        /// <summary>
        /// <see cref="Node2D.GlobalPosition"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenGlobalPosition(
            this Node2D target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector2(
                target,
                runner,
                GodotTweenProperties.GlobalPosition,
                static n => n.GlobalPosition,
                to,
                duration,
                static (n, v) => n.GlobalPosition = v
            );

        /// <summary>
        /// <see cref="Node2D.Rotation"/>（ラジアン）を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenRotation(
            this Node2D target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                TweenProperty.Rotation,
                static n => n.Rotation,
                to,
                duration,
                static (n, v) => n.Rotation = v
            );

        /// <summary>
        /// <see cref="Node2D.RotationDegrees"/>（度数法）を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenRotationDegrees(
            this Node2D target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                GodotTweenProperties.RotationDegrees,
                static n => n.RotationDegrees,
                to,
                duration,
                static (n, v) => n.RotationDegrees = v
            );

        /// <summary>
        /// <see cref="Node2D.Scale"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenScale(
            this Node2D target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector2(
                target,
                runner,
                TweenProperty.Scale,
                static n => n.Scale,
                to,
                duration,
                static (n, v) => n.Scale = v
            );

        /// <summary>
        /// <see cref="Node2D.Scale"/> の X 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenScaleX(
            this Node2D target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                TweenProperty.ScaleX,
                static n => n.Scale.X,
                to,
                duration,
                static (n, x) =>
                {
                    var s = n.Scale;
                    s.X = x;
                    n.Scale = s;
                }
            );

        /// <summary>
        /// <see cref="Node2D.Scale"/> の Y 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenScaleY(
            this Node2D target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                TweenProperty.ScaleY,
                static n => n.Scale.Y,
                to,
                duration,
                static (n, y) =>
                {
                    var s = n.Scale;
                    s.Y = y;
                    n.Scale = s;
                }
            );

        /// <summary>
        /// <see cref="Node2D.Skew"/>（ラジアン）を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenSkew(this Node2D target, float to, float duration, TweenRunner? runner = null) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                GodotTweenProperties.Skew,
                static n => n.Skew,
                to,
                duration,
                static (n, v) => n.Skew = v
            );
    }
}
