using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Http;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;

namespace UnityKits.SignalRouter.Unity
{
    public sealed class UnitySignalRouterHost : IDisposable
    {
        private const int DefaultStateSourceMaxBytes = 16 * 1024;
        private static int _instanceCounter;

        private sealed class PendingInvocation
        {
            internal OperationId _operationId;
            internal TaskCompletionSource<QueryAnswer> _completion;
            internal CancellationTokenRegistration _cancellationRegistration;
        }

        private sealed class StatePublisher
        {
            internal string _sourceId;
            internal Func<IReadOnlyDictionary<string, FieldValue>> _provider;
            internal bool _registered;
        }

        private sealed class CompositeFrameHooks : IUnityEffectFrameHooks
        {
            private readonly UnitySignalRouterHost _owner;
            private readonly IUnityEffectFrameHooks _inner;

            internal CompositeFrameHooks(UnitySignalRouterHost owner, IUnityEffectFrameHooks inner)
            {
                _owner = owner;
                _inner = inner;
            }

            public void OnFrameBegin()
            {
                _owner.PublishScheduledStates();
                _inner?.OnFrameBegin();
            }

            public void OnPhaseCompleted(FramePhase phase)
            {
                _inner?.OnPhaseCompleted(phase);
                _owner.ResolvePendingInvocations();
            }
        }

        private sealed class DelegateSideEffectExecutor : ISideEffectExecutor
        {
            private readonly Dictionary<(NodeId Node, CapabilityId Capability), Func<SideEffectRequest, SideEffectResult>> _handlers;
            private readonly ISideEffectExecutor _fallback;

            internal DelegateSideEffectExecutor(Dictionary<(NodeId Node, CapabilityId Capability), Func<SideEffectRequest, SideEffectResult>> handlers, ISideEffectExecutor fallback)
            {
                _handlers = handlers;
                _fallback = fallback;
            }

            public void Attach(ISideEffectCompletionSink sink) => _fallback?.Attach(sink);

            public void Detach() => _fallback?.Detach();

            public SideEffectResolution Execute(SideEffectRequest request)
            {
                if (_handlers.TryGetValue((request.Target, request.Invocation.Capability), out var handler))
                {
                    return handler(request).ToResolution();
                }

                if (_fallback != null)
                {
                    return _fallback.Execute(request);
                }

                return SideEffectResolution.Rejected(OutcomeReason.CapabilityUnavailable);
            }

            public void RequestCancel(OperationId operationId) => _fallback?.RequestCancel(operationId);
        }

        private readonly UnitySignalRouterOptions _options;
        private readonly UnityMonotonicClock _clock;
        private readonly List<INodeSource> _nodeSources = new List<INodeSource>();
        private readonly List<IInvocationSource> _invocationSources = new List<IInvocationSource>();
        private readonly Dictionary<(NodeId Node, CapabilityId Capability), Func<SideEffectRequest, SideEffectResult>> _handlers = new Dictionary<(NodeId, CapabilityId), Func<SideEffectRequest, SideEffectResult>>();
        private readonly List<StatePublisher> _statePublishers = new List<StatePublisher>();
        private readonly List<PendingInvocation> _pendingInvocations = new List<PendingInvocation>();
        private UnityAdvanceHost _advanceHost;
        private SignalRouterHttpHost _httpHost;
        private bool _started;
        private bool _disposed;

        private UnitySignalRouterHost(SignalRouterKernel kernel, UnitySignalRouterOptions options, ISessionStore sessionStore, UnityMonotonicClock clock)
        {
            Kernel = kernel;
            _options = options;
            SessionStore = sessionStore;
            _clock = clock;
        }

        public SignalRouterKernel Kernel { get; }

        public ISessionStore SessionStore { get; }

        public bool IsStarted => _started && !_disposed;

        public UnityAdvanceHost AdvanceHost => _advanceHost ?? throw new InvalidOperationException("The host is not started.");

        public SignalRouterHttpHost HttpHost => _httpHost;

