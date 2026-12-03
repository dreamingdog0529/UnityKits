using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleEffectExecutor : UnityExternalSideEffectExecutorBase
    {
        public const int SlowEffectFrames = 2;

        private sealed class PendingSetValue
        {
            internal SideEffectPermitToken _permit;
            internal FieldValue _value;
        }

        private sealed class PendingSlow
        {
            internal SideEffectPermitToken _permit;
            internal int _remainingFrames;
        }

        private readonly INodeRegistry _registry;
        private readonly NodeRef _target;
        private readonly SampleButtonState _button;
        private readonly List<SideEffectPermitToken> _pendingInvoke = new List<SideEffectPermitToken>();
        private readonly List<PendingSetValue> _pendingSetValue = new List<PendingSetValue>();
        private readonly List<SideEffectPermitToken> _pendingClose = new List<SideEffectPermitToken>();
        private readonly List<PendingSlow> _pendingSlow = new List<PendingSlow>();
        private readonly List<SideEffectPermitToken> _maturedSlow = new List<SideEffectPermitToken>();
        private readonly List<SideEffectPermitToken> _awaitingFence = new List<SideEffectPermitToken>();

        public SampleEffectExecutor(INodeRegistry registry, NodeRef target, SampleButtonState button)
        {
            this._registry = registry ?? throw new ArgumentNullException(nameof(registry));
            if (target.IsDefault)
            {
                throw new ArgumentException("The executor requires a non-default target node.", nameof(target));
            }

            this._target = target;
            this._button = button ?? throw new ArgumentNullException(nameof(button));
        }

        public override SideEffectAdoption Execute(SideEffectRequest request)
        {
            var contract = request.Invocation.Capability;
            if (contract.Equals(UiCapabilities.Invoke))
            {
                _pendingInvoke.Add(request.Permit);
                return SideEffectAdoption.Adopted;
            }

            if (contract.Equals(UiCapabilities.SetValue))
            {
                if (!UiCapabilities.TryGetSetValue(request.Payload, out var value))
                {
                    return SideEffectAdoption.Refused(new OutcomeReason("MissingValueArgument"));
                }

                _pendingSetValue.Add(new PendingSetValue { _permit = request.Permit, _value = value });
                return SideEffectAdoption.Adopted;
            }

            if (contract.Equals(UiCapabilities.Close))
            {
                _pendingClose.Add(request.Permit);
                return SideEffectAdoption.Adopted;
            }

            if (contract.Equals(SampleWorld.SlowInvoke))
            {
                _pendingSlow.Add(new PendingSlow { _permit = request.Permit, _remainingFrames = SlowEffectFrames });
                return SideEffectAdoption.Adopted;
            }

            return SideEffectAdoption.Refused(new OutcomeReason("UnsupportedCapability"));
        }

        public override void RequestCancel(SideEffectPermitToken permit)
        {
            if (RemoveToken(_pendingInvoke, permit) || RemoveSetValue(permit) || RemoveToken(_pendingClose, permit) || RemoveSlow(permit))
            {
                ReportCancelled(permit, CancellationPhase.DuringEffect, "Honored");
            }
        }

        public override void OnFrameBegin()
        {
            for (var i = _pendingSlow.Count - 1; i >= 0; i--)
            {
                var effect = _pendingSlow[i];
                effect._remainingFrames--;
                if (effect._remainingFrames > 0)
                {
                    continue;
                }

                _pendingSlow.RemoveAt(i);
                _maturedSlow.Add(effect._permit);
            }
        }

        public override void OnPhaseCompleted(FramePhase phase)
        {
            if (phase == FramePhase.Update)
            {
                foreach (var permit in _pendingInvoke)
                {
                    _button.InvokeCount++;
                    _button.Label = "invoked-" + _button.InvokeCount;
                    PublishLabel();
                    ReportSucceeded(permit, UiCapabilities.AppliedProfile, CompletionEvidenceKind.Applied);
                }

                _pendingInvoke.Clear();

                foreach (var pending in _pendingSetValue)
                {
                    _button.Label = pending._value.Kind == FieldValueKind.String ? pending._value.AsString : pending._value.ToString();
                    PublishLabel();
                    ReportSucceeded(pending._permit, UiCapabilities.AppliedProfile, CompletionEvidenceKind.Applied);
                }

                _pendingSetValue.Clear();

                foreach (var permit in _pendingClose)
                {
                    _button.Closed = true;
                    _registry.UpdateAttributes(_target, ImmutableArray.CreateRange(new[] { new NodeAttribute("closed", FieldValue.Of(true), Sensitivity.Standard) }), observer: null);
                    _registry.SetCapabilityAvailability(_target, UiCapabilities.Invoke, false, observer: null);
                    _registry.SetCapabilityAvailability(_target, UiCapabilities.SetValue, false, observer: null);
                    ReportSucceeded(permit, UiCapabilities.AppliedProfile, CompletionEvidenceKind.Applied);
                }

                _pendingClose.Clear();

                foreach (var permit in _maturedSlow)
                {
                    _button.InvokeCount++;
                    _button.Label = "slow-invoked-" + _button.InvokeCount;
                    PublishLabel();
                    _awaitingFence.Add(permit);
                }

                _maturedSlow.Clear();
                return;
            }

            if (phase == FramePhase.LateUpdate)
            {
                foreach (var permit in _awaitingFence)
                {
                    ReportSucceeded(permit, UiCapabilities.FrameCommittedProfile, CompletionEvidenceKind.FrameCommitted);
                }

                _awaitingFence.Clear();
            }
        }

        public override void Detach()
        {
            base.Detach();
            _pendingInvoke.Clear();
            _pendingSetValue.Clear();
            _pendingClose.Clear();
            _pendingSlow.Clear();
            _maturedSlow.Clear();
            _awaitingFence.Clear();
        }

        private void PublishLabel()
        {
            _registry.UpdateAttributes(_target, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of(_button.Label), Sensitivity.Standard) }), observer: null);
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

        private bool RemoveSetValue(SideEffectPermitToken permit)
        {
            for (var i = 0; i < _pendingSetValue.Count; i++)
            {
                if (_pendingSetValue[i]._permit.Equals(permit))
                {
                    _pendingSetValue.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        private bool RemoveSlow(SideEffectPermitToken permit)
        {
            for (var i = 0; i < _pendingSlow.Count; i++)
            {
                if (_pendingSlow[i]._permit.Equals(permit))
                {
                    _pendingSlow.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }
    }
}
