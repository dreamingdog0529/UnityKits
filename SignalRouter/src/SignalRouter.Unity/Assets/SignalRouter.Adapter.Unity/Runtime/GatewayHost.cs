using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SignalRouter.AdapterSdk;
using SignalRouter.Codec.CanonicalState;
using SignalRouter.Codec.Recording;
using SignalRouter.Comparison;
using SignalRouter.Contracts;
using SignalRouter.Kernel;
using SignalRouter.Replay;

namespace SignalRouter.Adapter.Unity
{
    public interface IGatewayWorld
    {
        KernelRuntime Runtime { get; }

        ControlCatalog Catalog { get; }

        Principal AgentPrincipal { get; }

        ReplayComparisonProfile RecordingProfile { get; }

        IArtifactStore ArtifactStore { get; }

        byte[] RedactionKey { get; }

        IReplayEnvironmentFactory ReplayEnvironments { get; }

        PredicateDefinition DefinitionOf(PredicateContractRef predicate);

        IReadOnlyList<ManifestEntry> ManifestEntries { get; }
    }

    public sealed class GatewayOptions
    {
        public int Port { get; set; }

        public string ConnectionFilePath { get; set; }

        public TimeSpan OperationTimeout { get; set; } = TimeSpan.FromSeconds(10);

        public int MaxRequestBodyBytes { get; set; } = GatewayHttpServer.DefaultMaxRequestBodyBytes;

        public int MaxPendingRequests { get; set; } = 64;

        public int MaxActiveRequests { get; set; } = 16;

        public int MaxRequestsPerFrame { get; set; } = 8;
    }

    public sealed class GatewayHost : IDisposable
    {
        private sealed class PendingRequest
        {
            internal GatewayRequest Request;
            internal TaskCompletionSource<GatewayResponse> Completion;
        }

        private sealed class SubmissionObserver : ISubmissionObserver
        {
            internal RejectionReason? Rejected;

            public void OnAccepted(RequestId request) { }

            public void OnRejected(RequestId request, RejectionReason reason) => Rejected = reason;
        }

        private sealed class RecordingObserver : IRecordingObserver
        {
            internal bool Opened;
            internal bool Closed;
            internal string FailureCode;

            public void OnOpened(OperationId recording) => Opened = true;

            public void OnOpenRefused(OperationId recording, string reasonCode) =>
                FailureCode = reasonCode;

            public void OnClosed(OperationId recording, RecordingCloseReason reason) =>
                Closed = true;

            public void OnFailed(OperationId recording, string reasonCode) =>
                FailureCode = reasonCode;
        }

        private sealed class FrameScheduler
        {
            private readonly object gate = new object();
            private List<Action> continuations = new List<Action>();

            public FrameAwaitable NextFrame() => new FrameAwaitable(this);

            public void Tick()
            {
                List<Action> ready;
                lock (gate)
                {
                    ready = continuations;
                    continuations = new List<Action>();
                }

                foreach (var continuation in ready)
                {
                    continuation();
                }
            }

            internal void Register(Action continuation)
            {
                lock (gate)
                {
                    continuations.Add(continuation);
                }
            }

            internal sealed class FrameAwaitable : INotifyCompletion
            {
                private readonly FrameScheduler scheduler;

                internal FrameAwaitable(FrameScheduler scheduler)
                {
                    this.scheduler = scheduler;
                }

                public FrameAwaitable GetAwaiter() => this;

                public bool IsCompleted => false;

                public void OnCompleted(Action continuation) => scheduler.Register(continuation);

                public void GetResult() { }
            }
        }

        private static readonly ArtifactReadLimits ReplayLimits = new ArtifactReadLimits(
            maxArtifactBytes: 8L * 1024 * 1024,
            maxRecordCount: 4096,
            maxRecordBytes: 1024 * 1024,
            maxBlobBytes: 1024 * 1024,
            maxStringLength: 64 * 1024
        );

