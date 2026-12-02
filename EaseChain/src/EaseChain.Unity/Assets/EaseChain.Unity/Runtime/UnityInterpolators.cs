using UnityEngine;

namespace UnityKits.EaseChain.Unity
{
    public struct Vector2Interpolator : ITweenInterpolator<Vector2>
    {
        public Vector2 Zero => Vector2.zero;

        public Vector2 Lerp(Vector2 from, Vector2 to, float t)
        {
            return from + (to - from) * t;
        }

        public Vector2 Add(Vector2 current, Vector2 delta)
        {
            return current + delta;
        }
    }

    public struct Vector3Interpolator : ITweenInterpolator<Vector3>
    {
        public Vector3 Zero => Vector3.zero;

        public Vector3 Lerp(Vector3 from, Vector3 to, float t)
        {
            return from + (to - from) * t;
        }

        public Vector3 Add(Vector3 current, Vector3 delta)
        {
            return current + delta;
        }
    }

    public struct ColorInterpolator : ITweenInterpolator<Color>
    {
        public Color Zero => Color.clear;

        public Color Lerp(Color from, Color to, float t)
        {
            return from + (to - from) * t;
        }

        public Color Add(Color current, Color delta)
        {
            return current + delta;
        }
    }

    public struct QuaternionInterpolator : ITweenInterpolator<Quaternion>
    {
        public Quaternion Zero => Quaternion.identity;

        public Quaternion Lerp(Quaternion from, Quaternion to, float t)
        {
            return Quaternion.SlerpUnclamped(from, to, t);
        }

        public Quaternion Add(Quaternion current, Quaternion delta)
        {
            return delta * current;
        }
    }
}
