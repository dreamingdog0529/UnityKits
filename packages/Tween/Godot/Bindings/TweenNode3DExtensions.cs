using Godot;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    /// <summary>
    /// <see cref="Node3D"/> の位置・回転・スケールを補間するための拡張メソッド群。
    /// </summary>
    public static class TweenNode3DExtensions
    {
        /// <summary>
        /// <see cref="Node3D.Position"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPosition(
            this Node3D target,
            Vector3 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector3(
                target,
                runner,
                TweenProperty.Position,
                static n => n.Position,
                to,
                duration,
                static (n, v) => n.Position = v
            );

        /// <summary>
        /// <see cref="Node3D.Position"/> の X 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPositionX(
            this Node3D target,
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
        /// <see cref="Node3D.Position"/> の Y 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPositionY(
            this Node3D target,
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
        /// <see cref="Node3D.Position"/> の Z 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenPositionZ(
            this Node3D target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                TweenProperty.PositionZ,
                static n => n.Position.Z,
                to,
                duration,
                static (n, z) =>
                {
                    var p = n.Position;
                    p.Z = z;
                    n.Position = p;
                }
            );

        /// <summary>
        /// <see cref="Node3D.GlobalPosition"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenGlobalPosition(
            this Node3D target,
            Vector3 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector3(
                target,
                runner,
                GodotTweenProperties.GlobalPosition,
                static n => n.GlobalPosition,
                to,
                duration,
                static (n, v) => n.GlobalPosition = v
            );

        /// <summary>
        /// <see cref="Node3D.Rotation"/>（ラジアン）を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenRotation(
            this Node3D target,
            Vector3 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector3(
                target,
                runner,
                TweenProperty.Rotation,
                static n => n.Rotation,
                to,
                duration,
                static (n, v) => n.Rotation = v
            );

        /// <summary>
        /// <see cref="Node3D.RotationDegrees"/>（度数法）を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenRotationDegrees(
            this Node3D target,
            Vector3 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector3(
                target,
                runner,
                GodotTweenProperties.RotationDegrees,
                static n => n.RotationDegrees,
                to,
                duration,
                static (n, v) => n.RotationDegrees = v
            );

        /// <summary>
        /// <see cref="Node3D.Quaternion"/> を球面線形補間（Slerp）で目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenQuaternion(
            this Node3D target,
            Quaternion to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartQuaternion(
                target,
                runner,
                GodotTweenProperties.Quaternion,
                static n => n.Quaternion,
                to,
                duration,
                static (n, v) => n.Quaternion = v
            );

        /// <summary>
        /// <see cref="Node3D.Scale"/> を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenScale(
            this Node3D target,
            Vector3 to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartVector3(
                target,
                runner,
                TweenProperty.Scale,
                static n => n.Scale,
                to,
                duration,
                static (n, v) => n.Scale = v
            );

        /// <summary>
        /// <see cref="Node3D.Scale"/> の X 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenScaleX(
            this Node3D target,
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
        /// <see cref="Node3D.Scale"/> の Y 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenScaleY(
            this Node3D target,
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
        /// <see cref="Node3D.Scale"/> の Z 成分を目標値へ補間する。
        /// </summary>
        public static TweenHandle TweenScaleZ(
            this Node3D target,
            float to,
            float duration,
            TweenRunner? runner = null
        ) =>
            GodotTweenBindingHelper.StartFloat(
                target,
                runner,
                GodotTweenProperties.ScaleZ,
                static n => n.Scale.Z,
                to,
                duration,
                static (n, z) =>
                {
                    var s = n.Scale;
                    s.Z = z;
                    n.Scale = s;
                }
            );
    }
}
