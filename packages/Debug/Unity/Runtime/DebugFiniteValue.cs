using System;

namespace UnityKits.Debug
{
    internal static class DebugFiniteValue
    {
        public static void Require(double value, string paramName)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(paramName, value, "Value must be finite.");
            }
        }
    }
}
