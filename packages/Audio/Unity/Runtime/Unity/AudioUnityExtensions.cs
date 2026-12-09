using System;
using UnityEngine;

namespace UnityKits.Audio
{
    public static class AudioUnityExtensions
    {
        public static AudioPosition ToAudioPosition(this Vector3 vector) => new(vector.x, vector.y, vector.z);

        public static Vector3 ToUnityVector3(this AudioPosition position) => new(position.X, position.Y, position.Z);

        public static AudioPlayRequest AtPosition(this AudioPlayRequest request, Vector3 position) =>
            request.AtPosition(position.ToAudioPosition());

        public static AudioPlayRequest Follow(this AudioPlayRequest request, Transform target)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return request.Follow(new TransformPositionSource(target));
        }

        public static void SetPosition(this AudioPlaybackHandle handle, Vector3 position) =>
            handle.SetPosition(position.ToAudioPosition());
    }
}
