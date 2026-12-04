using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace UnityKits.SignalRouter.Adapters
{
    public enum InputClass
    {
        Managed,
        Observed,
    }

    public readonly struct InputClassification : IEquatable<InputClassification>
    {
        public InputClassification(string inputClass, InputClass classification)
        {
            InputClassCode = ContractGrammar.ValidateIdentifier(inputClass, nameof(inputClass));
            Classification = classification;
        }

        public string InputClassCode { get; }

        public InputClass Classification { get; }

        public bool Equals(InputClassification other) => string.Equals(InputClassCode, other.InputClassCode, StringComparison.Ordinal) && Classification == other.Classification;

        public override bool Equals(object? obj) => obj is InputClassification other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(InputClassCode), (int)Classification);

        public static bool operator ==(InputClassification left, InputClassification right) => left.Equals(right);

        public static bool operator !=(InputClassification left, InputClassification right) => !left.Equals(right);
    }

    public sealed class CapabilityProfileSupport
    {
        public CapabilityProfileSupport(CapabilityId capability, ImmutableArray<string> profiles)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("Support row requires a non-default capability.", nameof(capability));
            }

            if (profiles.IsDefault || profiles.Length == 0)
            {
                throw new ArgumentException("A supported capability declares at least one profile.", nameof(profiles));
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var profile in profiles)
            {
                ContractGrammar.ValidateIdentifier(profile, nameof(profiles));
                if (!seen.Add(profile))
                {
                    throw new ArgumentException("Profiles must be unique per capability.", nameof(profiles));
                }
            }

            Capability = capability;
            Profiles = profiles;
        }

        public CapabilityId Capability { get; }

        public ImmutableArray<string> Profiles { get; }
    }

    public readonly struct CompletionLatencyBound : IEquatable<CompletionLatencyBound>
    {
        public CompletionLatencyBound(string profile, int maxFrames)
        {
            Profile = ContractGrammar.ValidateIdentifier(profile, nameof(profile));

            if (maxFrames < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxFrames), "MaxFrames is at least one.");
            }

            MaxFrames = maxFrames;
        }

        public string Profile { get; }

        public int MaxFrames { get; }

        public bool Equals(CompletionLatencyBound other) => string.Equals(Profile, other.Profile, StringComparison.Ordinal) && MaxFrames == other.MaxFrames;

        public override bool Equals(object? obj) => obj is CompletionLatencyBound other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Profile), MaxFrames);

        public static bool operator ==(CompletionLatencyBound left, CompletionLatencyBound right) => left.Equals(right);

        public static bool operator !=(CompletionLatencyBound left, CompletionLatencyBound right) => !left.Equals(right);
    }

    public sealed class AdapterDescriptor
    {
        public AdapterDescriptor(string adapterId, string version, ImmutableArray<FramePhase> framePhases, FramePhase fencePhase, ImmutableArray<CapabilityProfileSupport> capabilities, int syncExecutionBoundMilliseconds, ImmutableArray<CompletionLatencyBound> completionLatencies, ImmutableArray<InputClassification> inputClassifications)
        {
            AdapterId = ContractGrammar.ValidateIdentifier(adapterId, nameof(adapterId));
            Version = ContractGrammar.ValidateVersion(version, nameof(version));

            if (framePhases.IsDefault || framePhases.Length == 0)
            {
                throw new ArgumentException("An adapter declares at least one frame phase.", nameof(framePhases));
            }

            var phases = new HashSet<FramePhase>();
            foreach (var phase in framePhases)
            {
                if (!phases.Add(phase))
                {
                    throw new ArgumentException("Frame phases must be unique.", nameof(framePhases));
                }
            }

            if (fencePhase.IsDefault || !phases.Contains(fencePhase))
            {
                throw new ArgumentException("The fence phase must be one of the declared frame phases.", nameof(fencePhase));
            }

            if (capabilities.IsDefault)
            {
                throw new ArgumentNullException(nameof(capabilities));
            }

            var capabilityIds = new HashSet<CapabilityId>();
            foreach (var support in capabilities)
            {
                if (!capabilityIds.Add(support.Capability))
                {
                    throw new ArgumentException("Capability support rows must be unique.", nameof(capabilities));
                }
            }

            if (syncExecutionBoundMilliseconds < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(syncExecutionBoundMilliseconds), "The sync bound is at least one millisecond.");
            }

            if (completionLatencies.IsDefault)
            {
                throw new ArgumentNullException(nameof(completionLatencies));
            }

            var latencyProfiles = new HashSet<string>(StringComparer.Ordinal);
            foreach (var latency in completionLatencies)
            {
                if (!latencyProfiles.Add(latency.Profile))
                {
                    throw new ArgumentException("Completion latency rows must be unique per profile.", nameof(completionLatencies));
                }
            }

            var supportedProfiles = new HashSet<string>(StringComparer.Ordinal);
            foreach (var support in capabilities)
            {
                foreach (var profile in support.Profiles)
                {
                    supportedProfiles.Add(profile);
                }
            }

            foreach (var profile in supportedProfiles)
            {
                if (!latencyProfiles.Contains(profile))
                {
                    throw new ArgumentException("Every supported completion profile requires a latency bound.", nameof(completionLatencies));
                }
            }

            foreach (var profile in latencyProfiles)
            {
                if (!supportedProfiles.Contains(profile))
                {
                    throw new ArgumentException("A latency bound must reference a supported completion profile.", nameof(completionLatencies));
                }
            }

            if (inputClassifications.IsDefault)
            {
                throw new ArgumentNullException(nameof(inputClassifications));
            }

            var inputClasses = new HashSet<string>(StringComparer.Ordinal);
            foreach (var classification in inputClassifications)
            {
                if (!inputClasses.Add(classification.InputClassCode))
                {
                    throw new ArgumentException("Input classification rows must be unique.", nameof(inputClassifications));
                }
            }

            FramePhases = framePhases;
            FencePhase = fencePhase;
            Capabilities = capabilities;
            SyncExecutionBoundMilliseconds = syncExecutionBoundMilliseconds;
            CompletionLatencies = completionLatencies;
            InputClassifications = inputClassifications;
        }

        public string AdapterId { get; }

        public string Version { get; }

        public ImmutableArray<FramePhase> FramePhases { get; }

        public FramePhase FencePhase { get; }

        public ImmutableArray<CapabilityProfileSupport> Capabilities { get; }

        public int SyncExecutionBoundMilliseconds { get; }

        public ImmutableArray<CompletionLatencyBound> CompletionLatencies { get; }

        public ImmutableArray<InputClassification> InputClassifications { get; }
    }
}
