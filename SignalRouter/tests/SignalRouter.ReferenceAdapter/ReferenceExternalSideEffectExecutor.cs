using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceExternalSideEffectExecutor : ISideEffectExecutor
    {
        public const int SlowEffectFrames = 2;

        private sealed class PendingSlowEffect
        {
            internal PendingSlowEffect(OperationId operationId, int remainingFrames)
            {
                OperationId = operationId;
                RemainingFrames = remainingFrames;
            }

            internal OperationId OperationId { get; }

            internal int RemainingFrames { get; set; }
        }

        private readonly IRegistry _registry;
        private readonly NodeId _target;
        private readonly List<OperationId> _pendingFast = new List<OperationId>();
        private readonly List<PendingSlowEffect> _pendingSlow = new List<PendingSlowEffect>();
        private readonly List<OperationId> _maturedSlow = new List<OperationId>();
        private readonly List<OperationId> _awaitingFence = new List<OperationId>();
        private ISideEffectCompletionSink? _sink;
        private int _applyCounter;

        public ReferenceExternalSideEffectExecutor(IRegistry registry, NodeId target)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            if (target.IsDefault)
            {
                throw new ArgumentException("The executor requires a non-default target node.", nameof(target));
            }

            _target = target;
        }

        private ISideEffectCompletionSink Sink => _sink ?? throw new InvalidOperationException("The executor is not attached.");

        public void Attach(ISideEffectCompletionSink sink) => _sink = sink ?? throw new ArgumentNullException(nameof(sink));

        public void Detach()
        {
            _sink = null;
            _pendingFast.Clear();
            _pendingSlow.Clear();
            _maturedSlow.Clear();
            _awaitingFence.Clear();
        }

        public SideEffectResolution Execute(SideEffectRequest request)
        {
            if (request.Invocation.Capability.Equals(ReferenceWorld.SetLabel))
            {
                _pendingFast.Add(request.OperationId);
                return SideEffectResolution.Accepted();
            }

            if (request.Invocation.Capability.Equals(ReferenceWorld.SlowSetLabel))
            {
                _pendingSlow.Add(new PendingSlowEffect(request.OperationId, SlowEffectFrames));
                return SideEffectResolution.Accepted();
            }

            return SideEffectResolution.Rejected(new OutcomeReason("UnsupportedCapability"));
        }

        public void RequestCancel(OperationId operationId)
        {
            if (RemoveOperation(_pendingFast, operationId) || RemoveSlow(operationId))
            {
                Sink.ReportCompletion(new SideEffectCompletion(operationId, SideEffectResolution.Cancelled(CancellationPhase.DuringEffect, "Honored")));
            }
        }

        internal void OnFrame()
        {
            for (var i = _pendingSlow.Count - 1; i >= 0; i--)
            {
                var effect = _pendingSlow[i];
                effect.RemainingFrames--;
                if (effect.RemainingFrames > 0)
                {
                    continue;
                }

                _pendingSlow.RemoveAt(i);
                _maturedSlow.Add(effect.OperationId);
            }
        }

        internal void AfterPhase(FramePhase phase)
        {
            if (phase == FramePhase.Update)
            {
                foreach (var operationId in _pendingFast)
                {
                    ApplyLabel("saved");
                    Sink.ReportCompletion(new SideEffectCompletion(operationId, SideEffectResolution.Succeeded(new CompletionEvidence(ReferenceWorld.AppliedProfile, CompletionEvidenceKind.Applied))));
                }

                _pendingFast.Clear();

                foreach (var operationId in _maturedSlow)
                {
                    ApplyLabel("slow-saved");
                    _awaitingFence.Add(operationId);
                }

                _maturedSlow.Clear();
                return;
            }

            if (phase == ReferenceWorld.Descriptor.FencePhase)
            {
                foreach (var operationId in _awaitingFence)
                {
                    Sink.ReportCompletion(new SideEffectCompletion(operationId, SideEffectResolution.Succeeded(new CompletionEvidence(ReferenceWorld.FrameCommittedProfile, CompletionEvidenceKind.FrameCommitted))));
                }

                _awaitingFence.Clear();
            }
        }

        private static bool RemoveOperation(List<OperationId> operations, OperationId operationId)
        {
            for (var i = 0; i < operations.Count; i++)
            {
                if (operations[i].Equals(operationId))
                {
                    operations.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        private bool RemoveSlow(OperationId operationId)
        {
            for (var i = 0; i < _pendingSlow.Count; i++)
            {
                if (_pendingSlow[i].OperationId.Equals(operationId))
                {
                    _pendingSlow.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        private void ApplyLabel(string prefix)
        {
            _applyCounter++;
            _registry.UpdateAttributes(_target, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of(prefix + "-" + _applyCounter), Sensitivity.Standard) }), observer: null);
        }
    }
}