        public static UnitySignalRouterHost Create(UnitySignalRouterOptions options = null)
        {
            var effective = options ?? new UnitySignalRouterOptions();
            var prefix = string.IsNullOrEmpty(effective.InstanceIdPrefix) ? UnitySignalRouterOptions.DefaultInstanceIdPrefix : ContractGrammar.ValidateIdentifier(effective.InstanceIdPrefix, nameof(options));
            var clock = new UnityMonotonicClock();

            var recorder = effective.Recorder;
            var store = effective.SessionStore;
            if (recorder == null && store != null)
            {
                recorder = new DurableSessionRecorder(store, effective.Recording ?? new RecordingOptions(allowNonDurableStore: true));
            }

            var instanceNumber = Interlocked.Increment(ref _instanceCounter);
            var kernelOptions = new SignalRouterOptions
            {
                Clock = clock,
                InstanceId = prefix + "-" + instanceNumber.ToString(CultureInfo.InvariantCulture),
                StateCodec = DeterministicStateCodec.Default,
                Recorder = recorder ?? NullSessionRecorder.Instance,
                Security = effective.Security,
                Redaction = effective.Redaction,
                Limits = effective.Limits,
                Logger = effective.Logger ?? NullLogger<SignalRouterKernel>.Instance,
            };

            var kernel = new SignalRouterKernel(kernelOptions);
            return new UnitySignalRouterHost(kernel, effective, store, clock);
        }

        public void RegisterNode(string nodeId, CapabilityDescriptor capability, Func<SideEffectRequest, SideEffectResult> handler, NodeRole? role = null, IReadOnlyList<NodeAttribute> attributes = null)
        {
            if (capability == null)
            {
                throw new ArgumentNullException(nameof(capability));
            }

            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            ThrowIfDisposed();
            EnsureCapabilityRegistered(capability);
            var parsedNodeId = new NodeId(nodeId);
            Kernel.Registry.RegisterNode(new NodeDescriptor(parsedNodeId, new[] { capability.Id }, role ?? NodeRole.Button, attributes: attributes));
            _handlers[(parsedNodeId, capability.Id)] = handler;
        }

        public void RegisterNode(string nodeId, CapabilityId capabilityId, Func<SideEffectRequest, SideEffectResult> handler, NodeRole? role = null, IReadOnlyList<NodeAttribute> attributes = null)
        {
            RegisterNode(nodeId, new CapabilityDescriptor(capabilityId), handler, role, attributes);
        }

        public void PublishState(string sourceId, Func<IReadOnlyDictionary<string, FieldValue>> provider)
        {
            ContractGrammar.ValidateIdentifier(sourceId, nameof(sourceId));
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            ThrowIfDisposed();
            var publisher = new StatePublisher { _sourceId = sourceId, _provider = provider };
            _statePublishers.Add(publisher);
            if (!_started)
            {
                RegisterStateSourceFromSample(publisher);
            }
        }

        public void AddNodeSource(INodeSource source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            ThrowIfDisposed();
            source.Attach(Kernel.Registry);
            _nodeSources.Add(source);
        }

        public void AddInvocationSource(IInvocationSource source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            ThrowIfDisposed();
            source.Attach(Kernel);
            _invocationSources.Add(source);
        }

        public void Start(ISideEffectExecutor executor = null)
        {
            ThrowIfDisposed();
            if (_started)
            {
                throw new InvalidOperationException("The host is already started.");
            }

            var effectiveExecutor = _handlers.Count > 0 ? new DelegateSideEffectExecutor(_handlers, executor) : executor ?? new DelegateSideEffectExecutor(_handlers, null);
            var hooks = new CompositeFrameHooks(this, executor as IUnityEffectFrameHooks);

            _started = true;
            Kernel.Start(effectiveExecutor);
            _advanceHost = new UnityAdvanceHost(_clock, hooks, _options.MaxAdvanceDuration, _options.MaxTurnsPerPhase);
            _advanceHost.Attach(Kernel);

            if (_options.EnableHttpHost && EnvironmentManifestGate.IsDevelopmentAllowed())
            {
                _httpHost = new SignalRouterHttpHost(Kernel, _options.HttpHost ?? new HttpHostOptions());
                _httpHost.Start();
            }
        }

