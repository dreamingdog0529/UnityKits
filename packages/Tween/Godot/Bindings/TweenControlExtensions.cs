using Godot;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    /// <summary>
    /// <see cref="Control"/> の位置・サイズ・回転・スケール等を補間するための拡張メソッド群。
    /// </summary>
    public static class TweenControlExtensions
    {
        /// <summary>
        /// <see cref="Control.Position"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPosition(
            this Control target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector2(
                target,
                runner,
                TweenProperty.Position,
                static c => c.Position,
                to,
                duration,
                static (c, v) => c.Position = v
            );

        /// <summary>
        /// <see cref="Control.Position"/> の X 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPositionX(
            this Control target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                TweenProperty.PositionX,
                static c => c.Position.X,
                to,
                duration,
                static (c, x) =>
                {
                    var p = c.Position;
                    p.X = x;
                    c.Position = p;
                }
            );

        /// <summary>
        /// <see cref="Control.Position"/> の Y 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPositionY(
            this Control target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                TweenProperty.PositionY,
                static c => c.Position.Y,
                to,
                duration,
                static (c, y) =>
                {
                    var p = c.Position;
                    p.Y = y;
                    c.Position = p;
                }
            );

        /// <summary>
        /// <see cref="Control.Size"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenSize(
            this Control target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector2(
                target,
                runner,
                TweenProperty.Size,
                static c => c.Size,
                to,
                duration,
                static (c, v) => c.Size = v
            );

        /// <summary>
        /// <see cref="Control.Size"/> の X 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenSizeX(
            this Control target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                GodotTweenProperties.SizeX,
                static c => c.Size.X,
                to,
                duration,
                static (c, x) =>
                {
                    var size = c.Size;
                    size.X = x;
                    c.Size = size;
                }
            );

        /// <summary>
        /// <see cref="Control.Size"/> の Y 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenSizeY(
            this Control target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                GodotTweenProperties.SizeY,
                static c => c.Size.Y,
                to,
                duration,
                static (c, y) =>
                {
                    var size = c.Size;
                    size.Y = y;
                    c.Size = size;
                }
            );

        /// <summary>
        /// <see cref="Control.CustomMinimumSize"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenCustomMinimumSize(
            this Control target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector2(
                target,
                runner,
                GodotTweenProperties.CustomMinimumSize,
                static c => c.CustomMinimumSize,
                to,
                duration,
                static (c, v) => c.CustomMinimumSize = v
            );

        /// <summary>
        /// <see cref="Control.Scale"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenScale(
            this Control target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector2(
                target,
                runner,
                TweenProperty.Scale,
                static c => c.Scale,
                to,
                duration,
                static (c, v) => c.Scale = v
            );

        /// <summary>
        /// <see cref="Control.Rotation"/>（ラジアン）を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenRotation(
            this Control target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                TweenProperty.Rotation,
                static c => c.Rotation,
                to,
                duration,
                static (c, v) => c.Rotation = v
            );

        /// <summary>
        /// <see cref="Control.RotationDegrees"/>（度数法）を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenRotationDegrees(
            this Control target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                GodotTweenProperties.RotationDegrees,
                static c => c.RotationDegrees,
                to,
                duration,
                static (c, v) => c.RotationDegrees = v
            );

        /// <summary>
        /// <see cref="Control.PivotOffset"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPivotOffset(
            this Control target,
            Vector2 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector2(
                target,
                runner,
                GodotTweenProperties.PivotOffset,
                static c => c.PivotOffset,
                to,
                duration,
                static (c, v) => c.PivotOffset = v
            );
    }
}
