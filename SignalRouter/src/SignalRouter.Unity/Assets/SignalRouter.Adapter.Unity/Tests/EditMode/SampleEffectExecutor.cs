using System;
using System.Collections.Generic;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleEffectExecutor : UnityEffectExecutorBase
    {
        public const int SlowEffectFrames = 2;

        private sealed class PendingSetValue
        {
            internal EffectPermitToken Permit;
            internal FieldValue Value;
        }

        private sealed class PendingSlow
        {
            internal EffectPermitToken Permit;
            internal int RemainingFrames;
        }

        private readonly INodeRegistry registry;
        private readonly NodeRef target;
        private readonly SampleButtonState button;
        private readonly List<EffectPermitToken> pendingInvoke = new List<EffectPermitToken>();
        private readonly List<PendingSetValue> pendingSetValue = new List<PendingSetValue>();
        private readonly List<EffectPermitToken> pendingClose = new List<EffectPermitToken>();
        private readonly List<PendingSlow> pendingSlow = new List<PendingSlow>();
        private readonly List<EffectPermitToken> maturedSlow = new List<EffectPermitToken>();
        private readonly List<EffectPermitToken> awaitingFence = new List<EffectPermitToken>();

        public SampleEffectExecutor(
            INodeRegistry registry,
            NodeRef target,
            SampleButtonState button
        )
        {
            this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
            if (target.IsDefault)
            {
                throw new ArgumentException(
                    "The executor requires a non-default target node.",
                    nameof(target)
                );
            }

            this.target = target;
            this.button = button ?? throw new ArgumentNullException(nameof(button));
        }

        public override EffectAdoption Execute(EffectRequest request)
        {
            var contract = request.Invocation.Contract;
            if (contract.Equals(UiCapabilities.Invoke))
            {
                pendingInvoke.Add(request.Permit);
                return EffectAdoption.Adopted;
            }

            if (contract.Equals(UiCapabilities.SetValue))
            {
                if (!UiCapabilities.TryGetSetValue(request.Payload, out var value))
                {
                    return EffectAdoption.Refused(new FaultCode("MissingValueArgument"));
                }

                pendingSetValue.Add(new PendingSetValue { Permit = request.Permit, Value = value });
                return EffectAdoption.Adopted;
            }

            if (contract.Equals(UiCapabilities.Close))
            {
                pendingClose.Add(request.Permit);
                return EffectAdoption.Adopted;
            }

            if (contract.Equals(SampleWorld.SlowInvoke))
            {
                pendingSlow.Add(
                    new PendingSlow { Permit = request.Permit, RemainingFrames = SlowEffectFrames }
                );
                return EffectAdoption.Adopted;
            }

            return EffectAdoption.Refused(new FaultCode("UnsupportedCapability"));
        }

        public override void RequestCancel(EffectPermitToken permit)
        {
            // キャンセルが効くのは、効果がまだ適用されていない間だけです。
            // いったん変更が出てしまったら、返す義務のある完了こそが本当の答えになります。
            // キャンセルと完了の競合は、カーネルが順序で決着させます。
            if (
                RemoveToken(pendingInvoke, permit)
                || RemoveSetValue(permit)
                || RemoveToken(pendingClose, permit)
                || RemoveSlow(permit)
            )
            {
                ReportCancelled(permit, CancellationPhase.DuringEffect, "Honored");
            }
        }

        public override void OnFrameBegin()
        {
            for (var i = pendingSlow.Count - 1; i >= 0; i--)
            {
                var effect = pendingSlow[i];
                effect.RemainingFrames--;
                if (effect.RemainingFrames > 0)
                {
                    continue;
                }

                pendingSlow.RemoveAt(i);
                maturedSlow.Add(effect.Permit);
            }
        }

        public override void OnPhaseCompleted(FramePhase phase)
        {
            if (phase == FramePhase.Update)
            {
                foreach (var permit in pendingInvoke)
                {
                    button.InvokeCount++;
                    button.Label = "invoked-" + button.InvokeCount;
                    PublishLabel();
                    ReportSucceeded(
                        permit,
                        UiCapabilities.AppliedProfile,
                        CompletionEvidenceKind.Applied
                    );
                }

                pendingInvoke.Clear();

                foreach (var pending in pendingSetValue)
                {
                    button.Label =
                        pending.Value.Kind == FieldValueKind.String
                            ? pending.Value.AsString
                            : pending.Value.ToString();
                    PublishLabel();
                    ReportSucceeded(
                        pending.Permit,
                        UiCapabilities.AppliedProfile,
                        CompletionEvidenceKind.Applied
                    );
                }

                pendingSetValue.Clear();

                foreach (var permit in pendingClose)
                {
                    button.Closed = true;
                    registry.UpdateAttributes(
                        target,
                        ValueArray<NodeAttribute>.From(
                            new[]
                            {
                                new NodeAttribute(
                                    "closed",
                                    FieldValue.Of(true),
                                    Sensitivity.Standard
                                ),
                            }
                        ),
                        observer: null
                    );
                    registry.SetCapabilityAvailability(
                        target,
                        UiCapabilities.Invoke,
                        false,
                        observer: null
                    );
                    registry.SetCapabilityAvailability(
                        target,
                        UiCapabilities.SetValue,
                        false,
                        observer: null
                    );
                    ReportSucceeded(
                        permit,
                        UiCapabilities.AppliedProfile,
                        CompletionEvidenceKind.Applied
                    );
                }

                pendingClose.Clear();

                foreach (var permit in maturedSlow)
                {
                    button.InvokeCount++;
                    button.Label = "slow-invoked-" + button.InvokeCount;
                    PublishLabel();
                    awaitingFence.Add(permit);
                }

                maturedSlow.Clear();
                return;
            }

            if (phase == FramePhase.LateUpdate)
            {
                // ここで初めて、変更が宣言されたフェンスフェーズを生き延びたと言えます。
                // FrameCommitted の証拠をこれより早く報告してはいけません。
                foreach (var permit in awaitingFence)
                {
                    ReportSucceeded(
                        permit,
                        UiCapabilities.FrameCommittedProfile,
                        CompletionEvidenceKind.FrameCommitted
                    );
                }

                awaitingFence.Clear();
            }
        }

        public override void Detach()
        {
            base.Detach();
            pendingInvoke.Clear();
            pendingSetValue.Clear();
            pendingClose.Clear();
            pendingSlow.Clear();
            maturedSlow.Clear();
            awaitingFence.Clear();
        }

        private void PublishLabel()
        {
            registry.UpdateAttributes(
                target,
                ValueArray<NodeAttribute>.From(
                    new[]
                    {
                        new NodeAttribute(
                            "label",
                            FieldValue.Of(button.Label),
                            Sensitivity.Standard
                        ),
                    }
                ),
                observer: null
            );
        }

        private static bool RemoveToken(List<EffectPermitToken> tokens, EffectPermitToken permit)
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

        private bool RemoveSetValue(EffectPermitToken permit)
        {
            for (var i = 0; i < pendingSetValue.Count; i++)
            {
                if (pendingSetValue[i].Permit.Equals(permit))
                {
                    pendingSetValue.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        private bool RemoveSlow(EffectPermitToken permit)
        {
            for (var i = 0; i < pendingSlow.Count; i++)
            {
                if (pendingSlow[i].Permit.Equals(permit))
                {
                    pendingSlow.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }
    }
}
