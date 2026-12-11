using System;
using Godot;

namespace UnityKits.Audio.Godot
{
    /// <summary>
    /// Godot の座標型および <see cref="Node3D"/> と <see cref="UnityKits.Audio"/> を接続する拡張メソッド群。
    /// </summary>
    public static class AudioGodotExtensions
    {
        /// <summary>
        /// <see cref="Vector3"/> を <see cref="AudioPosition"/> へ変換する。
        /// </summary>
        public static AudioPosition ToAudioPosition(this Vector3 vector) => new(vector.X, vector.Y, vector.Z);

        /// <summary>
        /// <see cref="AudioPosition"/> を <see cref="Vector3"/> へ変換する。
        /// </summary>
        public static Vector3 ToGodotVector3(this AudioPosition position) => new(position.X, position.Y, position.Z);

        /// <summary>
        /// 再生要求の固定再生位置を <see cref="Vector3"/> で設定する。
        /// </summary>
        public static AudioPlayRequest AtPosition(this AudioPlayRequest request, Vector3 position) =>
            request.AtPosition(position.ToAudioPosition());

        /// <summary>
        /// 再生要求の追従対象として <see cref="Node3D"/> を設定する。
        /// </summary>
        public static AudioPlayRequest Follow(this AudioPlayRequest request, Node3D target)
        {
            ArgumentNullException.ThrowIfNull(target);
            return request.Follow(new Node3DPositionSource(target));
        }

        /// <summary>
        /// 再生中ボイスのワールド位置を <see cref="Vector3"/> で更新する。
        /// </summary>
        public static void SetPosition(this AudioPlaybackHandle handle, Vector3 position) =>
            handle.SetPosition(position.ToAudioPosition());
    }
}
