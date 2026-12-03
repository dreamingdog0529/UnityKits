using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceExternalSideEffectExecutor : IExternalSideEffectExecutor
    {
        public const int SlowEffectFrames = 2;

        private sealed class PendingSlowEffect
        {
            internal PendingSlowEffect(SideEffectPermitToken permit, int remainingFrames)
            {
                Permit = permit;
                RemainingFrames = remainingFrames;
            }

            internal SideEffectPermitToken Permit { get; }

            internal int RemainingFrames { get; set; }
        }

        private readonly INodeRegistry _registry;
        private readonly NodeRef _target;
        private readonly List<SideEffectPermitToken> _pendingFast = new List<SideEffectPermitToken>();
        private readonly List<PendingSlowEffect> _pendingSlow = new List<PendingSlowEffect>();
        private readonly List<SideEffectPermitToken> _maturedSlow = new List<SideEffectPermitToken>();
        private readonly List<SideEffectPermitToken> _awaitingFence = new List<SideEffectPermitToken>();
        private ISideEffectCompletionSink? _sink;
        private int _applyCounter;

        public ReferenceExternalSideEffectExecutor(INodeRegistry registry, NodeRef target)
        {
            this._registry = registry ?? throw new ArgumentNullException(nameof(registry));
            if (target.IsDefault)
            {
                throw new ArgumentException("The executor requires a non-default target node.", nameof(target));
            }

            this._target = target;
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

        public SideEffectAdoption Execute(SideEffectRequest request)
        {
            if (request.Invocation.Capability.Equals(ReferenceWorld.SetLabel))
            {
                _pendingFast.Add(request.Permit);
                return SideEffectAdoption.Adopted;
            }

            if (request.Invocation.Capability.Equals(ReferenceWorld.SlowSetLabel))
            {
                _pendingSlow.Add(new PendingSlowEffect(request.Permit, SlowEffectFrames));
                return SideEffectAdoption.Adopted;
            }

            return SideEffectAdoption.Refused(new OutcomeReason("UnsupportedCapability"));
        }

        public void RequestCancel(SideEffectPermitToken permit)
        {
            if (RemoveToken(_pendingFast, permit) || RemoveSlow(permit))
            {
                Sink.ReportCompletion(new SideEffectCompletion(permit, SideEffectResolution.Cancelled(CancellationPhase.DuringEffect, "Honored")));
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
                _maturedSlow.Add(effect.Permit);
            }
        }

        internal void AfterPhase(FramePhase phase)
        {
            if (phase == FramePhase.Update)
            {
                foreach (var permit in _pendingFast)
                {
                    ApplyLabel("saved");
                    Sink.ReportCompletion(new SideEffectCompletion(permit, SideEffectResolution.Succeeded(new CompletionEvidence(ReferenceWorld.AppliedProfile, CompletionEvidenceKind.Applied, default))));
                }

                _pendingFast.Clear();

                foreach (var permit in _maturedSlow)
                {
                    ApplyLabel("slow-saved");
                    _awaitingFence.Add(permit);
                }

                _maturedSlow.Clear();
                return;
            }

            if (phase == ReferenceWorld.Descriptor.FencePhase)
            {
                foreach (var permit in _awaitingFence)
                {
                    Sink.ReportCompletion(new SideEffectCompletion(permit, SideEffectResolution.Succeeded(new CompletionEvidence(ReferenceWorld.FrameCommittedProfile, CompletionEvidenceKind.FrameCommitted, default))));
                }

                _awaitingFence.Clear();
            }
        }

        private static bool RemoveToken(List<SideEffectPermitToken> tokens, SideEffectPermitToken permit)
        {
            for (var i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Equals(permit))
                {
                    tokens.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        private bool RemoveSlow(SideEffectPermitToken permit)
        {
            for (var i = 0; i < _pendingSlow.Count; i++)
            {
                if (_pendingSlow[i].Permit.Equals(permit))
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