        public Task<QueryAnswer> InvokeAsync(string nodeId, string capabilityId, IReadOnlyDictionary<string, FieldValue> arguments = null, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (!_started)
            {
                throw new InvalidOperationException("The host must be started before invoking.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            var operationId = Kernel.Submit(new NodeId(nodeId), new CapabilityId(capabilityId), arguments);
            var tcs = new TaskCompletionSource<QueryAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entry = new PendingInvocation { _operationId = operationId, _completion = tcs };
            if (cancellationToken.CanBeCanceled)
            {
                entry._cancellationRegistration = cancellationToken.Register(
                    () =>
                    {
                        Kernel.Cancel(operationId);
                        tcs.TrySetCanceled(cancellationToken);
                    }
                );
            }

            _pendingInvocations.Add(entry);
            return tcs.Task;
        }

        public int ProcessHttpRequests(int? maxCount = null)
        {
            if (_disposed || _httpHost == null)
            {
                return 0;
            }

            return _httpHost.ProcessPendingRequests(maxCount);
        }

        public void TearDown() => Dispose();

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_httpHost != null)
            {
                _httpHost.Dispose();
                _httpHost = null;
            }

            Kernel.TearDown();
            if (_started && _advanceHost != null)
            {
                if (_advanceHost.FrameOpen)
                {
                    _advanceHost.DriveLateUpdatePhase();
                }
                else
                {
                    _advanceHost.DriveFrame();
                }
            }

            for (var i = 0; i < _pendingInvocations.Count; i++)
            {
                _pendingInvocations[i]._cancellationRegistration.Dispose();
                _pendingInvocations[i]._completion.TrySetResult(QueryAnswer.RuntimeUnavailable);
            }

            _pendingInvocations.Clear();

            for (var i = 0; i < _invocationSources.Count; i++)
            {
                _invocationSources[i].Detach();
            }

            _invocationSources.Clear();

            for (var i = 0; i < _nodeSources.Count; i++)
            {
                _nodeSources[i].Detach();
            }

            _nodeSources.Clear();

            if (_advanceHost != null)
            {
                _advanceHost.Detach();
                _advanceHost = null;
            }

            Kernel.Dispose();
        }

        private void EnsureCapabilityRegistered(CapabilityDescriptor descriptor)
        {
            foreach (var existing in Kernel.Registry.Capabilities)
            {
                if (existing.Id.Equals(descriptor.Id))
                {
                    return;
                }
            }

            Kernel.Registry.RegisterCapability(descriptor);
        }

        private void RegisterStateSourceFromSample(StatePublisher publisher)
        {
            if (publisher._registered)
            {
                return;
            }

            var sample = publisher._provider();
            if (sample == null)
            {
                return;
            }

            var fields = new List<SourceFieldSchema>(sample.Count);
            foreach (var pair in sample)
            {
                fields.Add(new SourceFieldSchema(pair.Key, FieldTypeOf(pair.Value), Sensitivity.Standard));
            }

            Kernel.Registry.RegisterStateSource(
                new StateSourceRegistration(
                    publisher._sourceId,
                    new StateSourceContractDescriptor(publisher._sourceId, ImmutableArray.CreateRange(fields), agentVisible: true, recordVisible: true, maxDocumentBytes: DefaultStateSourceMaxBytes),
                    StateSourceClass.RevisionBound
                )
            );
            publisher._registered = true;
        }

        private void PublishScheduledStates()
        {
            for (var i = 0; i < _statePublishers.Count; i++)
            {
                var publisher = _statePublishers[i];
                if (!publisher._registered)
                {
                    continue;
                }

                var values = publisher._provider();
                if (values == null)
                {
                    continue;
                }

                var fields = new List<NamedField>(values.Count);
                foreach (var pair in values)
                {
                    fields.Add(new NamedField(pair.Key, pair.Value));
                }

                Kernel.PublishSourceDocument(new SourcePublication(publisher._sourceId, new SourceDocument(ImmutableArray.CreateRange(fields)), EventCausation.None));
            }
        }

        private void ResolvePendingInvocations()
        {
            for (var i = _pendingInvocations.Count - 1; i >= 0; i--)
            {
                var entry = _pendingInvocations[i];
                if (entry._completion.Task.IsCompleted)
                {
                    entry._cancellationRegistration.Dispose();
                    _pendingInvocations.RemoveAt(i);
                    continue;
                }

                var answer = Kernel.GetOperation(entry._operationId);
                if (answer.Kind != QueryAnswerKind.Pending)
                {
                    entry._cancellationRegistration.Dispose();
                    entry._completion.TrySetResult(answer);
                    _pendingInvocations.RemoveAt(i);
                }
            }
        }

        private static FieldType FieldTypeOf(FieldValue value)
        {
            switch (value.Kind)
            {
                case FieldValueKind.Integer:
                    return FieldType.Integer;
                case FieldValueKind.Boolean:
                    return FieldType.Boolean;
                case FieldValueKind.Float:
                    return FieldType.Float;
                default:
                    return FieldType.String;
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(UnitySignalRouterHost));
            }
        }
    }
}
