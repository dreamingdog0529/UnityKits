using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    internal sealed class ExposureTrackingLookup : IObservationLookup
    {
        private readonly IObservationLookup _inner;

        internal ExposureTrackingLookup(IObservationLookup inner)
        {
            this._inner = inner;
        }

        internal bool OutOfScopeReferenced { get; private set; }

        public ObservationBasis Basis => _inner.Basis;

        internal void ResetExposure() => OutOfScopeReferenced = false;

        public FieldLookup Lookup(FieldPath path)
        {
            var answer = _inner.Lookup(path);
            if (answer.Kind == FieldLookupKind.OutOfScope)
            {
                OutOfScopeReferenced = true;
            }

            return answer;
        }

        public CollectionCountLookup CountCollection(FieldPath path)
        {
            var answer = _inner.CountCollection(path);
            if (answer.Kind == FieldLookupKind.OutOfScope)
            {
                OutOfScopeReferenced = true;
            }

            return answer;
        }
    }
}
