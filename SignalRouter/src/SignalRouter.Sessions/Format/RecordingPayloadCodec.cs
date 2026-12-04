using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Codec.Shared;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions
{
    internal static class RecordingPayloadCodec
    {
        private static string CodeOf(InteractionOutcome value) =>
            value switch
            {
                InteractionOutcome.Succeeded => "Succeeded",
                InteractionOutcome.Rejected => "Rejected",
                InteractionOutcome.Faulted => "Faulted",
                InteractionOutcome.Cancelled => "Cancelled",
                InteractionOutcome.OutcomeUnknown => "OutcomeUnknown",
                _ => throw new CodecFormatException("UnknownReasonCode", -1, "Unencodable interaction outcome."),
            };

        private static InteractionOutcome OutcomeOf(string code, int position) =>
            code switch
            {
                "Succeeded" => InteractionOutcome.Succeeded,
                "Rejected" => InteractionOutcome.Rejected,
                "Faulted" => InteractionOutcome.Faulted,
                "Cancelled" => InteractionOutcome.Cancelled,
                "OutcomeUnknown" => InteractionOutcome.OutcomeUnknown,
                _ => throw new CodecFormatException("UnknownReasonCode", position, "Unknown interaction outcome code."),
            };

        private static string CodeOf(CancellationPhase value) =>
            value switch
            {
                CancellationPhase.BeforeEffect => "BeforeEffect",
                CancellationPhase.DuringEffect => "DuringEffect",
                CancellationPhase.AfterEffect => "AfterEffect",
                _ => throw new CodecFormatException("UnknownReasonCode", -1, "Unencodable cancellation phase."),
            };

        private static CancellationPhase PhaseOf(string code, int position) =>
            code switch
            {
                "BeforeEffect" => CancellationPhase.BeforeEffect,
                "DuringEffect" => CancellationPhase.DuringEffect,
                "AfterEffect" => CancellationPhase.AfterEffect,
                _ => throw new CodecFormatException("UnknownReasonCode", position, "Unknown cancellation phase code."),
            };

        private static string CodeOf(PredicateResolution value) =>
            value switch
            {
                PredicateResolution.Satisfied => "Satisfied",
                PredicateResolution.TimedOut => "TimedOut",
                PredicateResolution.Cancelled => "Cancelled",
                PredicateResolution.Faulted => "Faulted",
                PredicateResolution.Unknown => "Unknown",
                _ => throw new CodecFormatException("UnknownReasonCode", -1, "Unencodable predicate resolution."),
            };

        private static PredicateResolution ResolutionOf(string code, int position) =>
            code switch
            {
                "Satisfied" => PredicateResolution.Satisfied,
                "TimedOut" => PredicateResolution.TimedOut,
                "Cancelled" => PredicateResolution.Cancelled,
                "Faulted" => PredicateResolution.Faulted,
                "Unknown" => PredicateResolution.Unknown,
                _ => throw new CodecFormatException("UnknownReasonCode", position, "Unknown predicate resolution code."),
            };

        private static string CodeOf(PostconditionResult value) =>
            value switch
            {
                PostconditionResult.Satisfied => "Satisfied",
                PostconditionResult.False => "False",
                PostconditionResult.TimedOut => "TimedOut",
                PostconditionResult.Unknown => "Unknown",
                _ => throw new CodecFormatException("UnknownReasonCode", -1, "Unencodable postcondition result."),
            };

        private static PostconditionResult PostconditionOf(string code, int position) =>
            code switch
            {
                "Satisfied" => PostconditionResult.Satisfied,
                "False" => PostconditionResult.False,
                "TimedOut" => PostconditionResult.TimedOut,
                "Unknown" => PostconditionResult.Unknown,
                _ => throw new CodecFormatException("UnknownReasonCode", position, "Unknown postcondition code."),
            };

        private static string CodeOf(Provenance value) =>
            value switch
            {
                Provenance.HumanDirected => "HumanDirected",
                Provenance.Automation => "Automation",
                Provenance.Unknown => "Unknown",
                _ => throw new CodecFormatException("UnknownReasonCode", -1, "Unencodable provenance."),
            };

        private static Provenance ProvenanceOf(string code, int position) =>
            code switch
            {
                "HumanDirected" => Provenance.HumanDirected,
                "Automation" => Provenance.Automation,
                "Unknown" => Provenance.Unknown,
                _ => throw new CodecFormatException("UnknownReasonCode", position, "Unknown provenance code."),
            };

        internal static void WriteTimeline(ref PayloadWriter writer, TimelineRecord entry)
        {
            writer.WriteString(entry.Kind);
            switch (entry.Kind)
            {
                case TimelineRecordKinds.WaitPoll:
                    writer.WriteString(entry.Operation.Value);
                    writer.WriteString(entry.Predicate.Id);
                    writer.WriteString(entry.Predicate.Version);
                    writer.WriteInt64(entry.Revision);
                    break;
                case TimelineRecordKinds.Gap:
                    writer.WriteInt64(entry.DroppedCount);
                    break;
                default:
                    throw new CodecFormatException("UnknownReasonCode", -1, "Unencodable timeline kind.");
            }
        }

        internal static TimelineRecord? ReadTimeline(PayloadReader reader)
        {
            var kind = reader.ReadString();
            switch (kind)
            {
                case TimelineRecordKinds.WaitPoll:
                {
                    var operation = new OperationId(reader.ReadString());
                    var predicate = new RecordedPredicateDescriptor(reader.ReadString(), reader.ReadString());
                    var revision = reader.ReadInt64();
                    return TimelineRecord.WaitPoll(operation, predicate, revision);
                }

                case TimelineRecordKinds.Gap:
                    return TimelineRecord.Gap(reader.ReadInt64());

                default:
                    return null;
            }
        }

        internal static void WriteDigest(ref PayloadWriter writer, Digest digest)
        {
            writer.WriteString(digest.Algorithm);
            var bytes = digest.ToArray();
            writer.WriteVaruint(bytes.Length);
            writer.WriteBytes(bytes);
        }

        internal static Digest ReadDigest(PayloadReader reader)
        {
            var algorithm = reader.ReadString();
            var length = reader.ReadCount(1);
            var bytes = new byte[length];
            for (var i = 0; i < length; i++)
            {
                bytes[i] = reader.ReadByte();
            }

            return Digest.From(bytes, algorithm);
        }

        private static void WriteFieldValue(ref PayloadWriter writer, FieldValue value)
        {
            switch (value.Kind)
            {
                case FieldValueKind.Null:
                    writer.WriteString("n");
                    break;
                case FieldValueKind.String:
                    writer.WriteString("s");
                    writer.WriteString(value.AsString);
                    break;
                case FieldValueKind.Integer:
                    writer.WriteString("i");
                    writer.WriteInt64(value.AsInteger);
                    break;
                case FieldValueKind.Boolean:
                    writer.WriteString("b");
                    writer.WriteBool(value.AsBoolean);
                    break;
                case FieldValueKind.Float:
                    writer.WriteString("f");
                    writer.WriteFloatBits(value.AsFloat);
                    break;
                default:
                    // 将来の種類は文法を明示的に広げる。間違ったエンコードへそのまま落ちる形にはしない
                    throw new CodecFormatException("UnknownValueTag", -1, "Unencodable field value kind.");
            }
        }

        private static FieldValue ReadFieldValue(PayloadReader reader)
        {
            var position = reader.Position;
            var tag = reader.ReadString();
            return tag switch
            {
                "n" => FieldValue.Null,
                "s" => FieldValue.Of(reader.ReadString()),
                "i" => FieldValue.Of(reader.ReadInt64()),
                "b" => FieldValue.Of(reader.ReadBool()),
                "f" => FieldValue.Of(reader.ReadFloatBits()),
                _ => throw new CodecFormatException("UnknownValueTag", position, "Unknown field value tag."),
            };
        }

        private static void WriteRecordedArguments(ref PayloadWriter writer, RecordedArguments arguments)
        {
            writer.WriteVaruint(arguments.Fields.Length);
            for (var i = 0; i < arguments.Fields.Length; i++)
            {
                var field = arguments.Fields[i];
                writer.WriteString(field.Name);
                writer.WriteBool(field.IsSecret);
                if (field.IsSecret)
                {
                    writer.WriteString(field.Secret.Value);
                    WriteDigest(ref writer, field.SecretValueDigest);
                }
                else
                {
                    WriteFieldValue(ref writer, field.Value);
                }
            }
        }

        private static RecordedArguments ReadRecordedArguments(PayloadReader reader)
        {
            var count = reader.ReadCount(3);
            var fields = new RecordedArgument[count];
            for (var i = 0; i < count; i++)
            {
                var name = reader.ReadString();
                if (reader.ReadBool())
                {
                    fields[i] = RecordedArgument.OfSecret(name, new SecretReference(reader.ReadString()), ReadDigest(reader));
                }
                else
                {
                    fields[i] = RecordedArgument.OfValue(name, ReadFieldValue(reader));
                }
            }

            return new RecordedArguments(ImmutableArray.CreateRange(fields));
        }

        private static void WriteTarget(ref PayloadWriter writer, TargetReference target)
        {
            if (target.Kind == TargetReferenceKind.AuthorKey)
            {
                writer.WriteString("key");
                writer.WriteString(target.Key);
            }
            else
            {
                writer.WriteString("node");
                writer.WriteString(target.Node.Value);
            }
        }

        private static TargetReference ReadTarget(PayloadReader reader)
        {
            var position = reader.Position;
            var kind = reader.ReadString();
            return kind switch
            {
                "key" => TargetReference.ForKey(reader.ReadString()),
                "node" => TargetReference.ForNode(new NodeId(reader.ReadString())),
                _ => throw new CodecFormatException("UnknownValueTag", position, "Unknown target reference kind."),
            };
        }

        private static void WriteResolvedTarget(ref PayloadWriter writer, ResolvedTarget target)
        {
            writer.WriteString(target.Node.Value);
            writer.WriteOption(target.HasAuthorKey);
            if (target.HasAuthorKey)
            {
                writer.WriteString(target.AuthorKey!);
            }
        }

        private static ResolvedTarget ReadResolvedTarget(PayloadReader reader)
        {
            var node = new NodeId(reader.ReadString());
            string? key = null;
            if (reader.ReadOption())
            {
                key = reader.ReadString();
            }

            return new ResolvedTarget(node, key);
        }

        private static void WriteCausality(ref PayloadWriter writer, Causality causality)
        {
            switch (causality.Kind)
            {
                case CausalityKind.Root:
                    writer.WriteString("root");
                    break;
                case CausalityKind.Continuation:
                    var link = causality.Continuation!.Value;
                    writer.WriteString("continuation");
                    writer.WriteString(link.ParentOperationId.Value);
                    writer.WriteVaruint(link.ContinuationOrdinal);
                    WriteDigest(ref writer, link.SemanticDigest);
                    break;
                default:
                    writer.WriteString("external");
                    writer.WriteOption(causality.ExternalTriggerHint != null);
                    if (causality.ExternalTriggerHint != null)
                    {
                        writer.WriteString(causality.ExternalTriggerHint);
                    }

                    break;
            }
        }

        private static Causality ReadCausality(PayloadReader reader)
        {
            var position = reader.Position;
            var kind = reader.ReadString();
            switch (kind)
            {
                case "root":
                    return Causality.Root();
                case "continuation":
                    return Causality.OfContinuation(new ContinuationLink(new OperationId(reader.ReadString()), reader.ReadVaruint(), ReadDigest(reader)));
                case "external":
                    return Causality.OfExternalTrigger(reader.ReadOption() ? reader.ReadString() : null);
                default:
                    throw new CodecFormatException("UnknownValueTag", position, "Unknown causality kind.");
            }
        }

        private static void WriteContext(ref PayloadWriter writer, InvocationContext context)
        {
            writer.WriteString(context.Principal.Kind);
            writer.WriteString(context.Principal.Id);
            writer.WriteString(context.Origin);
            writer.WriteString(CodeOf(context.Provenance));
            WriteCausality(ref writer, context.Causality);
            writer.WriteOption(context.CorrelationId != null);
            if (context.CorrelationId != null)
            {
                writer.WriteString(context.CorrelationId);
            }
        }

        private static InvocationContext ReadContext(PayloadReader reader)
        {
            var principal = new Principal(reader.ReadString(), reader.ReadString());
            var origin = reader.ReadString();
            var provenancePosition = reader.Position;
            var provenance = ProvenanceOf(reader.ReadString(), provenancePosition);
            var causality = ReadCausality(reader);
            var correlationId = reader.ReadOption() ? reader.ReadString() : null;
            return new InvocationContext(principal, origin, provenance, causality, correlationId);
        }

        internal static void WriteCheckpoint(ref PayloadWriter writer, EvidenceCheckpoint checkpoint)
        {
            writer.WriteString(CheckpointCodeOf(checkpoint.Kind));
            writer.WriteInt64(checkpoint.Sequence);
            switch (checkpoint.Kind)
            {
                case CheckpointKind.RecordingOpened:
                    writer.WriteString(checkpoint.ProfileId);
                    writer.WriteString(checkpoint.ProfileVersion);
                    writer.WriteString(checkpoint.RecordViewId);
                    writer.WriteString(checkpoint.RecordViewVersion);
                    writer.WriteString(checkpoint.RedactionPolicyId);
                    writer.WriteVaruint(checkpoint.CompletionBindings.Length);
                    for (var i = 0; i < checkpoint.CompletionBindings.Length; i++)
                    {
                        var binding = checkpoint.CompletionBindings[i];
                        writer.WriteString(binding.Capability.Value);
                        writer.WriteString(binding.Profile);
                        writer.WriteString(binding.ProfileVersion);
                    }

                    writer.WriteVaruint(checkpoint.StateSourceContracts.Length);
                    for (var i = 0; i < checkpoint.StateSourceContracts.Length; i++)
                    {
                        var binding = checkpoint.StateSourceContracts[i];
                        writer.WriteString(binding.Key);
                        writer.WriteString(binding.ContractId);
                        writer.WriteString(binding.ContractVersion);
                    }

                    writer.WriteVaruint(checkpoint.RecordedPredicates.Length);
                    for (var i = 0; i < checkpoint.RecordedPredicates.Length; i++)
                    {
                        writer.WriteString(checkpoint.RecordedPredicates[i].Id);
                        writer.WriteString(checkpoint.RecordedPredicates[i].Version);
                    }

                    writer.WriteString(checkpoint.InstanceId);
                    WriteDigest(ref writer, checkpoint.BaseSnapshotDigest);
                    break;

                case CheckpointKind.Admitted:
                    writer.WriteString(checkpoint.OperationId.Value);
                    writer.WriteInt64(checkpoint.LogicalOrder);
                    WriteDigest(ref writer, checkpoint.SemanticDigest);
                    writer.WriteString(checkpoint.Invocation.Capability.Value);
                    WriteTarget(ref writer, checkpoint.Invocation.Target);
                    WriteDigest(ref writer, checkpoint.Invocation.ArgumentDigest);
                    WriteRecordedArguments(ref writer, checkpoint.Arguments);
                    WriteResolvedTarget(ref writer, checkpoint.ResolvedTarget);
                    WriteContext(ref writer, checkpoint.Context);
                    break;

                case CheckpointKind.SideEffectDispatched:
                    writer.WriteString(checkpoint.OperationId.Value);
                    writer.WriteInt64(checkpoint.LogicalOrder);
                    writer.WriteInt64(checkpoint.Watermark);
                    WriteDigest(ref writer, checkpoint.BeforeViewDigest);
                    writer.WriteBool(checkpoint.ReusedCheckpointBlob);
                    break;

                case CheckpointKind.Terminal:
                    writer.WriteString(checkpoint.OperationId.Value);
                    writer.WriteInt64(checkpoint.LogicalOrder);
                    writer.WriteString(CodeOf(checkpoint.Outcome));
                    writer.WriteBool(checkpoint.SideEffectDispatched);
                    WriteDigest(ref writer, checkpoint.AfterViewDigest);
                    writer.WriteOption(checkpoint.RejectionReason.HasValue);
                    if (checkpoint.RejectionReason.HasValue)
                    {
                        writer.WriteString(checkpoint.RejectionReason.Value.Value);
                    }

                    writer.WriteOption(checkpoint.FaultCode.HasValue);
                    if (checkpoint.FaultCode.HasValue)
                    {
                        writer.WriteString(checkpoint.FaultCode.Value.Value);
                    }

                    writer.WriteOption(checkpoint.CompletionEvidence != null);
                    if (checkpoint.CompletionEvidence != null)
                    {
                        var completion = checkpoint.CompletionEvidence;
                        writer.WriteString(completion.Profile);
                        writer.WriteString(completion.ProfileVersion);
                        writer.WriteString(completion.Kind.Value);
                        writer.WriteOption(!completion.PayloadDigest.IsDefault);
                        if (!completion.PayloadDigest.IsDefault)
                        {
                            WriteDigest(ref writer, completion.PayloadDigest);
                        }
                    }

                    writer.WriteOption(checkpoint.Postcondition.HasValue);
                    if (checkpoint.Postcondition.HasValue)
                    {
                        writer.WriteString(CodeOf(checkpoint.Postcondition.Value));
                    }

                    writer.WriteOption(checkpoint.Cancellation != null);
                    if (checkpoint.Cancellation != null)
                    {
                        var cancellation = checkpoint.Cancellation;
                        writer.WriteInt64(cancellation.RequestedOrder);
                        writer.WriteInt64(cancellation.ObservedOrder);
                        writer.WriteString(CodeOf(cancellation.Phase));
                        writer.WriteString(cancellation.Disposition);
                        writer.WriteBool(cancellation.SideEffectDispatched);
                        writer.WriteBool(cancellation.SideEffectStarted);
                    }

                    writer.WriteVaruint(checkpoint.Continuations.Length);
                    for (var i = 0; i < checkpoint.Continuations.Length; i++)
                    {
                        var continuation = checkpoint.Continuations[i];
                        writer.WriteVaruint(continuation.Ordinal);
                        WriteDigest(ref writer, continuation.SemanticDigest);
                    }

                    break;

                case CheckpointKind.ExternalMutationBarrier:
                    writer.WriteInt64(checkpoint.LastKnownCleanCheckpoint);
                    writer.WriteInt64(checkpoint.FirstObservedCheckpoint);
                    writer.WriteInt64(checkpoint.RevisionAtDetection);
                    writer.WriteString(checkpoint.SourceHint);
                    writer.WriteVaruint(checkpoint.ContaminatedOperations.Length);
                    for (var i = 0; i < checkpoint.ContaminatedOperations.Length; i++)
                    {
                        writer.WriteString(checkpoint.ContaminatedOperations[i].Value);
                    }

                    break;

                case CheckpointKind.PredicateArmed:
                    writer.WriteString(checkpoint.OperationId.Value);
                    writer.WriteString(checkpoint.Predicate.Id);
                    writer.WriteString(checkpoint.Predicate.Version);
                    WriteDigest(ref writer, checkpoint.OperandsDigest);
                    WriteDigest(ref writer, checkpoint.SemanticDigest);
                    writer.WriteString(checkpoint.ViewScopeId);
                    writer.WriteString(checkpoint.ViewScopeVersion);
                    writer.WriteString(checkpoint.ObservationScope);
                    WriteCausality(ref writer, checkpoint.Causality);
                    writer.WriteInt64(checkpoint.ArmedSequence);
                    break;

                case CheckpointKind.PredicateResolved:
                    writer.WriteString(checkpoint.OperationId.Value);
                    writer.WriteString(CodeOf(checkpoint.Resolution));
                    WriteDigest(ref writer, checkpoint.WitnessOrFinalObservation);
                    writer.WriteInt64(checkpoint.ResolvedSequence);
                    break;

                case CheckpointKind.RecordingClosed:
                    writer.WriteBool(checkpoint.Reason.IsCompleted);
                    if (!checkpoint.Reason.IsCompleted)
                    {
                        writer.WriteString(checkpoint.Reason.Reason.Value);
                    }

                    writer.WriteInt64(checkpoint.DeclaredEventCount);
                    WriteDigest(ref writer, checkpoint.FinalCheckpointDigest);
                    writer.WriteVaruint(checkpoint.DeclaredReachableDigests.Length);
                    for (var i = 0; i < checkpoint.DeclaredReachableDigests.Length; i++)
                    {
                        WriteDigest(ref writer, checkpoint.DeclaredReachableDigests[i]);
                    }

                    break;

                case CheckpointKind.AssertionEvaluated:
                    writer.WriteString(checkpoint.InstanceId);
                    writer.WriteInt64(checkpoint.Watermark);
                    writer.WriteString(checkpoint.ViewId);
                    writer.WriteString(checkpoint.ViewVersion);
                    writer.WriteVaruint(checkpoint.StateSourceTableVersion);
                    writer.WriteString(checkpoint.Scope);
                    writer.WriteString(checkpoint.Domain);
                    WriteDigest(ref writer, checkpoint.SnapshotDigest);
                    writer.WriteBool(checkpoint.CompleteForScope);
                    writer.WriteString(checkpoint.Predicate.Id);
                    writer.WriteString(checkpoint.Predicate.Version);
                    WriteDigest(ref writer, checkpoint.OperandsDigest);
                    writer.WriteVaruint(checkpoint.Clauses.Length);
                    for (var i = 0; i < checkpoint.Clauses.Length; i++)
                    {
                        var clause = checkpoint.Clauses[i];
                        writer.WriteString(clause.ClauseId);
                        writer.WriteString(clause.Expected);
                        writer.WriteString(clause.Actual);
                    }

                    if (checkpoint.PredicateOutcome.Kind == PredicateEvaluationKind.Unevaluable)
                    {
                        writer.WriteString("Unevaluable");
                        writer.WriteString(checkpoint.PredicateOutcome.Reason.Value);
                    }
                    else
                    {
                        writer.WriteString(checkpoint.PredicateOutcome.Kind == PredicateEvaluationKind.Satisfied ? "Satisfied" : "False");
                    }

                    writer.WriteVaruint(checkpoint.WitnessPaths.Length);
                    for (var i = 0; i < checkpoint.WitnessPaths.Length; i++)
                    {
                        writer.WriteString(checkpoint.WitnessPaths[i]);
                    }

                    break;

                default:
                    throw new CodecFormatException("UnknownValueTag", -1, "Unencodable evidence checkpoint kind.");
            }
        }

        internal static EvidenceCheckpoint ReadCheckpoint(PayloadReader reader)
        {
            var position = reader.Position;
            var kindCode = reader.ReadString();
            var sequence = reader.ReadInt64();
            switch (kindCode)
            {
                case "RecordingOpened":
                {
                    var profileId = reader.ReadString();
                    var profileVersion = reader.ReadString();
                    var recordViewId = reader.ReadString();
                    var recordViewVersion = reader.ReadString();
                    var redactionPolicyId = reader.ReadString();
                    var completionCount = reader.ReadCount(3);
                    var completions = new CompletionBinding[completionCount];
                    for (var i = 0; i < completionCount; i++)
                    {
                        completions[i] = new CompletionBinding(new CapabilityId(reader.ReadString()), reader.ReadString(), reader.ReadString());
                    }

                    var sourceCount = reader.ReadCount(3);
                    var sources = new StateSourceBinding[sourceCount];
                    for (var i = 0; i < sourceCount; i++)
                    {
                        sources[i] = new StateSourceBinding(reader.ReadString(), reader.ReadString(), reader.ReadString());
                    }

                    var predicateCount = reader.ReadCount(2);
                    var predicates = new RecordedPredicateDescriptor[predicateCount];
                    for (var i = 0; i < predicateCount; i++)
                    {
                        predicates[i] = new RecordedPredicateDescriptor(reader.ReadString(), reader.ReadString());
                    }

                    return EvidenceCheckpoint.RecordingOpened(sequence, profileId, profileVersion, recordViewId, recordViewVersion, redactionPolicyId, ImmutableArray.CreateRange(completions), ImmutableArray.CreateRange(sources), ImmutableArray.CreateRange(predicates), reader.ReadString(), ReadDigest(reader));
                }

                case "Admitted":
                {
                    var operationId = new OperationId(reader.ReadString());
                    var order = reader.ReadInt64();
                    var semanticDigest = ReadDigest(reader);
                    var capability = new CapabilityId(reader.ReadString());
                    var target = ReadTarget(reader);
                    var argDigest = ReadDigest(reader);
                    var recorded = ReadRecordedArguments(reader);
                    var resolved = ReadResolvedTarget(reader);
                    var context = ReadContext(reader);
                    return EvidenceCheckpoint.Admitted(sequence, operationId, order, semanticDigest, new CapabilityInvocation(capability, target, argDigest), recorded, resolved, context);
                }

                case "SideEffectDispatched":
                    return EvidenceCheckpoint.Dispatched(sequence, new OperationId(reader.ReadString()), reader.ReadInt64(), reader.ReadInt64(), ReadDigest(reader), reader.ReadBool());

                case "Terminal":
                {
                    var operationId = new OperationId(reader.ReadString());
                    var order = reader.ReadInt64();
                    var outcomePosition = reader.Position;
                    var outcome = OutcomeOf(reader.ReadString(), outcomePosition);
                    var sideEffectDispatched = reader.ReadBool();
                    var afterView = ReadDigest(reader);
                    OutcomeReason? rejection = null;
                    if (reader.ReadOption())
                    {
                        rejection = new OutcomeReason(reader.ReadString());
                    }

                    OutcomeReason? fault = null;
                    if (reader.ReadOption())
                    {
                        fault = new OutcomeReason(reader.ReadString());
                    }

                    CompletionEvidence? completion = null;
                    if (reader.ReadOption())
                    {
                        var profile = reader.ReadString();
                        var profileVersion = reader.ReadString();
                        var kind = new CompletionEvidenceKind(reader.ReadString());
                        var payloadDigest = reader.ReadOption() ? ReadDigest(reader) : default;
                        completion = new CompletionEvidence(profile, kind, payloadDigest, profileVersion);
                    }

                    PostconditionResult? postcondition = null;
                    if (reader.ReadOption())
                    {
                        var postconditionPosition = reader.Position;
                        postcondition = PostconditionOf(reader.ReadString(), postconditionPosition);
                    }

                    CancellationEvidence? cancellation = null;
                    if (reader.ReadOption())
                    {
                        var requested = reader.ReadInt64();
                        var observed = reader.ReadInt64();
                        var phasePosition = reader.Position;
                        var phase = PhaseOf(reader.ReadString(), phasePosition);
                        cancellation = new CancellationEvidence(requested, observed, phase, reader.ReadString(), reader.ReadBool(), reader.ReadBool());
                    }

                    var continuationCount = reader.ReadCount(2);
                    var continuations = new PendingContinuation[continuationCount];
                    for (var i = 0; i < continuationCount; i++)
                    {
                        continuations[i] = new PendingContinuation(reader.ReadVaruint(), ReadDigest(reader));
                    }

                    return EvidenceCheckpoint.Terminal(sequence, operationId, order, outcome, sideEffectDispatched, afterView, rejection, fault, completion, postcondition, cancellation, ImmutableArray.CreateRange(continuations));
                }

                case "ExternalMutationBarrier":
                {
                    var lastClean = reader.ReadInt64();
                    var firstObserved = reader.ReadInt64();
                    var revision = reader.ReadInt64();
                    var hint = reader.ReadString();
                    var count = reader.ReadCount(1);
                    var operations = new OperationId[count];
                    for (var i = 0; i < count; i++)
                    {
                        operations[i] = new OperationId(reader.ReadString());
                    }

                    return EvidenceCheckpoint.ExternalMutationBarrier(sequence, lastClean, firstObserved, revision, hint, ImmutableArray.CreateRange(operations));
                }

                case "PredicateArmed":
                    return EvidenceCheckpoint.PredicateArmed(sequence, new OperationId(reader.ReadString()), new RecordedPredicateDescriptor(reader.ReadString(), reader.ReadString()), ReadDigest(reader), ReadDigest(reader), reader.ReadString(), reader.ReadString(), reader.ReadString(), ReadCausality(reader), reader.ReadInt64());

                case "PredicateResolved":
                {
                    var operation = new OperationId(reader.ReadString());
                    var resolutionPosition = reader.Position;
                    var resolution = ResolutionOf(reader.ReadString(), resolutionPosition);
                    return EvidenceCheckpoint.PredicateResolved(sequence, operation, resolution, ReadDigest(reader), reader.ReadInt64());
                }

                case "RecordingClosed":
                {
                    var completed = reader.ReadBool();
                    var reason = completed ? RecordingCloseReason.Completed : RecordingCloseReason.Incomplete(new OutcomeReason(reader.ReadString()));
                    var declaredCount = reader.ReadInt64();
                    var finalCheckpoint = ReadDigest(reader);
                    var reachableCount = reader.ReadCount(2);
                    var reachable = new Digest[reachableCount];
                    for (var i = 0; i < reachableCount; i++)
                    {
                        reachable[i] = ReadDigest(reader);
                    }

                    return EvidenceCheckpoint.RecordingClosed(sequence, reason, declaredCount, finalCheckpoint, ImmutableArray.CreateRange(reachable));
                }

                case "AssertionEvaluated":
                {
                    var instanceId = reader.ReadString();
                    var watermark = reader.ReadInt64();
                    var viewId = reader.ReadString();
                    var viewVersion = reader.ReadString();
                    var tableVersion = reader.ReadVaruint();
                    var scope = reader.ReadString();
                    var domain = reader.ReadString();
                    var snapshot = ReadDigest(reader);
                    var complete = reader.ReadBool();
                    var predicate = new RecordedPredicateDescriptor(reader.ReadString(), reader.ReadString());
                    var operands = ReadDigest(reader);
                    var clauseCount = reader.ReadCount(3);
                    var clauses = new ClauseEvaluation[clauseCount];
                    for (var i = 0; i < clauseCount; i++)
                    {
                        clauses[i] = new ClauseEvaluation(reader.ReadString(), reader.ReadString(), reader.ReadString());
                    }

                    var outcomePosition = reader.Position;
                    var outcomeCode = reader.ReadString();
                    var outcome = outcomeCode switch
                    {
                        "Satisfied" => PredicateEvaluationOutcome.Satisfied,
                        "False" => PredicateEvaluationOutcome.False,
                        "Unevaluable" => PredicateEvaluationOutcome.Unevaluable(new OutcomeReason(reader.ReadString())),
                        _ => throw new CodecFormatException("UnknownReasonCode", outcomePosition, "Unknown evaluation outcome code."),
                    };
                    var witnessCount = reader.ReadCount(1);
                    var witnesses = new string[witnessCount];
                    for (var i = 0; i < witnessCount; i++)
                    {
                        witnesses[i] = reader.ReadString();
                    }

                    return EvidenceCheckpoint.AssertionEvaluated(sequence, instanceId, watermark, viewId, viewVersion, tableVersion, scope, domain, snapshot, complete, predicate, operands, ImmutableArray.CreateRange(clauses), outcome, ImmutableArray.CreateRange(witnesses));
                }

                default:
                    throw new CodecFormatException("UnknownValueTag", position, "Unknown evidence checkpoint code.");
            }
        }

        internal static void WriteProfile(ref PayloadWriter writer, ReplayComparisonProfile profile)
        {
            writer.WriteString(profile.ProfileId);
            writer.WriteString(profile.Version);
            writer.WriteString(profile.RecordViewId);
            writer.WriteString(profile.RecordViewVersion);
            writer.WriteString(profile.Scope);
            writer.WriteString(profile.RedactionPolicyId);
            writer.WriteString(profile.NodeMatching);
            writer.WriteVaruint(profile.NodeRules.Length);
            for (var i = 0; i < profile.NodeRules.Length; i++)
            {
                writer.WriteString(profile.NodeRules[i].RoleCode);
                WriteStrings(ref writer, profile.NodeRules[i].Fields);
            }

            writer.WriteVaruint(profile.SourceRules.Length);
            for (var i = 0; i < profile.SourceRules.Length; i++)
            {
                writer.WriteString(profile.SourceRules[i].Source);
                WriteStrings(ref writer, profile.SourceRules[i].Fields);
            }

            writer.WriteVaruint(profile.ItemKeyRules.Length);
            for (var i = 0; i < profile.ItemKeyRules.Length; i++)
            {
                writer.WriteString(profile.ItemKeyRules[i].CollectionPath);
                writer.WriteString(profile.ItemKeyRules[i].KeyField);
            }

            writer.WriteVaruint(profile.CollectionRules.Length);
            for (var i = 0; i < profile.CollectionRules.Length; i++)
            {
                writer.WriteString(profile.CollectionRules[i].FieldPath);
                writer.WriteString(
                    profile.CollectionRules[i].Comparison switch
                    {
                        CollectionComparison.Ordered => "Ordered",
                        CollectionComparison.Set => "Set",
                        _ => "Multiset",
                    }
                );
            }

            writer.WriteVaruint(profile.NormalizationRules.Length);
            for (var i = 0; i < profile.NormalizationRules.Length; i++)
            {
                writer.WriteString(profile.NormalizationRules[i].FieldPath);
                writer.WriteString(profile.NormalizationRules[i].NormalizerCode);
            }

            writer.WriteBool(profile.RequireCompleteForScope);
            writer.WriteVaruint(profile.ExtensionPolicies.Length);
            for (var i = 0; i < profile.ExtensionPolicies.Length; i++)
            {
                writer.WriteString(profile.ExtensionPolicies[i].ExtensionId);
                writer.WriteBool(profile.ExtensionPolicies[i].Mandatory);
            }

            WriteStrings(ref writer, profile.ProjectableFromVersions);
        }

        internal static ReplayComparisonProfile ReadProfile(PayloadReader reader)
        {
            var profileId = reader.ReadString();
            var version = reader.ReadString();
            var recordViewId = reader.ReadString();
            var recordViewVersion = reader.ReadString();
            var scope = reader.ReadString();
            var redactionPolicyId = reader.ReadString();
            var matching = reader.ReadString();

            var nodeCount = reader.ReadCount(2);
            var nodeRules = new ComparedNodeRule[nodeCount];
            for (var i = 0; i < nodeCount; i++)
            {
                nodeRules[i] = new ComparedNodeRule(reader.ReadString(), ReadStrings(reader));
            }

            var sourceCount = reader.ReadCount(2);
            var sourceRules = new ComparedSourceRule[sourceCount];
            for (var i = 0; i < sourceCount; i++)
            {
                sourceRules[i] = new ComparedSourceRule(reader.ReadString(), ReadStrings(reader));
            }

            var itemKeyCount = reader.ReadCount(2);
            var itemKeyRules = new ItemKeyRule[itemKeyCount];
            for (var i = 0; i < itemKeyCount; i++)
            {
                itemKeyRules[i] = new ItemKeyRule(reader.ReadString(), reader.ReadString());
            }

            var collectionCount = reader.ReadCount(2);
            var collectionRules = new CollectionRule[collectionCount];
            for (var i = 0; i < collectionCount; i++)
            {
                var path = reader.ReadString();
                var comparisonPosition = reader.Position;
                var comparison = reader.ReadString() switch
                {
                    "Ordered" => CollectionComparison.Ordered,
                    "Set" => CollectionComparison.Set,
                    "Multiset" => CollectionComparison.Multiset,
                    _ => throw new CodecFormatException("UnknownReasonCode", comparisonPosition, "Unknown collection comparison code."),
                };
                collectionRules[i] = new CollectionRule(path, comparison);
            }

            var normalizationCount = reader.ReadCount(2);
            var normalizationRules = new NormalizationRule[normalizationCount];
            for (var i = 0; i < normalizationCount; i++)
            {
                normalizationRules[i] = new NormalizationRule(reader.ReadString(), reader.ReadString());
            }

            var requireComplete = reader.ReadBool();
            var extensionCount = reader.ReadCount(2);
            var extensions = new ExtensionPolicy[extensionCount];
            for (var i = 0; i < extensionCount; i++)
            {
                extensions[i] = new ExtensionPolicy(reader.ReadString(), reader.ReadBool());
            }

            var versions = ReadStrings(reader);

            return new ReplayComparisonProfile(
                profileId,
                version,
                recordViewId,
                recordViewVersion,
                scope,
                redactionPolicyId,
                matching,
                ImmutableArray.CreateRange(nodeRules),
                ImmutableArray.CreateRange(sourceRules),
                ImmutableArray.CreateRange(itemKeyRules),
                ImmutableArray.CreateRange(collectionRules),
                ImmutableArray.CreateRange(normalizationRules),
                requireComplete,
                ImmutableArray.CreateRange(extensions),
                versions
            );
        }

        private static void WriteStrings(ref PayloadWriter writer, ImmutableArray<string> values)
        {
            writer.WriteVaruint(values.Length);
            for (var i = 0; i < values.Length; i++)
            {
                writer.WriteString(values[i]);
            }
        }

        private static ImmutableArray<string> ReadStrings(PayloadReader reader)
        {
            var count = reader.ReadCount(1);
            var values = new string[count];
            for (var i = 0; i < count; i++)
            {
                values[i] = reader.ReadString();
            }

            return ImmutableArray.CreateRange(values);
        }

        private static string CheckpointCodeOf(CheckpointKind kind) =>
            kind switch
            {
                CheckpointKind.RecordingOpened => "RecordingOpened",
                CheckpointKind.Admitted => "Admitted",
                CheckpointKind.SideEffectDispatched => "SideEffectDispatched",
                CheckpointKind.Terminal => "Terminal",
                CheckpointKind.ExternalMutationBarrier => "ExternalMutationBarrier",
                CheckpointKind.PredicateArmed => "PredicateArmed",
                CheckpointKind.PredicateResolved => "PredicateResolved",
                CheckpointKind.RecordingClosed => "RecordingClosed",
                CheckpointKind.AssertionEvaluated => "AssertionEvaluated",
                _ => throw new CodecFormatException("UnknownValueTag", -1, "Unencodable evidence checkpoint kind."),
            };
    }
}
