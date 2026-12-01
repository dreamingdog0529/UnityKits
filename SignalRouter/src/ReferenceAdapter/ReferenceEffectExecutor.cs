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

        private readonly INodeRegistry _registry;
        private readonly NodeRef _target;
        private readonly List<EffectPermitToken> _pendingFast = new List<EffectPermitToken>();
        private readonly List<PendingSlowEffect> _pendingSlow = new List<PendingSlowEffect>();
        private readonly List<EffectPermitToken> _maturedSlow = new List<EffectPermitToken>();
        private readonly List<EffectPermitToken> _awaitingFence = new List<EffectPermitToken>();
        private IEffectCompletionSink? _sink;
        private int _applyCounter;

        public ReferenceEffectExecutor(INodeRegistry registry, NodeRef target)
        {
            this._registry = registry ?? throw new ArgumentNullException(nameof(registry));
            if (target.IsDefault)
            {
                throw new ArgumentException(
                    "The executor requires a non-default target node.",
                    nameof(target)
                );
            }

            this._target = target;
        }

        private IEffectCompletionSink Sink =>
            _sink ?? throw new InvalidOperationException("The executor is not attached.");

        public void Attach(IEffectCompletionSink sink) =>
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));

        public void Detach()
        {
            _sink = null;
            _pendingFast.Clear();
            _pendingSlow.Clear();
            _maturedSlow.Clear();
            _awaitingFence.Clear();
        }

        public EffectAdoption Execute(EffectRequest request)
        {
            if (request.Invocation.Contract.Equals(ReferenceWorld.SetLabel))
            {
                _pendingFast.Add(request.Permit);
                return EffectAdoption.Adopted;
            }

            if (request.Invocation.Contract.Equals(ReferenceWorld.SlowSetLabel))
            {
                _pendingSlow.Add(new PendingSlowEffect(request.Permit, SlowEffectFrames));
                return EffectAdoption.Adopted;
            }

            return EffectAdoption.Refused(new FaultCode("UnsupportedCapability"));
        }

        public void RequestCancel(EffectPermitToken permit)
        {
            // キャンセルが効くのは、効果がまだ適用されていない間だけです。
            // いったん変更が出てしまったら、返す義務のある完了こそが本当の答えになります。
            // キャンセルと完了の競合は、カーネルが順序で決着させます。
            if (RemoveToken(_pendingFast, permit) || RemoveSlow(permit))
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
                // エンジンは dispatch された仕事をフレームの中で適用します。それは
                // dispatch した pump が採用を返した後のことです。
                foreach (var permit in _pendingFast)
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
                // ここで初めて、変更が宣言されたフェンスフェーズを生き延びたと言えます。
                // FrameCommitted の証拠をこれより早く報告してはいけません。
                foreach (var permit in _awaitingFence)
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

                _awaitingFence.Clear();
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
            _registry.UpdateAttributes(
                _target,
                ValueArray<NodeAttribute>.From(
                    new[]
                    {
                        new NodeAttribute(
                            "label",
                            FieldValue.Of(prefix + "-" + _applyCounter),
                            Sensitivity.Standard
                        ),
                    }
                ),
                observer: null
            );
        }
    }
}
