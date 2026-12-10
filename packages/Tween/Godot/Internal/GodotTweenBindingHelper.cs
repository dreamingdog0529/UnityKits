using System;
using Godot;

namespace UnityKits.Tween.Internal
{
    internal static class GodotTweenBindingHelper
    {
        public static TweenRunner ResolveRunner(TweenRunner? runner)
        {
            var resolved = runner ?? TweenRunner.Default;
            resolved.TargetAlivePredicate ??= IsTargetAliveObject;
            return resolved;
        }

        public static void EnsureValidTarget<TTarget>(TTarget target)
            where TTarget : GodotObject
        {
            ArgumentNullException.ThrowIfNull(target);
            ObjectDisposedException.ThrowIf(!IsTargetAlive(target), target);
        }

        public static bool IsTargetAliveObject(object target) =>
            target is not GodotObject godotObj || IsTargetAlive(godotObj);

        public static bool IsTargetAlive(GodotObject? target)
        {
            if (target is null || !GodotObject.IsInstanceValid(target))
            {
                return false;
            }

            return target is not Node node || !node.IsQueuedForDeletion();
        }

        public static TweenHandle StartFloat<TTarget>(
            TTarget target,
            TweenRunner? runner,
            TweenProperty property,
            Func<TTarget, float> getter,
            float to,
            float duration,
            Action<TTarget, float> setter
        )
            where TTarget : GodotObject
        {
            EnsureValidTarget(target);
            var resolvedRunner = ResolveRunner(runner);
            return resolvedRunner.To(target, getter, to, duration, setter).SetLink(target).SetProperty(property);
        }

        public static TweenHandle StartVector2<TTarget>(
            TTarget target,
            TweenRunner? runner,
            TweenProperty property,
            Func<TTarget, Vector2> getter,
            Vector2 to,
            float duration,
            Action<TTarget, Vector2> setter
        )
            where TTarget : GodotObject =>
            StartInterpolated(target, runner, property, getter, to, duration, setter, static (from, targetValue, t) =>
                from.Lerp(targetValue, t)
            );

        public static TweenHandle StartVector3<TTarget>(
            TTarget target,
            TweenRunner? runner,
            TweenProperty property,
            Func<TTarget, Vector3> getter,
            Vector3 to,
            float duration,
            Action<TTarget, Vector3> setter
        )
            where TTarget : GodotObject =>
            StartInterpolated(target, runner, property, getter, to, duration, setter, static (from, targetValue, t) =>
                from.Lerp(targetValue, t)
            );

        public static TweenHandle StartQuaternion<TTarget>(
            TTarget target,
            TweenRunner? runner,
            TweenProperty property,
            Func<TTarget, Quaternion> getter,
            Quaternion to,
            float duration,
            Action<TTarget, Quaternion> setter
        )
            where TTarget : GodotObject =>
            StartInterpolated(target, runner, property, getter, to.Normalized(), duration, setter, SlerpUnclamped);

        public static TweenHandle StartColor<TTarget>(
            TTarget target,
            TweenRunner? runner,
            TweenProperty property,
            Func<TTarget, Color> getter,
            Color to,
            float duration,
            Action<TTarget, Color> setter
        )
            where TTarget : GodotObject =>
            StartInterpolated(target, runner, property, getter, to, duration, setter, static (from, targetValue, t) =>
                new Color(
                    Mathf.Lerp(from.R, targetValue.R, t),
                    Mathf.Lerp(from.G, targetValue.G, t),
                    Mathf.Lerp(from.B, targetValue.B, t),
                    Mathf.Lerp(from.A, targetValue.A, t)
                )
            );

        private static TweenHandle StartInterpolated<TTarget, TValue>(
            TTarget target,
            TweenRunner? runner,
            TweenProperty property,
            Func<TTarget, TValue> getter,
            TValue to,
            float duration,
            Action<TTarget, TValue> setter,
            Func<TValue, TValue, float, TValue> interpolate
        )
            where TTarget : GodotObject
            where TValue : struct
        {
            EnsureValidTarget(target);
            var resolvedRunner = ResolveRunner(runner);
            var state = new InterpolatedState<TTarget, TValue>(target, to, getter, setter, interpolate);
            return resolvedRunner
                .To(
                    state,
                    static _ => 0f,
                    1f,
                    duration,
                    static (s, t) =>
                    {
                        if (!IsTargetAlive(s.Target))
                        {
                            return;
                        }

                        if (!s.Initialized)
                        {
                            s.From = s.Getter(s.Target);
                            s.Initialized = true;
                        }

                        s.Setter(s.Target, s.Interpolate(s.From, s.To, t));
                    }
                )
                .SetLink(target)
                .SetProperty(property);
        }

        private static Quaternion SlerpUnclamped(Quaternion from, Quaternion to, float t)
        {
            var q1 = from.Normalized();
            var q2 = to.Normalized();
            var dot = q1.Dot(q2);
            if (dot < 0f)
            {
                q2 = -q2;
                dot = -dot;
            }

            if (dot > 0.999999f)
            {
                return new Quaternion(
                    Mathf.Lerp(q1.X, q2.X, t),
                    Mathf.Lerp(q1.Y, q2.Y, t),
                    Mathf.Lerp(q1.Z, q2.Z, t),
                    Mathf.Lerp(q1.W, q2.W, t)
                ).Normalized();
            }

            var theta = Mathf.Acos(Mathf.Clamp(dot, -1f, 1f));
            var sinTheta = Mathf.Sin(theta);
            if (sinTheta < 1e-6f)
            {
                return q1;
            }

            var w1 = Mathf.Sin((1f - t) * theta) / sinTheta;
            var w2 = Mathf.Sin(t * theta) / sinTheta;
            return new Quaternion(
                q1.X * w1 + q2.X * w2,
                q1.Y * w1 + q2.Y * w2,
                q1.Z * w1 + q2.Z * w2,
                q1.W * w1 + q2.W * w2
            ).Normalized();
        }

        private sealed class InterpolatedState<TTarget, TValue>
            where TTarget : GodotObject
            where TValue : struct
        {
            public readonly TTarget Target;
            public readonly TValue To;
            public readonly Func<TTarget, TValue> Getter;
            public readonly Action<TTarget, TValue> Setter;
            public readonly Func<TValue, TValue, float, TValue> Interpolate;
            public TValue From;
            public bool Initialized;

            public InterpolatedState(
                TTarget target,
                TValue to,
                Func<TTarget, TValue> getter,
                Action<TTarget, TValue> setter,
                Func<TValue, TValue, float, TValue> interpolate
            )
            {
                Target = target;
                To = to;
                Getter = getter;
                Setter = setter;
                Interpolate = interpolate;
            }
        }
    }
}
