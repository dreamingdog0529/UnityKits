using System;
using Godot;

namespace UnityKits.Audio.Godot
{
    /// <summary>
    /// <see cref="Node3D"/> のグローバル座標を寿命安全に供給する位置ソース。
    /// </summary>
    public sealed class Node3DPositionSource : IAudioPositionSource
    {
        private readonly Node3D _target;

        /// <summary>
        /// 追従対象の <see cref="Node3D"/> を指定して初期化する。
        /// </summary>
        public Node3DPositionSource(Node3D target)
        {
            ArgumentNullException.ThrowIfNull(target);
            _target = target;
        }

        /// <inheritdoc />
        public bool TryGetPosition(out AudioPosition position)
        {
            if (!GodotObject.IsInstanceValid(_target) || _target.IsQueuedForDeletion())
            {
                position = default;
                return false;
            }

            var globalPosition = _target.IsInsideTree() ? _target.GlobalPosition : _target.Position;
            position = globalPosition.ToAudioPosition();
            return true;
        }
    }
}
