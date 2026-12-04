using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class SampleButtonControl : ControlBase
    {
        private readonly SampleButtonState _state;

        public SampleButtonControl(SampleButtonState state)
            : base("sample-button")
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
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
            : base(new[] { SampleWorld.AgentDomain, SampleWorld.HumanDomain, SampleWorld.RecordDomain })
        {
            _manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        }

        protected override void RegisterAdditional(IRegistry registry)
        {
            registry.RegisterStateSource(new StateSourceRegistration(SampleWorld.CounterSource, new StateSourceContractDescriptor("sample-counter", ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));

            registry.RegisterViewContract(new ViewContractDescriptor(SampleWorld.RecordView, ViewFamily.Record, ViewContractDescriptor.RootScope, maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));

            if (_manifest.Count > 0)
            {
                EnvironmentManifest.RegisterSource(registry, _manifest);
            }
        }
    }

    public sealed class CatalogSampleWorldInstance
    {
        public static readonly IReadOnlyList<ManifestEntry> DefaultManifest = new[] { new ManifestEntry("build", FieldValue.Of("sample-build-1")), new ManifestEntry("data-version", FieldValue.Of(3L)) };

        private static int _instanceCounter;

        private bool _tornDown;

        private CatalogSampleWorldInstance(SignalRouterKernel kernel, UnityAdvanceHost advanceHost, SampleCatalog catalog, SampleButtonState buttonState, SampleSliderControl slider, ISessionStore sessionStore, IReadOnlyList<ManifestEntry> manifest)
        {
            Kernel = kernel;
            AdvanceHost = advanceHost;
            Catalog = catalog;
            ButtonState = buttonState;
            Slider = slider;
            SessionStore = sessionStore;
            ManifestEntries = manifest;
        }

        public SignalRouterKernel Kernel { get; }

        public UnityAdvanceHost AdvanceHost { get; }

        public SampleCatalog Catalog { get; }

        public SampleButtonState ButtonState { get; }

        public SampleSliderControl Slider { get; }

        public ISessionStore SessionStore { get; }

        public IReadOnlyList<ManifestEntry> ManifestEntries { get; }

        public static CatalogSampleWorldInstance Create(ISessionStore store = null, IReadOnlyList<ManifestEntry> manifest = null)
        {
            manifest ??= DefaultManifest;
            var clock = new UnityMonotonicClock();
            store ??= new InMemorySessionStore();
            var recorder = new DurableSessionRecorder(store, new RecordingOptions(SampleWorld.RecordingProfile(), allowNonDurableStore: true));

            var instance = Interlocked.Increment(ref _instanceCounter);
            var options = new SignalRouterOptions
            {
                Clock = clock,
                InstanceId = "unity-catalog-sample-" + instance,
                StateCodec = DeterministicStateCodec.Default,
                Recorder = recorder,
                Security = new SecurityOptions(defaultRecordDomain: SampleWorld.RecordDomain, principalDomains: new Dictionary<string, string>(StringComparer.Ordinal) { [Principal.WellKnownKinds.AgentSession] = SampleWorld.AgentDomain, [Principal.WellKnownKinds.LocalUser] = SampleWorld.HumanDomain }, defaultPrincipalDomain: SampleWorld.AgentDomain),
                Redaction = new RedactionOptions(SampleWorld.RedactionKey, SampleWorld.RedactionPolicy),
                Logger = NullLogger<SignalRouterKernel>.Instance,
            };

            var kernel = new SignalRouterKernel(options);
            var buttonState = new SampleButtonState();
            var slider = new SampleSliderControl();
            var catalog = new SampleCatalog(manifest);
            catalog.Register(new SampleButtonControl(buttonState));
            catalog.Register(slider);
            catalog.Attach(kernel.Registry);
            kernel.Start(catalog);
            var advanceHost = new UnityAdvanceHost(clock, catalog);
            advanceHost.Attach(kernel);

            var world = new CatalogSampleWorldInstance(kernel, advanceHost, catalog, buttonState, slider, store, manifest);
            if (manifest.Count > 0)
            {
                EnvironmentManifest.Publish(kernel, manifest);
            }

            return world;
        }

        public void TearDown()
        {
            if (_tornDown)
            {
                return;
            }

            _tornDown = true;
            Kernel.TearDown();
            AdvanceHost.DriveFrame();
            Catalog.Detach();
            AdvanceHost.Detach();
            Kernel.Dispose();
        }
    }
}
