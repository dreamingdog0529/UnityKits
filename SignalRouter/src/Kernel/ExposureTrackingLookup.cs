using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    internal sealed class ExposureTrackingLookup : IObservationLookup
    {
        private readonly IObservationLookup inner;

        internal ExposureTrackingLookup(IObservationLookup inner)
        {
            this.inner = inner;
        }

        internal bool OutOfScopeReferenced { get; private set; }

        public ObservationBasis Basis => inner.Basis;

        internal void ResetExposure() => OutOfScopeReferenced = false;

        public FieldLookup Lookup(FieldPath path)
        {
            var answer = inner.Lookup(path);
            if (answer.Kind == FieldLookupKind.OutOfScope)
            {
                OutOfScopeReferenced = true;
            }

            return answer;
        }

        public CollectionCountLookup CountCollection(FieldPath path)
        {
            var answer = inner.CountCollection(path);
            if (answer.Kind == FieldLookupKind.OutOfScope)
            {
                OutOfScopeReferenced = true;
            }

            return answer;
        }
    }
}
