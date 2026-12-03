using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using UnityKits.SignalRouter.AdapterSdk;
using UnityKits.SignalRouter.Codec.Recording;
using UnityKits.SignalRouter.Contracts;
using UnityKits.SignalRouter.Kernel;
using UnityKits.SignalRouter.Replay;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleButtonControl : ControlBase
    {
        private readonly SampleButtonState _state;

        public SampleButtonControl(SampleButtonState state)
            : base("sample-button")
        {
            this._state = state ?? throw new ArgumentNullException(nameof(state));
        }

        public override ControlDescriptor Describe() => new ControlDescriptor("sample-button", ControlKind.Button, ControlOperations.Invoke | ControlOperations.SetValue | ControlOperations.Close, interactable: !_state.Closed, value: FieldValue.Of(_state.Label), label: "Sample button", valueFormat: new ValueFormat(new[] { FieldValueKind.String }, Array.Empty<NamedField>(), new[] { FieldValue.Of("renamed") }));

        public override bool TryInvoke(out string error)
        {
            _state.InvokeCount++;
            error = null;
            return true;
        }

        public override bool TrySetValue(FieldValue value, out string error)
        {
            if (value.Kind != FieldValueKind.String)
            {
                error = "The sample button takes a string label.";
                return false;
            }

            _state.Label = value.AsString;
            error = null;
            return true;
        }

        public override bool TryClose(out string error)
        {
            _state.Closed = true;
            error = null;
            return true;
        }
    }

    public sealed class SampleSliderControl : ControlBase
    {
        private readonly SliderSpec _spec = new SliderSpec(0, 10, 0.5);

        public SampleSliderControl()
            : base("sample-slider") { }

        public double Current { get; private set; } = 2.5;

        public override ControlDescriptor Describe() => new ControlDescriptor("sample-slider", ControlKind.Slider, ControlOperations.SetValue, interactable: true, value: FieldValue.Of(Current), label: "Sample slider", spec: _spec);

        public override bool TrySetValue(FieldValue value, out string error)
        {
            if (!_spec.TryNormalize(value, out var normalized, out error))
            {
                return false;
            }

            Current = normalized.AsFloat;
            return true;
        }
    }

    public sealed class SampleCatalog : ControlCatalog
    {
        private readonly IReadOnlyList<ManifestEntry> _manifest;

        public SampleCatalog(IReadOnlyList<ManifestEntry> manifest)
            : base(ImmutableArray.CreateRange(new[] { SampleWorld.AgentDomain, SampleWorld.HumanDomain, SampleWorld.RecordDomain }))
        {
            this._manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        }

        protected override void RegisterAdditionalBootstrap(IBootstrapRegistry bootstrap)
        {
            bootstrap.RegisterStateSource(new StateSourceRegistration(SampleWorld.CounterSource, new StateSourceContractDescriptor(new StateSourceContractRef(new StateSourceContractId("sample-counter"), UiCapabilities.ContractVersion10), ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));

            bootstrap.RegisterViewContract(new ViewContractDescriptor(SampleWorld.RecordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));

            if (_manifest.Count > 0)
            {
                EnvironmentManifest.RegisterSource(bootstrap, _manifest);
            }
        }
    }

    public sealed class CatalogSampleWorldInstance
    {
        public static readonly IReadOnlyList<ManifestEntry> DefaultManifest = new[] { new ManifestEntry("build", FieldValue.Of("sample-build-1")), new ManifestEntry("data-version", FieldValue.Of(3L)) };

        private CatalogSampleWorldInstance(UnityAdapterHost host, SampleCatalog catalog, SampleButtonState buttonState, SampleSliderControl slider, IReadOnlyList<ManifestEntry> manifest)
        {
            Host = host;
            SampleCatalog = catalog;
            ButtonState = buttonState;
            Slider = slider;
            ManifestEntries = manifest;
        }

        public UnityAdapterHost Host { get; }

        public SampleCatalog SampleCatalog { get; }

        public SampleButtonState ButtonState { get; }

        public SampleSliderControl Slider { get; }

        public KernelRuntime Runtime => Host.Runtime;

        public ControlCatalog Catalog => SampleCatalog;

        public Principal AgentPrincipal => SampleWorld.Agent;

        public ReplayComparisonProfile RecordingProfile => SampleWorld.RecordingProfile();

        public IArtifactStore ArtifactStore => Host.ArtifactStore;

        public byte[] RedactionKey => SampleWorld.RedactionKey;

        public IReplayEnvironmentFactory ReplayEnvironments { get; private set; }

        public IReadOnlyList<ManifestEntry> ManifestEntries { get; }

        public PredicateDefinition DefinitionOf(RecordedPredicateRef predicate)
        {
            if (predicate.Equals(SampleWorld.CountAtLeastOne))
            {
                return SampleWorld.CountPredicate(1);
            }

            if (predicate.Equals(SampleWorld.CountAtLeastTwo))
            {
                return SampleWorld.CountPredicate(2);
            }

            throw new ArgumentException("Not a registered sample predicate: " + predicate, nameof(predicate));
        }

        public static CatalogSampleWorldInstance Create(IEvidenceCoordinator evidence = null, IArtifactStore store = null, IReadOnlyList<ManifestEntry> manifest = null)
        {
            manifest = manifest ?? DefaultManifest;
            var buttonState = new SampleButtonState();
            var slider = new SampleSliderControl();
            var catalog = new SampleCatalog(manifest);
            catalog.Register(new SampleButtonControl(buttonState));
            catalog.Register(slider);
            var ingress = new SampleIngress();
            var options = new UnityAdapterHostOptions("unity-catalog-sample", SampleWorld.RedactionKey, ImmutableArray.CreateRange(new[] { new PrincipalDomainBinding(Principal.WellKnownKinds.AgentSession, SampleWorld.AgentDomain), new PrincipalDomainBinding(Principal.WellKnownKinds.LocalUser, SampleWorld.HumanDomain) }), SampleWorld.RecordDomain, SampleWorld.RecordingProfile()) { ArtifactStore = store, AllowNonDurableStore = store == null };

            var host = UnityAdapterHost.Create(options, catalog, ingress, evidence);
            host.Start(catalog);

            var instance = new CatalogSampleWorldInstance(host, catalog, buttonState, slider, manifest);
            instance.ReplayEnvironments = new CatalogReplayEnvironmentFactory(manifest);

            if (manifest.Count > 0)
            {
                host.Runtime.Ingress.PublishSourceDocument(new SourcePublication(EnvironmentManifest.SourceKey, EnvironmentManifest.BuildDocument(manifest), EventCausation.None));
            }

            return instance;
        }
    }

    [SuppressMessage("Performance", "CA1510", Justification = "ArgumentNullException.ThrowIfNull は Unity の .NET Standard 2.1 プロファイルに存在しないため、明示的な throw を使う。")]
    public sealed class CatalogReplayEnvironmentFactory : IReplayEnvironmentFactory
    {
        private readonly IReadOnlyList<ManifestEntry> _manifest;

        public CatalogReplayEnvironmentFactory(IReadOnlyList<ManifestEntry> manifest)
        {
            this._manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        }

        public IReplayEnvironment Create(EvidenceCut opened, IEvidenceCoordinator evidence)
        {
            if (opened == null)
            {
                throw new ArgumentNullException(nameof(opened));
            }

            if (evidence == null)
            {
                throw new ArgumentNullException(nameof(evidence));
            }

            var instance = CatalogSampleWorldInstance.Create(evidence, store: null, _manifest);
            for (var frame = 0; frame < 120; frame++)
            {
                instance.Host.AdvanceHost.DriveFrame();
                if (!instance.Host.AdvanceHost.LastFrameHadWork)
                {
                    break;
                }
            }

            return new CatalogReplayEnvironment(instance);
        }

        private sealed class CatalogReplayEnvironment : IReplayEnvironment
        {
            private readonly CatalogSampleWorldInstance _world;

            internal CatalogReplayEnvironment(CatalogSampleWorldInstance world)
            {
                this._world = world;
            }

            public KernelRuntime Runtime => _world.Host.Runtime;

            public bool Advance()
            {
                _world.Host.AdvanceHost.DriveFrame();
                return _world.Host.AdvanceHost.LastFrameHadWork;
            }

            public void AdvanceAdmissionOnly()
            {
                _world.Host.Runtime.Advance(new AdvanceBudget(1, long.MaxValue, _world.Host.AdvanceHost.LogicalNow, FramePhase.Update));
            }

            public void Dispose() => _world.Host.TearDown();
        }
    }
}
