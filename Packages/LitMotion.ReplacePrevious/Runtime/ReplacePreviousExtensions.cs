using LitMotion;
using UnityEngine;

namespace UnityKits.LitMotion
{
    public static class ReplacePreviousExtensions
    {
        public static ReplacePreviousBuilder<TValue, TOptions, TAdapter> ReplacePrevious<TValue, TOptions, TAdapter>(this MotionBuilder<TValue, TOptions, TAdapter> builder, Object target, int property)
            where TValue : unmanaged
            where TOptions : unmanaged, IMotionOptions
            where TAdapter : unmanaged, IMotionAdapter<TValue, TOptions>
        {
            return new ReplacePreviousBuilder<TValue, TOptions, TAdapter>(builder, target, property);
        }
    }
}
