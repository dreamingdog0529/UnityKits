using System;

namespace UnityKits.SignalRouter
{
    public sealed class CancellationEvidence : IEquatable<CancellationEvidence>
    {
        public CancellationEvidence(long requestedOrder, long observedOrder, CancellationPhase phase, string disposition, bool sideEffectDispatched, bool sideEffectStarted)
        {
            if (observedOrder < requestedOrder)
            {
                throw new ArgumentException("Cancellation cannot be observed at an earlier order than it was requested.", nameof(observedOrder));
            }

            if (phase == CancellationPhase.BeforeEffect && (sideEffectDispatched || sideEffectStarted))
            {
                throw new ArgumentException("A BeforeEffect cancellation implies no side effect was dispatched or started.", nameof(phase));
            }

            if (phase != CancellationPhase.BeforeEffect && (!sideEffectDispatched || !sideEffectStarted))
            {
                throw new ArgumentException("A DuringEffect or AfterEffect cancellation implies the side effect was dispatched and started.", nameof(phase));
            }

            RequestedOrder = requestedOrder;
            ObservedOrder = observedOrder;
            Phase = phase;
            Disposition = ContractGrammar.ValidateCode(disposition, nameof(disposition));
            SideEffectDispatched = sideEffectDispatched;
            SideEffectStarted = sideEffectStarted;
        }

        public long RequestedOrder { get; }

        public long ObservedOrder { get; }

        public CancellationPhase Phase { get; }

        public string Disposition { get; }

        public bool SideEffectDispatched { get; }

        public bool SideEffectStarted { get; }

        public bool Equals(CancellationEvidence? other) => other != null && RequestedOrder == other.RequestedOrder && ObservedOrder == other.ObservedOrder && Phase == other.Phase && string.Equals(Disposition, other.Disposition, StringComparison.Ordinal) && SideEffectDispatched == other.SideEffectDispatched && SideEffectStarted == other.SideEffectStarted;

        public override bool Equals(object? obj) => Equals(obj as CancellationEvidence);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(RequestedOrder.GetHashCode(), ObservedOrder.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, (int)Phase);
            hash = ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(Disposition));
            hash = ContractGrammar.CombineHashes(hash, SideEffectDispatched ? 1 : 0);
            return ContractGrammar.CombineHashes(hash, SideEffectStarted ? 1 : 0);
        }

        public override string ToString() => $"{Phase}({Disposition})";
    }
}
