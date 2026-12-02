using System;

namespace UnityKits.Foundation.Progress
{
    public sealed class ProgressDefinition<TValue>
    {
        private readonly Func<TValue, float> _projector;

        public ProgressDefinition(Func<TValue, float> projector)
        {
            Throw.IfArgumentNull(projector);
            _projector = projector;
        }

        public float Project(TValue value)
        {
            float fraction = _projector(value);
            if (float.IsNaN(fraction) || fraction < 0f)
            {
                return 0f;
            }

            if (fraction > 1f)
            {
                return 1f;
            }

            return fraction;
        }
    }
}
