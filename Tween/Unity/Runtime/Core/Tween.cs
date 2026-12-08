using System;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace UnityKits.Tween
{
    public static class Tween
    {
        public static TweenHandle Delay(float duration, Action? onComplete = null) =>
            TweenRunner.Default.Delay(duration, onComplete);

        public static TweenHandle To(float from, float to, float duration, Action<float> setter) =>
            TweenRunner.Default.To(from, to, duration, setter);

        public static TweenHandle To<TState>(
            float from,
            float to,
            float duration,
            TState state,
            Action<TState, float> setter
        )
            where TState : class => TweenRunner.Default.To(from, to, duration, state, setter);

        public static TweenHandle To<TState>(
            TState state,
            Func<TState, float> getter,
            float to,
            float duration,
            Action<TState, float> setter
        )
            where TState : class => TweenRunner.Default.To(state, getter, to, duration, setter);

        public static TweenHandle To(double from, double to, float duration, Action<double> setter) =>
            TweenRunner.Default.To(from, to, duration, setter);

        public static TweenHandle To<TState>(
            double from,
            double to,
            float duration,
            TState state,
            Action<TState, double> setter
        )
            where TState : class => TweenRunner.Default.To(from, to, duration, state, setter);

        public static TweenHandle To<TState>(
            TState state,
            Func<TState, double> getter,
            double to,
            float duration,
            Action<TState, double> setter
        )
            where TState : class => TweenRunner.Default.To(state, getter, to, duration, setter);

        public static TweenHandle To(int from, int to, float duration, Action<int> setter) =>
            TweenRunner.Default.To(from, to, duration, setter);

        public static TweenHandle To<TState>(int from, int to, float duration, TState state, Action<TState, int> setter)
            where TState : class => TweenRunner.Default.To(from, to, duration, state, setter);

        public static TweenHandle To<TState>(
            TState state,
            Func<TState, int> getter,
            int to,
            float duration,
            Action<TState, int> setter
        )
            where TState : class => TweenRunner.Default.To(state, getter, to, duration, setter);

#if UNITY_5_3_OR_NEWER
        public static TweenHandle To(Vector2 from, Vector2 to, float duration, Action<Vector2> setter) =>
            TweenRunner.Default.To(from, to, duration, setter);

        public static TweenHandle To<TState>(
            Vector2 from,
            Vector2 to,
            float duration,
            TState state,
            Action<TState, Vector2> setter
        )
            where TState : class => TweenRunner.Default.To(from, to, duration, state, setter);

        public static TweenHandle To<TState>(
            TState state,
            Func<TState, Vector2> getter,
            Vector2 to,
            float duration,
            Action<TState, Vector2> setter
        )
            where TState : class => TweenRunner.Default.To(state, getter, to, duration, setter);

        public static TweenHandle To(Vector3 from, Vector3 to, float duration, Action<Vector3> setter) =>
            TweenRunner.Default.To(from, to, duration, setter);

        public static TweenHandle To<TState>(
            Vector3 from,
            Vector3 to,
            float duration,
            TState state,
            Action<TState, Vector3> setter
        )
            where TState : class => TweenRunner.Default.To(from, to, duration, state, setter);

        public static TweenHandle To<TState>(
            TState state,
            Func<TState, Vector3> getter,
            Vector3 to,
            float duration,
            Action<TState, Vector3> setter
        )
            where TState : class => TweenRunner.Default.To(state, getter, to, duration, setter);

        public static TweenHandle To(Vector4 from, Vector4 to, float duration, Action<Vector4> setter) =>
            TweenRunner.Default.To(from, to, duration, setter);

        public static TweenHandle To<TState>(
            Vector4 from,
            Vector4 to,
            float duration,
            TState state,
            Action<TState, Vector4> setter
        )
            where TState : class => TweenRunner.Default.To(from, to, duration, state, setter);

        public static TweenHandle To<TState>(
            TState state,
            Func<TState, Vector4> getter,
            Vector4 to,
            float duration,
            Action<TState, Vector4> setter
        )
            where TState : class => TweenRunner.Default.To(state, getter, to, duration, setter);

        public static TweenHandle To(Quaternion from, Quaternion to, float duration, Action<Quaternion> setter) =>
            TweenRunner.Default.To(from, to, duration, setter);

        public static TweenHandle To<TState>(
            Quaternion from,
            Quaternion to,
            float duration,
            TState state,
            Action<TState, Quaternion> setter
        )
            where TState : class => TweenRunner.Default.To(from, to, duration, state, setter);

        public static TweenHandle To<TState>(
            TState state,
            Func<TState, Quaternion> getter,
            Quaternion to,
            float duration,
            Action<TState, Quaternion> setter
        )
            where TState : class => TweenRunner.Default.To(state, getter, to, duration, setter);

        public static TweenHandle To(Color from, Color to, float duration, Action<Color> setter) =>
            TweenRunner.Default.To(from, to, duration, setter);

        public static TweenHandle To<TState>(
            Color from,
            Color to,
            float duration,
            TState state,
            Action<TState, Color> setter
        )
            where TState : class => TweenRunner.Default.To(from, to, duration, state, setter);

        public static TweenHandle To<TState>(
            TState state,
            Func<TState, Color> getter,
            Color to,
            float duration,
            Action<TState, Color> setter
        )
            where TState : class => TweenRunner.Default.To(state, getter, to, duration, setter);

        public static TweenHandle To(Rect from, Rect to, float duration, Action<Rect> setter) =>
            TweenRunner.Default.To(from, to, duration, setter);

        public static TweenHandle To<TState>(
            Rect from,
            Rect to,
            float duration,
            TState state,
            Action<TState, Rect> setter
        )
            where TState : class => TweenRunner.Default.To(from, to, duration, state, setter);

        public static TweenHandle To<TState>(
            TState state,
            Func<TState, Rect> getter,
            Rect to,
            float duration,
            Action<TState, Rect> setter
        )
            where TState : class => TweenRunner.Default.To(state, getter, to, duration, setter);
#endif

        public static TweenSequenceBuilder Sequence() => TweenRunner.Default.Sequence();

        public static TweenTargetScope ForTarget(object target) => TweenRunner.Default.ForTarget(target);

        public static void CancelAll() => TweenRunner.Default.CancelAll();

        public static void CompleteAll() => TweenRunner.Default.CompleteAll();
    }
}
