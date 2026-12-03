using System;
using LitMotion;
using UnityEngine;

namespace UnityKits.LitMotion
{
    public readonly struct ReplacePreviousBuilder<TValue, TOptions, TAdapter>
        where TValue : unmanaged
        where TOptions : unmanaged, IMotionOptions
        where TAdapter : unmanaged, IMotionAdapter<TValue, TOptions>
    {
        private readonly MotionBuilder<TValue, TOptions, TAdapter> _builder;
        private readonly UnityEngine.Object _target;
        private readonly int _property;

        internal ReplacePreviousBuilder(MotionBuilder<TValue, TOptions, TAdapter> builder, UnityEngine.Object target, int property)
        {
            _builder = builder;
            _target = target;
            _property = property;
        }

        public MotionHandle Bind(Action<TValue> action)
        {
            return Claim(_builder.Bind(action));
        }

        public MotionHandle Bind<TState>(TState state, Action<TValue, TState> action)
            where TState : class
        {
            return Claim(_builder.Bind(state, action));
        }

        public MotionHandle RunWithoutBinding()
        {
            return Claim(_builder.RunWithoutBinding());
        }

        public MotionHandle Start(Func<MotionBuilder<TValue, TOptions, TAdapter>, MotionHandle> bind)
        {
            return Claim(bind(_builder));
        }

        private MotionHandle Claim(MotionHandle handle)
        {
            ReplacePreviousRegistry.Claim(_target, _property, handle);
            return handle;
        }
    }
}
