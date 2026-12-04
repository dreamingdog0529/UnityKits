using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleEffectExecutor : SideEffectExecutorBase
    {
        public const int SlowEffectFrames = 2;

        private sealed class PendingSetValue
        {
            internal OperationId _operationId;
            internal FieldValue _value;
        }

        private sealed class PendingSlow
        {
            internal OperationId _operationId;
            internal int _remainingFrames;
        }

        private readonly IRegistry _registry;
        private readonly NodeId _target;
        private readonly SampleButtonState _button;
        private readonly List<OperationId> _pendingInvoke = new List<OperationId>();
        private readonly List<PendingSetValue> _pendingSetValue = new List<PendingSetValue>();
        private readonly List<OperationId> _pendingClose = new List<OperationId>();
        private readonly List<PendingSlow> _pendingSlow = new List<PendingSlow>();
        private readonly List<OperationId> _maturedSlow = new List<OperationId>();
        private readonly List<OperationId> _awaitingFence = new List<OperationId>();

        public SampleEffectExecutor(IRegistry registry, NodeId target, SampleButtonState button)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            if (target.IsDefault)
            {
                throw new ArgumentException("The executor requires a non-default target node.", nameof(target));
            }

            _target = target;
            _button = button ?? throw new ArgumentNullException(nameof(button));
        }

        public override SideEffectResolution Execute(SideEffectRequest request)
        {
            var capability = request.Invocation.Capability;
            if (capability.Equals(UiCapabilities.Invoke))
            {
                _pendingInvoke.Add(request.OperationId);
                return SideEffectResolution.Accepted();
            }

            if (capability.Equals(UiCapabilities.SetValue))
            {
                if (!UiCapabilities.TryGetSetValue(request.Payload, out var value))
                {
                    return SideEffectResolution.Rejected(new OutcomeReason("MissingValueArgument"));
                }

                _pendingSetValue.Add(new PendingSetValue { _operationId = request.OperationId, _value = value });
                return SideEffectResolution.Accepted();
            }

            if (capability.Equals(UiCapabilities.Close))
            {
                _pendingClose.Add(request.OperationId);
                return SideEffectResolution.Accepted();
            }

            if (capability.Equals(SampleWorld.SlowInvoke))
            {
                _pendingSlow.Add(new PendingSlow { _operationId = request.OperationId, _remainingFrames = SlowEffectFrames });
                return SideEffectResolution.Accepted();
            }

            return SideEffectResolution.Rejected(new OutcomeReason("UnsupportedCapability"));
        }

        public override void RequestCancel(OperationId operationId)
        {
            if (RemoveOperation(_pendingInvoke, operationId) || RemoveSetValue(operationId) || RemoveOperation(_pendingClose, operationId) || RemoveSlow(operationId))
            {
                ReportCancelled(operationId, CancellationPhase.DuringEffect, "Honored");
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
                _maturedSlow.Add(effect._operationId);
            }
        }

        public override void OnPhaseCompleted(FramePhase phase)
        {
            if (phase == FramePhase.Update)
            {
                foreach (var operationId in _pendingInvoke)
                {
                    _button.InvokeCount++;
                    _button.Label = "invoked-" + _button.InvokeCount;
                    PublishLabel();
                    ReportSucceeded(operationId, UiCapabilities.AppliedProfile, CompletionEvidenceKind.Applied);
                }

                _pendingInvoke.Clear();

                foreach (var pending in _pendingSetValue)
                {
                    _button.Label = pending._value.Kind == FieldValueKind.String ? pending._value.AsString : pending._value.ToString();
                    PublishLabel();
                    ReportSucceeded(pending._operationId, UiCapabilities.AppliedProfile, CompletionEvidenceKind.Applied);
                }

                _pendingSetValue.Clear();

                foreach (var operationId in _pendingClose)
                {
                    _button.Closed = true;
                    _registry.UpdateAttributes(_target, ImmutableArray.CreateRange(new[] { new NodeAttribute("closed", FieldValue.Of(true), Sensitivity.Standard) }), observer: null);
                    _registry.SetCapabilityAvailability(_target, UiCapabilities.Invoke, false, observer: null);
                    _registry.SetCapabilityAvailability(_target, UiCapabilities.SetValue, false, observer: null);
                    ReportSucceeded(operationId, UiCapabilities.AppliedProfile, CompletionEvidenceKind.Applied);
                }

                _pendingClose.Clear();

                foreach (var operationId in _maturedSlow)
                {
                    _button.InvokeCount++;
                    _button.Label = "slow-invoked-" + _button.InvokeCount;
                    PublishLabel();
                    _awaitingFence.Add(operationId);
                }

                _maturedSlow.Clear();
                return;
            }

            if (phase == FramePhase.LateUpdate)
            {
                foreach (var operationId in _awaitingFence)
                {
                    ReportSucceeded(operationId, UiCapabilities.FrameCommittedProfile, CompletionEvidenceKind.FrameCommitted);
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

        private bool RemoveSetValue(OperationId operationId)
        {
            for (var i = 0; i < _pendingSetValue.Count; i++)
            {
                if (_pendingSetValue[i]._operationId.Equals(operationId))
                {
                    _pendingSetValue.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        private bool RemoveSlow(OperationId operationId)
        {
            for (var i = 0; i < _pendingSlow.Count; i++)
            {
                if (_pendingSlow[i]._operationId.Equals(operationId))
                {
                    _pendingSlow.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }
    }
}
