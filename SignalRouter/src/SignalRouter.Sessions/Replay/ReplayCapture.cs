using System;
using System.Collections.Generic;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;

namespace UnityKits.SignalRouter.Sessions.Replay
{
    internal sealed class ReplayCaptureCoordinator : IRecordingCoordinator
    {
        internal sealed class CapturedEntry
        {
            internal AdmissionEvidence? Admission { get; set; }

            internal RecordMaterialization? Before { get; set; }

            internal TerminalEvidence? Terminal { get; set; }

            internal RecordMaterialization? After { get; set; }

            internal bool MaterializationFailed { get; set; }
        }

        private readonly ViewContractRef _recordView;
        private readonly string _scope;
        private readonly Dictionary<RequestId, CapturedEntry> _entries = new Dictionary<RequestId, CapturedEntry>();
        private readonly List<RequestId> _admissionOrder = new List<RequestId>();
        private IRecordObservationServices? _services;

        internal ReplayCaptureCoordinator(ViewContractRef recordView, string scope)
        {
            this._recordView = recordView;
            this._scope = scope;
        }

        internal IReadOnlyList<RequestId> AdmissionOrder => _admissionOrder;

        internal bool TryGet(RequestId request, out CapturedEntry entry) => _entries.TryGetValue(request, out entry!);

        public void Bind(IRecordObservationServices boundServices)
        {
            if (_services != null)
            {
                throw new KernelFaultException("Bind is valid exactly once.");
            }

            _services = boundServices ?? throw new ArgumentNullException(nameof(boundServices));
        }

        public EvidenceReadiness PrepareAdmissionEvidence(AdmissionEvidence evidence)
        {
            Entry(evidence.Request).Admission = evidence;
            _admissionOrder.Add(evidence.Request);
            return EvidenceReadiness.Ready;
        }

        public EvidenceReadiness PrepareEffectPermit(PermitEvidence evidence)
        {
            if (_services!.TryMaterializeView(_recordView, _scope, evidence.Watermark, out var before, out _))
            {
                Entry(evidence.Request).Before = before;
            }
            else
            {
                Entry(evidence.Request).MaterializationFailed = true;
            }

            return EvidenceReadiness.Ready;
        }

        public EvidenceReadiness CommitTerminalEvidence(TerminalEvidence evidence)
        {
            var entry = Entry(evidence.Request);
            entry.Terminal = evidence;

            if (_services!.TryMaterializeView(_recordView, _scope, evidence.AfterWatermark, out var after, out _))
            {
                entry.After = after;
            }
            else
            {
                entry.MaterializationFailed = true;
            }

            return EvidenceReadiness.Ready;
        }

        public EvidenceReadiness PrepareOpenEvidence(OpenEvidence evidence) => EvidenceReadiness.Ready;

        public EvidenceReadiness CommitCloseEvidence(CloseEvidence evidence) => EvidenceReadiness.Ready;

        public BarrierAnswer CommitExternalMutation(BarrierEvidence evidence) => BarrierAnswer.Continue(EvidenceReadiness.Ready);

        public EvidenceReadiness CommitWaitArmed(WaitArmedEvidence evidence) => EvidenceReadiness.Ready;

        public EvidenceReadiness CommitWaitResolved(WaitResolvedEvidence evidence) => EvidenceReadiness.Ready;

        public EvidenceReadiness CommitAssertionEvidence(AssertionEvidence evidence) => EvidenceReadiness.Ready;

        public void NotifyTeardown() { }

        public OutcomeReason? CloseRequested => null;

        public RecordingAdmissionPolicy AdmissionPolicy => RecordingAdmissionPolicy.RefuseUnkeyedTargets;

        public void OfferWaitPoll(WaitPollEvidence evidence) { }

        private CapturedEntry Entry(RequestId request)
        {
            if (!_entries.TryGetValue(request, out var entry))
            {
                entry = new CapturedEntry();
                _entries.Add(request, entry);
            }

            return entry;
        }
    }
}