        private readonly IGatewayWorld world;
        private readonly GatewayOptions options;
        private readonly GatewayHttpServer server;
        private readonly ConcurrentQueue<PendingRequest> queue =
            new ConcurrentQueue<PendingRequest>();
        private readonly List<TaskCompletionSource<GatewayResponse>> active =
            new List<TaskCompletionSource<GatewayResponse>>();
        private readonly FrameScheduler scheduler = new FrameScheduler();
        private OperationId? activeRecording;
        private OperationId? openingRecording;
        private RecordingObserver openObserver;
        private OperationId? closingRecording;
        private RecordingObserver closeObserver;
        private string lastRecordingId;
        private long submissionCounter;
        private bool disposed;

        public GatewayHost(IGatewayWorld world, GatewayOptions options)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            if (options.MaxRequestBodyBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    "MaxRequestBodyBytes must be positive."
                );
            }

            if (options.MaxPendingRequests <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    "MaxPendingRequests must be positive."
                );
            }

            if (options.MaxActiveRequests <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    "MaxActiveRequests must be positive."
                );
            }

            if (options.MaxRequestsPerFrame <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    "MaxRequestsPerFrame must be positive."
                );
            }

            server = new GatewayHttpServer(options.Port, EnqueueAsync, options.MaxRequestBodyBytes);
        }

        public string Url => "http://127.0.0.1:" + server.Port;

        public string Token => server.Token;

        public void Start()
        {
            server.Start();
            WriteConnectionFile();
        }

        public void ProcessPending()
        {
            SyncRecordingState();
            scheduler.Tick();
            var budget = options.MaxRequestsPerFrame;
            while (
                budget-- > 0
                && active.Count < options.MaxActiveRequests
                && queue.TryDequeue(out var pending)
            )
            {
                active.Add(pending.Completion);
                Forget(RouteAndCompleteAsync(pending));
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            server.Dispose();
            DeleteConnectionFile();

            var stopped = GatewayResponse.Error(503, "GatewayStopped", "The gateway has stopped.");
            while (queue.TryDequeue(out var pending))
            {
                pending.Completion.TrySetResult(stopped);
            }

            foreach (var completion in active)
            {
                completion.TrySetResult(stopped);
            }

            active.Clear();
        }

        private Task<GatewayResponse> EnqueueAsync(GatewayRequest request)
        {
            if (queue.Count >= options.MaxPendingRequests)
            {
                return Task.FromResult(
                    GatewayResponse.Error(
                        429,
                        "Overloaded",
                        "Too many requests are waiting to be processed. Retry later."
                    )
                );
            }

            var completion = new TaskCompletionSource<GatewayResponse>();
            queue.Enqueue(new PendingRequest { Request = request, Completion = completion });
            return completion.Task;
        }

        private async Task RouteAndCompleteAsync(PendingRequest pending)
        {
            GatewayResponse response;
            try
            {
                response = await DispatchAsync(pending.Request);
            }
            catch (Exception exception)
            {
                response = GatewayResponse.Error(500, "internal_error", exception.Message);
            }

            active.Remove(pending.Completion);
            pending.Completion.TrySetResult(response);
        }

        private Task<GatewayResponse> DispatchAsync(GatewayRequest request)
        {
            switch (request.Method + " " + request.Path)
            {
                case "GET /nodes":
                    return Task.FromResult(Nodes());
                case "GET /node":
                    return Task.FromResult(Node(request));
                case "GET /request":
                    return Task.FromResult(RequestStatus(request));
                case "POST /invoke":
                    return SubmitRouteAsync(request, ControlOperations.Invoke);
                case "POST /set":
                    return SubmitRouteAsync(request, ControlOperations.SetValue);
                case "POST /close":
                    return SubmitRouteAsync(request, ControlOperations.Close);
                case "POST /record/start":
                    return RecordStartAsync();
                case "POST /record/stop":
                    return RecordStopAsync();
                case "POST /replay":
                    return Task.FromResult(Replay(request));
                default:
                    return Task.FromResult(
                        GatewayResponse.Error(
                            404,
                            "UnknownRoute",
                            "No route matches " + request.Method + " " + request.Path + "."
                        )
                    );
            }
        }

        private GatewayResponse Nodes()
        {
            if (world.Catalog == null)
            {
                return GatewayResponse.Error(
                    404,
                    "CatalogUnavailable",
                    "This world serves no control catalog."
                );
            }

            var builder = new StringBuilder("{\"nodes\":[");
            var controls = world.Catalog.Controls;
            for (var i = 0; i < controls.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append(DescriptorJson(controls[i]));
            }

            builder.Append("]}");
            return new GatewayResponse(200, builder.ToString());
        }

        private GatewayResponse Node(GatewayRequest request)
        {
            if (world.Catalog == null)
            {
                return GatewayResponse.Error(
                    404,
                    "CatalogUnavailable",
                    "This world serves no control catalog."
                );
            }

            if (!request.Query.TryGetValue("id", out var id) || string.IsNullOrEmpty(id))
            {
                return GatewayResponse.Error(
                    400,
                    "MissingArgument",
                    "The 'id' query parameter is required."
                );
            }

            foreach (var descriptor in world.Catalog.Controls)
            {
                if (string.Equals(descriptor.Id, id, StringComparison.Ordinal))
                {
                    return new GatewayResponse(200, DescriptorJson(descriptor));
                }
            }

            return GatewayResponse.Error(
                404,
                "UnknownControl",
                "No control is registered with id '" + id + "'."
            );
        }

        private GatewayResponse RequestStatus(GatewayRequest request)
        {
            if (!request.Query.TryGetValue("id", out var id) || string.IsNullOrEmpty(id))
            {
                return GatewayResponse.Error(
                    400,
                    "MissingArgument",
                    "The 'id' query parameter is required."
                );
            }

            var answer = world.Runtime.Queries.Query(new RequestId(id), world.AgentPrincipal);
            var builder = new StringBuilder();
            builder.Append("{\"request\":").Append(GatewayJson.Quote(id));
            builder.Append(",\"status\":").Append(GatewayJson.Quote(answer.Kind.ToString()));
            builder.Append(",\"outcome\":");
            builder.Append(
                answer.Kind == QueryAnswerKind.Terminal
                    ? GatewayJson.Quote(answer.TerminalOutcome.ToString())
                    : "null"
            );
            builder.Append('}');
            return new GatewayResponse(200, builder.ToString());
        }

        private async Task<GatewayResponse> SubmitRouteAsync(
            GatewayRequest request,
            ControlOperations operation
        )
        {
            if (world.Catalog == null)
            {
                return GatewayResponse.Error(
                    404,
                    "CatalogUnavailable",
                    "This world serves no control catalog."
                );
            }

            if (!TryParseBody(request, out var document, out var parseError))
            {
                return parseError;
            }

            using (document)
            {
                var root = document.RootElement;
                if (
                    !root.TryGetProperty("id", out var idElement)
                    || idElement.ValueKind != JsonValueKind.String
                )
                {
                    return GatewayResponse.Error(
                        400,
                        "MissingArgument",
                        "The body requires a string 'id'."
                    );
                }

                var id = idElement.GetString();
                if (!world.Catalog.TryGet(id, out _))
                {
                    return GatewayResponse.Error(
                        404,
                        "UnknownControl",
                        "No control is registered with id '" + id + "'."
                    );
                }

                CapabilityContractRef capability;
                InvocationPayload payload;
                switch (operation)
                {
                    case ControlOperations.Invoke:
                        capability = UiCapabilities.Invoke;
                        payload = InvocationPayload.Empty;
                        break;
                    case ControlOperations.Close:
                        capability = UiCapabilities.Close;
                        payload = InvocationPayload.Empty;
                        break;
                    default:
                        capability = UiCapabilities.SetValue;
                        if (!root.TryGetProperty("value", out var valueElement))
                        {
                            return GatewayResponse.Error(
                                400,
                                "MissingArgument",
                                "The body requires a 'value' for set."
                            );
                        }

                        FieldValue value;
                        try
                        {
                            value = FieldValueJson.FromJson(valueElement);
                        }
                        catch (ArgumentException exception)
                        {
                            return GatewayResponse.Error(400, "InvalidValue", exception.Message);
                        }

                        payload = UiCapabilities.SetValuePayload(value);
                        break;
                }

                return await SubmitAndWaitAsync(capability, id, payload).ConfigureAwait(false);
            }
        }

        private async Task<GatewayResponse> SubmitAndWaitAsync(
            CapabilityContractRef capability,
            string controlId,
            InvocationPayload payload
        )
        {
            var requestId = new RequestId("gw-" + Interlocked.Increment(ref submissionCounter));
            var observer = new SubmissionObserver();
            world.Runtime.Ingress.Submit(
                new IntentSubmission(
                    requestId,
                    capability,
                    TargetReference.ForKey(new AuthorKey(controlId)),
                    payload,
                    new IdentityEnvelope(
                        world.AgentPrincipal,
                        IngressPath.InProcessApi,
                        Provenance.Automation,
                        Causality.Root()
                    ),
                    observer
                )
            );

            var stopwatch = Stopwatch.StartNew();
            while (true)
            {
                if (observer.Rejected.HasValue)
                {
                    return GatewayResponse.Error(
                        409,
                        observer.Rejected.Value.Value,
                        "The submission was rejected at admission."
                    );
                }

                var answer = world.Runtime.Queries.Query(requestId, world.AgentPrincipal);
                if (answer.Kind == QueryAnswerKind.Terminal)
                {
                    return TerminalResponse(requestId, controlId, answer);
                }

                if (stopwatch.Elapsed > options.OperationTimeout)
                {
                    return TimeoutResponse(
                        "request",
                        requestId.ToString(),
                        "The request did not reach a terminal within "
                            + options.OperationTimeout.TotalSeconds.ToString(
                                CultureInfo.InvariantCulture
                            )
                            + "s. The submission was not cancelled and may still complete; "
                            + "query GET /request?id="
                            + requestId
                            + " for its final state."
                    );
                }

                await scheduler.NextFrame();
            }
        }

        private static GatewayResponse TimeoutResponse(string idField, string id, string message)
        {
            var body =
                "{\"error\":"
                + GatewayJson.Quote(message)
                + ",\"code\":\"RequestTimeout\""
                + ",\""
                + idField
                + "\":"
                + GatewayJson.Quote(id)
                + "}";
            return new GatewayResponse(504, body);
        }

        private GatewayResponse TerminalResponse(
            RequestId requestId,
            string controlId,
            QueryAnswer answer
        )
        {
            switch (answer.TerminalOutcome)
            {
                case InteractionOutcome.Succeeded:
                    var builder = new StringBuilder();
                    builder.Append("{\"request\":").Append(GatewayJson.Quote(requestId.ToString()));
                    builder.Append(",\"outcome\":\"Succeeded\",\"node\":");
                    builder.Append(
                        world.Catalog != null && TryDescribe(controlId, out var descriptor)
                            ? DescriptorJson(descriptor)
                            : "null"
                    );
                    builder.Append('}');
                    return new GatewayResponse(200, builder.ToString());
                case InteractionOutcome.Rejected:
                    // 理由は終端の答えそのものに乗って運ばれます。dispatch の拒否は
                    // admission の観測者に届くことは決してなく、
                    // カーネルが拒否した終端は、いつも理由を持っています。
                    return GatewayResponse.Error(
                        409,
                        answer.RejectionReason.Value,
                        "The invocation was rejected."
                    );
                case InteractionOutcome.Cancelled:
                    return GatewayResponse.Error(409, "Cancelled", "The invocation was cancelled.");
                case InteractionOutcome.Faulted:
                    return GatewayResponse.Error(
                        500,
                        "Faulted",
                        "The invocation faulted during execution."
                    );
                default:
                    return GatewayResponse.Error(
                        500,
                        "OutcomeUnknown",
                        "The invocation's outcome is unknown."
                    );
            }
        }

        private bool TryDescribe(string controlId, out ControlDescriptor descriptor)
        {
            foreach (var candidate in world.Catalog.Controls)
            {
                if (string.Equals(candidate.Id, controlId, StringComparison.Ordinal))
                {
                    descriptor = candidate;
                    return true;
                }
            }

            descriptor = null;
            return false;
        }

        private async Task<GatewayResponse> RecordStartAsync()
        {
            SyncRecordingState();
            if (activeRecording.HasValue)
            {
                return GatewayResponse.Error(
                    409,
                    "RecordingAlreadyOpen",
                    "A recording is already open on this world."
                );
            }

            OperationId recording;
            RecordingObserver observer;
            if (openingRecording.HasValue)
            {
                // 前の試行がタイムアウトしても open は取り消されません。新しい open を
                // 重ねず、進行中のものの観測者をそのまま待ち直します。
                recording = openingRecording.Value;
                observer = openObserver;
            }
            else
            {
                var profile = world.RecordingProfile;
                observer = new RecordingObserver();
                recording = world.Runtime.Recording.OpenRecording(
                    new RecordingOpenRequest(
                        profile.Reference,
                        profile.RecordView,
                        profile.Scope,
                        profile.RedactionPolicy
                    ),
                    observer
                );
                openingRecording = recording;
                openObserver = observer;
            }

            var stopwatch = Stopwatch.StartNew();
            while (!observer.Opened && observer.FailureCode == null)
            {
                if (stopwatch.Elapsed > options.OperationTimeout)
                {
                    return TimeoutResponse(
                        "recording",
                        recording.Value,
                        "The recording did not open in time. The open was not cancelled and "
                            + "is still tracked; it may complete later."
                    );
                }

                await scheduler.NextFrame();
            }

            openingRecording = null;
            openObserver = null;
            if (!observer.Opened)
            {
                return GatewayResponse.Error(
                    409,
                    observer.FailureCode,
                    "The recording was refused."
                );
            }

            activeRecording = recording;
            return new GatewayResponse(
                200,
                "{\"recording\":" + GatewayJson.Quote(recording.Value) + ",\"state\":\"recording\"}"
            );
        }

        private async Task<GatewayResponse> RecordStopAsync()
        {
            SyncRecordingState();
            OperationId recording;
            RecordingObserver observer;
            if (closingRecording.HasValue)
            {
                // 進行中の close を重ねず、同じ観測者を待ち直します。
                recording = closingRecording.Value;
                observer = closeObserver;
            }
            else
            {
                if (!activeRecording.HasValue)
                {
                    return GatewayResponse.Error(
                        409,
                        "RecordingNotOpen",
                        "No recording is open on this world."
                    );
                }

                recording = activeRecording.Value;
                observer = new RecordingObserver();
                world.Runtime.Recording.CloseRecording(recording, observer);
                closingRecording = recording;
                closeObserver = observer;
            }

            var stopwatch = Stopwatch.StartNew();
            while (!observer.Closed && observer.FailureCode == null)
            {
                if (stopwatch.Elapsed > options.OperationTimeout)
                {
                    return TimeoutResponse(
                        "recording",
                        recording.Value,
                        "The recording did not close in time. The close was not cancelled and "
                            + "is still tracked; it may complete later."
                    );
                }

                await scheduler.NextFrame();
            }

            closingRecording = null;
            closeObserver = null;
            if (!observer.Closed)
            {
                return GatewayResponse.Error(
                    500,
                    observer.FailureCode,
                    "The recording failed to close."
                );
            }

            activeRecording = null;
            lastRecordingId = recording.Value;
            return new GatewayResponse(
                200,
                "{\"recording\":" + GatewayJson.Quote(recording.Value) + ",\"state\":\"closed\"}"
            );
        }

        /// <summary>
        /// 記録のライフサイクルを、HTTP の待ち手とは独立に最新の状態へ寄せます。
        /// タイムアウトで答えた後から完了した open／close をここで取り込み、
        /// ゲートウェイが閉じるべき記録を見失わないようにします。
        /// </summary>
        private void SyncRecordingState()
        {
            if (openingRecording.HasValue && openObserver != null)
            {
                if (openObserver.Opened)
                {
                    activeRecording = openingRecording;
                    openingRecording = null;
                    openObserver = null;
                }
                else if (openObserver.FailureCode != null)
                {
                    openingRecording = null;
                    openObserver = null;
                }
            }

            if (closingRecording.HasValue && closeObserver != null)
            {
                if (closeObserver.Closed)
                {
                    lastRecordingId = closingRecording.Value.Value;
                    if (
                        activeRecording.HasValue
                        && activeRecording.Value.Equals(closingRecording.Value)
                    )
                    {
                        activeRecording = null;
                    }

                    closingRecording = null;
                    closeObserver = null;
                }
                else if (closeObserver.FailureCode != null)
                {
                    closingRecording = null;
                    closeObserver = null;
                }
            }
        }

        private GatewayResponse Replay(GatewayRequest request)
        {
            string recordingId = null;
            if (!string.IsNullOrWhiteSpace(request.Body))
            {
                if (!TryParseBody(request, out var document, out var parseError))
                {
                    return parseError;
                }

                using (document)
                {
                    if (
                        document.RootElement.TryGetProperty("recording", out var element)
                        && element.ValueKind == JsonValueKind.String
                    )
                    {
                        recordingId = element.GetString();
                    }
                }
            }

            recordingId = recordingId ?? lastRecordingId;
            if (recordingId == null)
            {
                return GatewayResponse.Error(
                    400,
                    "MissingRecording",
                    "No recording is known; record one first or pass its id."
                );
            }

            byte[] artifact;
            try
            {
                artifact = world.ArtifactStore.ReadAll(recordingId, 64L * 1024 * 1024);
            }
            catch (Exception)
            {
                return GatewayResponse.Error(
                    404,
                    "RecordingNotFound",
                    "No artifact exists for recording '" + recordingId + "'."
                );
            }

            var gate = EnvironmentManifestGate.Check(artifact, world.ManifestEntries, ReplayLimits);
            if (!gate.Passed)
            {
                return ManifestGateFailure(gate);
            }

            var allowlist = BuildAllowlist(artifact);
            var scan = ReplayPreScan.Scan(
                artifact,
                ReplayLimits,
                allowlist,
                new ComparisonVocabulary(),
                secretResolver: null,
                new ReplayTrustOptions(ArtifactProvenance.Trusted)
            );
            if (scan.Refusal != null)
            {
                return GatewayResponse.Error(
                    422,
                    scan.Refusal.Code,
                    "The artifact was refused at the trust boundary."
                );
            }

            if (scan.Plan == null)
            {
                return GatewayResponse.Error(
                    422,
                    "Incomparable",
                    "The artifact is incomparable before execution: "
                        + (
                            scan.Incomparability.HasValue
                                ? scan.Incomparability.Value.Value
                                : "unknown"
                        )
                );
            }

            var report = new ReplayDriver(
                new CanonicalStateCodec(),
                new ComparisonVocabulary()
            ).Execute(
                scan.Plan,
                allowlist,
                world.ReplayEnvironments,
                secretResolver: null,
                world.RedactionKey,
                ReplayMode.StrictSemantic
            );

            var builder = new StringBuilder();
            builder.Append("{\"recording\":").Append(GatewayJson.Quote(recordingId));
            builder.Append(",\"outcome\":").Append(GatewayJson.Quote(OutcomeName(report.Outcome)));
            builder.Append(",\"reason\":");
            builder.Append(
                report.Outcome.Kind == ReplayComparisonKind.Incomparable
                    ? GatewayJson.Quote(report.Outcome.Reason.Value)
                    : "null"
            );
            builder.Append(",\"detailCode\":");
            builder.Append(
                report.DetailCode == null ? "null" : GatewayJson.Quote(report.DetailCode)
            );
            builder.Append(",\"stoppedAt\":");
            builder.Append(
                report.StoppedAt.HasValue
                    ? report.StoppedAt.Value.Value.ToString(CultureInfo.InvariantCulture)
                    : "null"
            );
            builder.Append('}');
            return new GatewayResponse(200, builder.ToString());
        }

        private GatewayResponse ManifestGateFailure(ManifestGateResult gate)
        {
            var builder = new StringBuilder();
            builder.Append("{\"error\":");
            builder.Append(
                GatewayJson.Quote(
                    "The recording's environment manifest does not match this environment."
                )
            );
            builder.Append(",\"code\":").Append(GatewayJson.Quote(gate.Code));
            builder.Append(",\"mismatches\":[");
            for (var i = 0; i < gate.Mismatches.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                var mismatch = gate.Mismatches[i];
                builder.Append("{\"name\":").Append(GatewayJson.Quote(mismatch.Name));
                builder.Append(",\"recorded\":");
                builder.Append(
                    mismatch.Recorded.HasValue
                        ? FieldValueJson.ToJsonText(mismatch.Recorded.Value)
                        : "null"
                );
                builder.Append(",\"current\":");
                builder.Append(
                    mismatch.Current.HasValue
                        ? FieldValueJson.ToJsonText(mismatch.Current.Value)
                        : "null"
                );
                builder.Append('}');
            }

            builder.Append("]}");
            return new GatewayResponse(422, builder.ToString());
        }

        private ReplayAllowlist BuildAllowlist(byte[] artifact)
        {
            var reading = ArtifactReader.Read(artifact, ReplayLimits);
            RecordingOpened opened = null;
            for (var i = 0; i < reading.Cuts.Count; i++)
            {
                if (reading.Cuts[i] is RecordingOpened candidate)
                {
                    opened = candidate;
                    break;
                }
            }

            if (opened == null)
            {
                throw new InvalidOperationException(
                    "The artifact carries no recording-opened cut."
                );
            }

            var predicates = new PredicateAllowlistEntry[opened.PredicateContracts.Count];
            for (var i = 0; i < predicates.Length; i++)
            {
                predicates[i] = new PredicateAllowlistEntry(
                    opened.PredicateContracts[i],
                    world.DefinitionOf(opened.PredicateContracts[i])
                );
            }

            return new ReplayAllowlist(
                opened.CompletionBindings,
                opened.StateSourceContracts,
                ValueArray<PredicateAllowlistEntry>.From(predicates),
                world.RecordingProfile
            );
        }

        private static bool TryParseBody(
            GatewayRequest request,
            out JsonDocument document,
            out GatewayResponse error
        )
        {
            document = null;
            error = null;
            if (string.IsNullOrWhiteSpace(request.Body))
            {
                document = JsonDocument.Parse("{}");
                return true;
            }

            try
            {
                document = JsonDocument.Parse(request.Body);
            }
            catch (JsonException exception)
            {
                error = GatewayResponse.Error(
                    400,
                    "InvalidJson",
                    "The request body is not valid JSON: " + exception.Message
                );
                return false;
            }

            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                document.Dispose();
                document = null;
                error = GatewayResponse.Error(
                    400,
                    "InvalidJson",
                    "The request body must be a JSON object."
                );
                return false;
            }

            return true;
        }

        private static string DescriptorJson(ControlDescriptor descriptor)
        {
            var builder = new StringBuilder();
            builder.Append("{\"id\":").Append(GatewayJson.Quote(descriptor.Id));
            builder
                .Append(",\"kind\":")
                .Append(GatewayJson.Quote(descriptor.Kind.ToString().ToLowerInvariant()));
            builder.Append(",\"role\":").Append(GatewayJson.Quote(descriptor.Role.Value));
            builder.Append(",\"operations\":[");
            var first = true;
            if ((descriptor.Operations & ControlOperations.Invoke) != 0)
            {
                builder.Append("\"invoke\"");
                first = false;
            }

            if ((descriptor.Operations & ControlOperations.SetValue) != 0)
            {
                if (!first)
                {
                    builder.Append(',');
                }

                builder.Append("\"set\"");
                first = false;
            }

            if ((descriptor.Operations & ControlOperations.Close) != 0)
            {
                if (!first)
                {
                    builder.Append(',');
                }

                builder.Append("\"close\"");
            }

            builder
                .Append("],\"interactable\":")
                .Append(descriptor.Interactable ? "true" : "false");
            builder.Append(",\"value\":");
            builder.Append(
                descriptor.Value.HasValue
                    ? FieldValueJson.ToJsonText(descriptor.Value.Value)
                    : "null"
            );
            builder.Append(",\"label\":");
            builder.Append(descriptor.Label == null ? "null" : GatewayJson.Quote(descriptor.Label));
            builder.Append(",\"min\":").Append(NumberOrNull(descriptor.Slider?.Min));
            builder.Append(",\"max\":").Append(NumberOrNull(descriptor.Slider?.Max));
            builder.Append(",\"step\":").Append(NumberOrNull(descriptor.Slider?.Step));
            builder.Append(",\"valueFormat\":");
            builder.Append(
                descriptor.ValueFormat == null ? "null" : descriptor.ValueFormat.ToJsonText()
            );
            builder.Append(",\"options\":");
            if (descriptor.Select == null)
            {
                builder.Append("null");
            }
            else
            {
                builder.Append('[');
                for (var i = 0; i < descriptor.Select.Options.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }

                    builder.Append(GatewayJson.Quote(descriptor.Select.Options[i]));
                }

                builder.Append(']');
            }

            builder.Append('}');
            return builder.ToString();
        }

        private static string NumberOrNull(double? value) =>
            value.HasValue ? value.Value.ToString("R", CultureInfo.InvariantCulture) : "null";

        private static string OutcomeName(ReplayComparisonOutcome outcome)
        {
            if (outcome.Equals(ReplayComparisonOutcome.Equal))
            {
                return "Equal";
            }

            if (outcome.Equals(ReplayComparisonOutcome.Diverged))
            {
                return "Diverged";
            }

            return "Incomparable";
        }

        private void WriteConnectionFile()
        {
            if (options.ConnectionFilePath == null)
            {
                return;
            }

            var directory = Path.GetDirectoryName(Path.GetFullPath(options.ConnectionFilePath));
            if (!string.IsNullOrEmpty(directory))
            {
                var createdDirectory = !Directory.Exists(directory);
                Directory.CreateDirectory(directory);
                if (createdDirectory)
                {
                    OwnerOnlyFile.RestrictDirectory(directory);
                }
            }

            var json =
                "{\"url\":"
                + GatewayJson.Quote(Url)
                + ",\"port\":"
                + server.Port.ToString(CultureInfo.InvariantCulture)
                + ",\"token\":"
                + GatewayJson.Quote(server.Token)
                + "}";
            OwnerOnlyFile.WriteAllText(options.ConnectionFilePath, json);
        }

        private void DeleteConnectionFile()
        {
            if (options.ConnectionFilePath == null)
            {
                return;
            }

            try
            {
                File.Delete(options.ConnectionFilePath);
            }
            catch (Exception)
            {
                // 削除に失敗しても、終了を妨げてはいけません。
            }
        }

        private static void Forget(Task task)
        {
            task.ContinueWith(
                completed =>
                {
                    _ = completed.Exception;
                },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default
            );
        }
    }

    /// <summary>
    /// 所有者だけが読めるファイルの書き方です。接続ファイルには Bearer トークンが
    /// 入るため、継承／既定の権限のままでは置きません。Unix 系では内容を書く前に
    /// 空のファイルを作ってモードを落とし（ファイル 0600、ディレクトリ 0700）、
    /// Windows では所有者だけにフルコントロールを残す ACL に置き換えます。
    /// </summary>
    internal static class OwnerOnlyFile
    {
        public static void WriteAllText(string path, string contents)
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            File.WriteAllText(path, contents);
            RestrictWindows(path, isDirectory: false);
#else
            using (File.Create(path)) { }

            Chmod(path, 0x180); // 0600: 所有者の読み書きのみ
            File.WriteAllText(path, contents);
#endif
        }

        public static void RestrictDirectory(string path)
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            RestrictWindows(path, isDirectory: true);
#else
            Chmod(path, 0x1C0); // 0700: 所有者のみ
#endif
        }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        private static void RestrictWindows(string path, bool isDirectory)
        {
            var identity = System.Security.Principal.WindowsIdentity.GetCurrent().User;
            var rule = new System.Security.AccessControl.FileSystemAccessRule(
                identity,
                System.Security.AccessControl.FileSystemRights.FullControl,
                System.Security.AccessControl.AccessControlType.Allow
            );
            if (isDirectory)
            {
                var info = new DirectoryInfo(path);
                var security = info.GetAccessControl();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(rule);
                info.SetAccessControl(security);
            }
            else
            {
                var info = new FileInfo(path);
                var security = info.GetAccessControl();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(rule);
                info.SetAccessControl(security);
            }
        }
#else
        [DllImport("libc", SetLastError = true)]
        private static extern int chmod(string path, int mode);

        private static void Chmod(string path, int mode)
        {
            if (chmod(path, mode) != 0)
            {
                throw new IOException(
                    "Failed to restrict permissions on '"
                        + path
                        + "' (errno "
                        + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture)
                        + ")."
                );
            }
        }
#endif
    }
}
