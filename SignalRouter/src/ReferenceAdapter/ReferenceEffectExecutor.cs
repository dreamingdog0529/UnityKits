using System;
using System.Collections.Generic;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceEffectExecutor : IEffectExecutor
    {
        public const int SlowEffectFrames = 2;

        private sealed class PendingSlowEffect
        {
            internal PendingSlowEffect(EffectPermitToken permit, int remainingFrames)
            {
                Permit = permit;
                RemainingFrames = remainingFrames;
            }

            internal EffectPermitToken Permit { get; }

            internal int RemainingFrames { get; set; }
        }

        private readonly INodeRegistry registry;
        private readonly NodeRef target;
        private readonly List<EffectPermitToken> pendingFast = new List<EffectPermitToken>();
        private readonly List<PendingSlowEffect> pendingSlow = new List<PendingSlowEffect>();
        private readonly List<EffectPermitToken> maturedSlow = new List<EffectPermitToken>();
        private readonly List<EffectPermitToken> awaitingFence = new List<EffectPermitToken>();
        private IEffectCompletionSink? sink;
        private int applyCounter;

        public ReferenceEffectExecutor(INodeRegistry registry, NodeRef target)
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
        }

        private IEffectCompletionSink Sink =>
            sink ?? throw new InvalidOperationException("The executor is not attached.");

        public void Attach(IEffectCompletionSink completionSink) =>
            sink = completionSink ?? throw new ArgumentNullException(nameof(completionSink));

        public void Detach()
        {
            sink = null;
            pendingFast.Clear();
            pendingSlow.Clear();
            maturedSlow.Clear();
            awaitingFence.Clear();
        }

        public EffectAdoption Execute(EffectRequest request)
        {
            if (request.Invocation.Contract.Equals(ReferenceWorld.SetLabel))
            {
                pendingFast.Add(request.Permit);
                return EffectAdoption.Adopted;
            }

            if (request.Invocation.Contract.Equals(ReferenceWorld.SlowSetLabel))
            {
                pendingSlow.Add(new PendingSlowEffect(request.Permit, SlowEffectFrames));
                return EffectAdoption.Adopted;
            }

            return EffectAdoption.Refused(new FaultCode("UnsupportedCapability"));
        }

        public void RequestCancel(EffectPermitToken permit)
        {
            // キャンセルが効くのは、効果がまだ適用されていない間だけです。
            // いったん変更が出てしまったら、返す義務のある完了こそが本当の答えになります。
            // キャンセルと完了の競合は、カーネルが順序で決着させます。
            if (RemoveToken(pendingFast, permit) || RemoveSlow(permit))
            {
                Sink.ReportCompletion(
                    new EffectCompletion(
                        permit,
                        EffectResolution.Cancelled(CancellationPhase.DuringEffect, "Honored")
                    )
                );
            }
        }

        internal void OnFrame()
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

        internal void AfterPhase(FramePhase phase)
        {
            if (phase == FramePhase.Update)
            {
                // エンジンは dispatch された仕事をフレームの中で適用します。それは
                // dispatch した pump が採用を返した後のことです。
                foreach (var permit in pendingFast)
                {
                    ApplyLabel("saved");
                    Sink.ReportCompletion(
                        new EffectCompletion(
                            permit,
                            EffectResolution.Succeeded(
                                new CompletionEvidence(
                                    ReferenceWorld.AppliedProfile,
                                    CompletionEvidenceKind.Applied,
                                    default
                                )
                            )
                        )
                    );
                }

                pendingFast.Clear();

                foreach (var permit in maturedSlow)
                {
                    ApplyLabel("slow-saved");
                    awaitingFence.Add(permit);
                }

                maturedSlow.Clear();
                return;
            }

            if (phase == ReferenceWorld.Descriptor.FencePhase)
            {
                // ここで初めて、変更が宣言されたフェンスフェーズを生き延びたと言えます。
                // FrameCommitted の証拠をこれより早く報告してはいけません。
                foreach (var permit in awaitingFence)
                {
                    Sink.ReportCompletion(
                        new EffectCompletion(
                            permit,
                            EffectResolution.Succeeded(
                                new CompletionEvidence(
                                    ReferenceWorld.FrameCommittedProfile,
                                    CompletionEvidenceKind.FrameCommitted,
                                    default
                                )
                            )
                        )
                    );
                }

                awaitingFence.Clear();
            }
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

        private void ApplyLabel(string prefix)
        {
            applyCounter++;
            registry.UpdateAttributes(
                target,
                ValueArray<NodeAttribute>.From(
                    new[]
                    {
                        new NodeAttribute(
                            "label",
                            FieldValue.Of(prefix + "-" + applyCounter),
                            Sensitivity.Standard
                        ),
                    }
                ),
                observer: null
            );
        }
    }
}
