using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.SignalRouter.Internal;
using UnityKits.SignalRouter.Recording;

namespace UnityKits.SignalRouter.Hosting
{
    public sealed class SignalRouterHostOptions
    {
        public string? ConnectionFilePath { get; set; }

        public int Port { get; set; }

        public int MaxOperationsPerTick { get; set; } = 64;

        public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

        public string? DefaultRecordingDirectory { get; set; }
    }

    public sealed class ConnectionInfo
    {
        internal const int CurrentProtocolVersion = 1;

        internal ConnectionInfo(int processId, string applicationName, string baseUrl, string token, DateTimeOffset startedAtUtc, string connectionFilePath)
        {
            ProtocolVersion = CurrentProtocolVersion;
            ProcessId = processId;
            ApplicationName = applicationName;
            BaseUrl = baseUrl;
            Token = token;
            StartedAtUtc = startedAtUtc;
            ConnectionFilePath = connectionFilePath;
        }

        public int ProtocolVersion { get; }

        public int ProcessId { get; }

        public string ApplicationName { get; }

        public string BaseUrl { get; }

        public string Token { get; }

        public DateTimeOffset StartedAtUtc { get; }

        public string ConnectionFilePath { get; }
    }

    public sealed class SignalRouterHost : IDisposable
    {
        private const int MaxRequestBodyBytes = 1024 * 1024;
        private const int TokenByteCount = 32;
        private const int OwnerOnlyFileMode = 0x180;

        private sealed class HostResponse
        {
            internal HostResponse(int status, string body)
            {
                _status = status;
                _body = body;
            }

            internal readonly int _status;
            internal readonly string _body;

            internal static HostResponse Json(int status, Dictionary<string, object> payload) => new HostResponse(status, JsonWriter.Write(payload));

            internal static HostResponse Error(int status, string code, string message) => Json(status, new Dictionary<string, object>(StringComparer.Ordinal) { ["error"] = message, ["code"] = code });
        }

        private sealed class PendingRequest
        {
            internal PendingRequest(string method, string path, IReadOnlyDictionary<string, string> query, string body)
            {
                _method = method;
                _path = path;
                _query = query;
                _body = body;
                _completion = new TaskCompletionSource<HostResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            internal readonly string _method;
            internal readonly string _path;
            internal readonly IReadOnlyDictionary<string, string> _query;
            internal readonly string _body;
            internal Func<HostResponse?>? _deferred;
            private readonly TaskCompletionSource<HostResponse> _completion;
            private volatile bool _cancelled;

            internal Task<HostResponse> Completion => _completion.Task;

            internal bool IsCancelled => _cancelled;

            internal void Cancel() => _cancelled = true;

            internal void Complete(HostResponse response) => _completion.TrySetResult(response);
        }

        private static class NativeMethods
        {
            [SuppressMessage("Globalization", "CA2101", Justification = "libc chmod takes a byte string path; .NET marshals CharSet.Ansi strings as UTF-8 on Unix, which matches the filesystem encoding.")]
            [DllImport("libc", EntryPoint = "chmod", CharSet = CharSet.Ansi, SetLastError = true)]
            internal static extern int Chmod(string path, int mode);
        }

        private readonly SignalKernel _kernel;
        private readonly SignalRouterHostOptions _options;
        private readonly bool _ownsKernel;
        private readonly ConcurrentQueue<PendingRequest> _queue = new ConcurrentQueue<PendingRequest>();
        private readonly List<PendingRequest> _deferred = new List<PendingRequest>();
        private HttpListener? _listener;
        private CancellationTokenSource? _cancellation;
        private ConnectionInfo? _connection;
        private string _token = string.Empty;
        private RecordingSession? _recording;
        private string? _recordingPath;
        private bool _started;
        private bool _disposed;

        public SignalRouterHost(SignalKernel kernel, SignalRouterHostOptions? options = null)
            : this(kernel, options, false) { }

        private SignalRouterHost(SignalKernel kernel, SignalRouterHostOptions? options, bool ownsKernel)
        {
            _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
            _options = options ?? new SignalRouterHostOptions();
            if (_options.Port < 0 || _options.Port > 65535)
                throw new ArgumentOutOfRangeException(nameof(options), "The port must be within 0..65535.");
            if (_options.MaxOperationsPerTick < 1)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxOperationsPerTick must be at least 1.");
            if (_options.RequestTimeout <= TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(options), "RequestTimeout must be positive.");
            _ownsKernel = ownsKernel;
        }

        public SignalKernel Kernel => _kernel;

        public StateStore State => _kernel.State;

        public NodeCatalog Nodes => _kernel.Nodes;

        public ConnectionInfo Connection => _connection ?? throw new InvalidOperationException("The host has not been started.");

        public static SignalRouterHost StartNew(Action<SignalKernelBuilder> configure, Func<SideEffectRequest, SideEffectResult> execute, SignalRouterHostOptions? options = null)
        {
            if (execute == null)
                throw new ArgumentNullException(nameof(execute));
            return StartNew(configure, SideEffectExecutor.Create(execute), options);
        }

        public static SignalRouterHost StartNew(Action<SignalKernelBuilder> configure, ISideEffectExecutor executor, SignalRouterHostOptions? options = null)
        {
            if (configure == null)
                throw new ArgumentNullException(nameof(configure));
            if (executor == null)
                throw new ArgumentNullException(nameof(executor));
            var builder = SignalKernel.CreateBuilder();
            configure(builder);
            var kernel = builder.Build();
            kernel.Start(executor);
            var host = new SignalRouterHost(kernel, options, true);
            try
            {
                host.Start();
            }
            catch
            {
                host.Dispose();
                throw;
            }

            return host;
        }

        public void Start()
        {
            ThrowIfDisposed();
            if (_started)
                throw new InvalidOperationException("The host is already started.");
            var port = _options.Port == 0 ? FindFreePort() : _options.Port;
            _token = GenerateToken();
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/");
            listener.Start();
            _listener = listener;
            _connection = new ConnectionInfo(CurrentProcessId(), _kernel.ApplicationName, "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture), _token, DateTimeOffset.UtcNow, ResolveConnectionFilePath());
            try
            {
                WriteConnectionFile();
            }
            catch
            {
                StopListener();
                _connection = null;
                throw;
            }

            _started = true;
            _cancellation = new CancellationTokenSource();
            Forget(ListenLoopAsync(listener, _cancellation.Token));
        }

        public OperationId Submit(string nodeId, string capability, IReadOnlyDictionary<string, StateValue>? arguments = null, InvocationOptions? options = null) => _kernel.Submit(nodeId, capability, arguments, options);

        public TickResult Tick(int? maxOperations = null)
        {
            ThrowIfDisposed();
            if (!_started)
                throw new InvalidOperationException("The host has not been started.");
            var queued = new List<PendingRequest>();
            while (_queue.TryDequeue(out var pending))
                queued.Add(pending);
            foreach (var pending in queued)
            {
                if (!pending.IsCancelled)
                    ProcessQueued(pending);
            }

            var result = _kernel.IsRunning ? _kernel.Tick(maxOperations ?? _options.MaxOperationsPerTick) : new TickResult(_kernel.CurrentTick, 0, 0);
            ResolveDeferred();
            return result;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _cancellation?.Cancel();
            StopListener();
            _cancellation?.Dispose();
            _cancellation = null;
            DeleteConnectionFile();
            var stopped = HostResponse.Error(503, "host_stopped", "The host has stopped.");
            while (_queue.TryDequeue(out var pending))
                pending.Complete(stopped);
            foreach (var pending in _deferred)
                pending.Complete(stopped);
            _deferred.Clear();
            _recording?.Dispose();
            _recording = null;
            _recordingPath = null;
            if (_ownsKernel)
                _kernel.Dispose();
        }

        [SuppressMessage("Design", "CA1031", Justification = "A queued request must always produce an HTTP response; an unexpected failure becomes a 500 instead of faulting the game loop.")]
        private void ProcessQueued(PendingRequest pending)
        {
            try
            {
                Dispatch(pending);
            }
            catch (FormatException exception)
            {
                pending.Complete(HostResponse.Error(400, "bad_request", exception.Message));
            }
            catch (ArgumentException exception)
            {
                pending.Complete(HostResponse.Error(400, "bad_request", exception.Message));
            }
            catch (Exception exception)
            {
                pending.Complete(HostResponse.Error(500, "internal_error", exception.Message));
            }
        }

        private void Dispatch(PendingRequest pending)
        {
            if (pending._method == "POST" && pending._path == "/v1/invocations")
            {
                SubmitInvocation(pending);
                return;
            }

            if (pending._method == "POST" && pending._path == "/v1/recordings/start")
            {
                StartRecording(pending);
                return;
            }

            if (pending._method == "POST" && pending._path == "/v1/recordings/stop")
            {
                StopRecording(pending);
                return;
            }

            pending._deferred = () => RouteRead(pending);
            _deferred.Add(pending);
        }

        [SuppressMessage("Design", "CA1031", Justification = "A deferred request must always produce an HTTP response; an unexpected failure becomes a 500 instead of faulting the game loop.")]
        private void ResolveDeferred()
        {
            var index = 0;
            while (index < _deferred.Count)
            {
                var pending = _deferred[index];
                if (pending.IsCancelled)
                {
                    _deferred.RemoveAt(index);
                    continue;
                }

                HostResponse? response;
                try
                {
                    response = pending._deferred!();
                }
                catch (Exception exception)
                {
                    response = HostResponse.Error(500, "internal_error", exception.Message);
                }

                if (response == null)
                {
                    index++;
                    continue;
                }

                _deferred.RemoveAt(index);
                pending.Complete(response);
            }
        }

        private void SubmitInvocation(PendingRequest pending)
        {
            var root = ParseBodyObject(pending._body);
            var nodeId = StateValueJson.OptionalString(root, "nodeId");
            if (string.IsNullOrWhiteSpace(nodeId))
                throw new FormatException("The request body must name a 'nodeId'.");
            var capability = StateValueJson.OptionalString(root, "capability") ?? "invoke";
            var waitForCompletion = !root.TryGetValue("waitForCompletion", out var waitValue) || !(waitValue is bool waitFlag) || waitFlag;
            var arguments = root.TryGetValue("arguments", out var argumentsNode) ? ConvertArguments(argumentsNode, nodeId!, capability) : Guard.CopyValues(null);
            InvocationOptions? options = null;
            var correlationId = StateValueJson.OptionalString(root, "correlationId");
            var source = StateValueJson.OptionalString(root, "source");
            if (correlationId != null || source != null)
                options = new InvocationOptions { CorrelationId = correlationId, Source = source };
            var operationId = _kernel.Submit(nodeId!, capability, arguments, options);
            if (!waitForCompletion)
            {
                pending.Complete(HostResponse.Json(202, new Dictionary<string, object>(StringComparer.Ordinal) { ["operationId"] = operationId.Value, ["status"] = "submitted" }));
                return;
            }

            pending._deferred = () =>
            {
                var result = _kernel.GetOperation(operationId);
                return result == null ? null : HostResponse.Json(200, ResultJson(result));
            };
            _deferred.Add(pending);
        }

        private void StartRecording(PendingRequest pending)
        {
            if (_recording != null)
            {
                pending.Complete(HostResponse.Error(409, "recording_active", "A recording is already in progress."));
                return;
            }

            var root = string.IsNullOrWhiteSpace(pending._body) ? new Dictionary<string, object>(StringComparer.Ordinal) : ParseBodyObject(pending._body);
            var path = StateValueJson.OptionalString(root, "path");
            if (string.IsNullOrWhiteSpace(path))
            {
                if (_options.DefaultRecordingDirectory == null)
                {
                    pending.Complete(HostResponse.Error(400, "bad_request", "The request body must name a recording 'path', or the host must set DefaultRecordingDirectory."));
                    return;
                }

                path = Path.Combine(_options.DefaultRecordingDirectory, "recording-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".srec");
            }

            var fullPath = Path.GetFullPath(path!);
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory!);
            _recording = _kernel.StartRecording(fullPath);
            _recordingPath = fullPath;
            pending.Complete(HostResponse.Json(200, new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = fullPath, ["recording"] = true }));
        }

        private void StopRecording(PendingRequest pending)
        {
            if (_recording == null)
            {
                pending.Complete(HostResponse.Error(409, "not_recording", "No recording is in progress."));
                return;
            }

            var summary = _recording.Stop();
            _recording = null;
            var path = _recordingPath;
            _recordingPath = null;
            var payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["path"] = path ?? string.Empty,
                ["entryCount"] = summary.EntryCount,
                ["isComplete"] = summary.IsComplete,
                ["applicationName"] = summary.ApplicationName ?? string.Empty,
            };
            if (summary.ContentHash.HasValue)
                payload["contentHash"] = summary.ContentHash.Value.ToString();
            pending.Complete(HostResponse.Json(200, payload));
        }

        private HostResponse RouteRead(PendingRequest pending)
        {
            var path = pending._path;
            if (pending._method == "GET" && path == "/v1/status")
            {
                return HostResponse.Json(
                    200,
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["protocolVersion"] = (long)ConnectionInfo.CurrentProtocolVersion,
                        ["appName"] = _kernel.ApplicationName,
                        ["tick"] = _kernel.CurrentTick,
                        ["lifecycle"] = _kernel.Lifecycle.ToString(),
                        ["recording"] = _recording != null,
                    }
                );
            }

            if (pending._method == "GET" && path == "/v1/nodes")
            {
                var nodes = new List<object>();
                foreach (var node in _kernel.Nodes.All)
                {
                    var capabilities = new List<object>();
                    foreach (var capability in node.Capabilities)
                    {
                        var parameters = new List<object>();
                        foreach (var parameter in capability.Parameters)
                        {
                            parameters.Add(
                                new Dictionary<string, object>(StringComparer.Ordinal)
                                {
                                    ["name"] = parameter.Name,
                                    ["kind"] = parameter.Kind.ToString(),
                                    ["required"] = parameter.Required,
                                }
                            );
                        }

                        capabilities.Add(
                            new Dictionary<string, object>(StringComparer.Ordinal)
                            {
                                ["name"] = capability.Name,
                                ["parameters"] = parameters,
                                ["precondition"] = capability.Precondition?.ToCanonicalString()!,
                                ["postcondition"] = capability.Postcondition?.ToCanonicalString()!,
                            }
                        );
                    }

                    var attributes = new Dictionary<string, object>(StringComparer.Ordinal);
                    foreach (var pair in node.Attributes)
                        attributes[pair.Key] = pair.Value;
                    nodes.Add(
                        new Dictionary<string, object>(StringComparer.Ordinal)
                        {
                            ["nodeId"] = node.NodeId,
                            ["attributes"] = attributes,
                            ["capabilities"] = capabilities,
                        }
                    );
                }

                return HostResponse.Json(200, new Dictionary<string, object>(StringComparer.Ordinal) { ["nodes"] = nodes });
            }

            if (pending._method == "GET" && path == "/v1/state")
            {
                var snapshot = _kernel.State.GetSnapshot();
                var documents = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var pair in snapshot.Documents)
                    documents[pair.Key] = StateValueJson.EncodeValues(pair.Value);
                return HostResponse.Json(
                    200,
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["revision"] = snapshot.Revision,
                        ["hash"] = snapshot.Hash.ToString(),
                        ["documents"] = documents,
                    }
                );
            }

            if (pending._method == "GET" && path.StartsWith("/v1/state/", StringComparison.Ordinal))
            {
                var documentId = Uri.UnescapeDataString(path.Substring("/v1/state/".Length));
                var fields = _kernel.State.GetDocument(documentId);
                if (fields == null)
                    return HostResponse.Error(404, "not_found", "Unknown state document '" + documentId + "'.");
                return HostResponse.Json(200, new Dictionary<string, object>(StringComparer.Ordinal) { ["documentId"] = documentId, ["fields"] = StateValueJson.EncodeValues(fields) });
            }

            if (pending._method == "GET" && path == "/v1/operations")
            {
                var limit = 64;
                if (pending._query.TryGetValue("limit", out var limitText) && (!int.TryParse(limitText, NumberStyles.Integer, CultureInfo.InvariantCulture, out limit) || limit < 0))
                    return HostResponse.Error(400, "bad_request", "The 'limit' query value must be a non-negative integer.");
                var operations = new List<object>();
                foreach (var result in _kernel.GetRecentOperations(limit))
                    operations.Add(ResultJson(result));
                return HostResponse.Json(200, new Dictionary<string, object>(StringComparer.Ordinal) { ["operations"] = operations });
            }

            if (pending._method == "GET" && path.StartsWith("/v1/operations/", StringComparison.Ordinal))
            {
                var idText = path.Substring("/v1/operations/".Length);
                if (!long.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                    return HostResponse.Error(404, "not_found", "Unknown operation '" + idText + "'.");
                var result = _kernel.GetOperation(new OperationId(value));
                if (result == null)
                    return HostResponse.Error(404, "not_found", "Unknown operation '" + idText + "'.");
                return HostResponse.Json(200, ResultJson(result));
            }

            return HostResponse.Error(404, "not_found", "No route matches " + pending._method + " " + path + ".");
        }

        private static Dictionary<string, object> ResultJson(OperationResult result)
        {
            var payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["operationId"] = result.OperationId.Value,
                ["nodeId"] = result.NodeId,
                ["capability"] = result.Capability,
                ["submittedTick"] = result.SubmittedTick,
                ["completedTick"] = result.CompletedTick,
                ["outcome"] = result.Outcome.ToString(),
                ["outputs"] = StateValueJson.EncodeValues(result.Outputs),
                ["semanticHash"] = result.SemanticHash.ToString(),
            };
            if (result.Reason != null)
                payload["reason"] = result.Reason;
            return payload;
        }

        private Dictionary<string, StateValue> ConvertArguments(object node, string nodeId, string capability)
        {
            var map = node as Dictionary<string, object>;
            if (map == null)
                throw new FormatException("The 'arguments' value must be a JSON object.");
            CapabilityDescriptor? descriptor = null;
            if (_kernel.Nodes.TryGet(nodeId, out var nodeDescriptor))
                descriptor = nodeDescriptor.FindCapability(capability);
            var result = new Dictionary<string, StateValue>(StringComparer.Ordinal);
            foreach (var pair in map)
            {
                if (pair.Value is Dictionary<string, object> encoded && encoded.ContainsKey("kind") && encoded.ContainsKey("value"))
                {
                    result[pair.Key] = StateValueJson.Decode(encoded);
                }
                else
                {
                    result[pair.Key] = CoercePlainValue(pair.Value, FindParameter(descriptor, pair.Key), pair.Key);
                }
            }

            return result;
        }

        private static CapabilityParameter? FindParameter(CapabilityDescriptor? descriptor, string name)
        {
            if (descriptor == null)
                return null;
            foreach (var parameter in descriptor.Parameters)
            {
                if (string.Equals(parameter.Name, name, StringComparison.Ordinal))
                    return parameter;
            }

            return null;
        }

        private static StateValue CoercePlainValue(object value, CapabilityParameter? parameter, string name)
        {
            if (value == null)
                throw new FormatException("Argument '" + name + "' must not be null.");
            if (parameter != null)
            {
                switch (parameter.Kind)
                {
                    case StateFieldKind.Boolean:
                        if (value is bool boolean)
                            return StateValue.FromBoolean(boolean);
                        break;
                    case StateFieldKind.Int32:
                        if (value is long int32)
                            return StateValue.FromInt32(checked((int)int32));
                        if (value is double int32Number && IsIntegral(int32Number))
                            return StateValue.FromInt32(checked((int)int32Number));
                        break;
                    case StateFieldKind.Int64:
                        if (value is long int64)
                            return StateValue.FromInt64(int64);
                        if (value is double int64Number && IsIntegral(int64Number))
                            return StateValue.FromInt64(checked((long)int64Number));
                        break;
                    case StateFieldKind.Double:
                        if (value is long integer)
                            return StateValue.FromDouble(integer);
                        if (value is double number)
                            return StateValue.FromDouble(number);
                        break;
                    case StateFieldKind.String:
                        if (value is string text)
                            return StateValue.FromString(text);
                        break;
                }

                throw new FormatException("Argument '" + name + "' must be " + parameter.Kind + ".");
            }

            switch (value)
            {
                case bool boolean:
                    return StateValue.FromBoolean(boolean);
                case long integer:
                    return StateValue.FromInt64(integer);
                case double number:
                    return StateValue.FromDouble(number);
                case string text:
                    return StateValue.FromString(text);
                default:
                    throw new FormatException("Argument '" + name + "' has an unsupported JSON value.");
            }
        }

        private static bool IsIntegral(double value) => value == Math.Floor(value) && !double.IsNaN(value) && !double.IsInfinity(value);

        private static Dictionary<string, object> ParseBodyObject(string body)
        {
            var parsed = JsonParser.Parse(body);
            var map = parsed as Dictionary<string, object>;
            if (map == null)
                throw new FormatException("The request body must be a JSON object.");
            return map;
        }

        private async Task ListenLoopAsync(HttpListener listener, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                HttpListenerContext context;
                try
                {
                    context = await listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception) when (token.IsCancellationRequested || _disposed)
                {
                    break;
                }

                Forget(HandleRequestAsync(context));
            }
        }

        [SuppressMessage("Design", "CA1031", Justification = "The listener loop must not fault on a single bad connection; failures are answered with a 500 or a dropped connection.")]
        private async Task HandleRequestAsync(HttpListenerContext context)
        {
            try
            {
                var response = await DispatchHttpAsync(context).ConfigureAwait(false);
                await WriteResponseAsync(context, response).ConfigureAwait(false);
            }
            catch (Exception)
            {
                try
                {
                    await WriteResponseAsync(context, HostResponse.Error(500, "internal_error", "The host failed to handle the request.")).ConfigureAwait(false);
                }
                catch (Exception) { }
            }
        }

        private async Task<HostResponse> DispatchHttpAsync(HttpListenerContext context)
        {
            var request = context.Request;
            if (request.Headers["Origin"] != null)
                return HostResponse.Error(403, "origin_forbidden", "Requests with an Origin header are not accepted.");
            if (!IsAuthorized(request.Headers["Authorization"]))
                return HostResponse.Error(401, "unauthorized", "Missing or invalid bearer token.");
            var body = string.Empty;
            if (request.HasEntityBody)
            {
                if (request.ContentLength64 > MaxRequestBodyBytes)
                    return HostResponse.Error(413, "payload_too_large", "The request body exceeds the limit of " + MaxRequestBodyBytes.ToString(CultureInfo.InvariantCulture) + " bytes.");
                using (var buffer = new MemoryStream())
                {
                    var chunk = new byte[8192];
                    int read;
                    while ((read = await request.InputStream.ReadAsync(chunk.AsMemory(0, chunk.Length), CancellationToken.None).ConfigureAwait(false)) > 0)
                    {
                        if (buffer.Length + read > MaxRequestBodyBytes)
                            return HostResponse.Error(413, "payload_too_large", "The request body exceeds the limit of " + MaxRequestBodyBytes.ToString(CultureInfo.InvariantCulture) + " bytes.");
                        buffer.Write(chunk, 0, read);
                    }

                    body = Encoding.UTF8.GetString(buffer.ToArray());
                }
            }

            var pending = new PendingRequest(request.HttpMethod, request.Url?.AbsolutePath ?? string.Empty, ParseQuery(request.Url?.Query), body);
            _queue.Enqueue(pending);
            var completed = await Task.WhenAny(pending.Completion, Task.Delay(_options.RequestTimeout)).ConfigureAwait(false);
            if (completed != pending.Completion)
            {
                pending.Cancel();
                return HostResponse.Error(503, "main_thread_timeout", "The host did not process the request in time. The request was not cancelled and may still be processed by a later tick.");
            }

            return await pending.Completion.ConfigureAwait(false);
        }

        private bool IsAuthorized(string? header)
        {
            const string prefix = "Bearer ";
            if (header == null || !header.StartsWith(prefix, StringComparison.Ordinal))
                return false;
            var provided = Encoding.UTF8.GetBytes(header.Substring(prefix.Length));
            var expected = Encoding.UTF8.GetBytes(_token);
            if (provided.Length != expected.Length)
                return false;
            return CryptographicOperations.FixedTimeEquals(provided, expected);
        }

        private static async Task WriteResponseAsync(HttpListenerContext context, HostResponse response)
        {
            var bytes = Encoding.UTF8.GetBytes(response._body);
            context.Response.StatusCode = response._status;
            context.Response.ContentType = "application/json; charset=utf-8";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes.AsMemory(0, bytes.Length), CancellationToken.None).ConfigureAwait(false);
            context.Response.OutputStream.Close();
            context.Response.Close();
        }

        private static Dictionary<string, string> ParseQuery(string? query)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(query))
                return result;
            foreach (var pair in query!.TrimStart('?').Split('&'))
            {
                if (pair.Length == 0)
                    continue;
                var separator = pair.IndexOf('=');
                if (separator < 0)
                {
                    result[Uri.UnescapeDataString(pair)] = string.Empty;
                }
                else
                {
                    result[Uri.UnescapeDataString(pair.Substring(0, separator))] = Uri.UnescapeDataString(pair.Substring(separator + 1));
                }
            }

            return result;
        }

        private string ResolveConnectionFilePath()
        {
            if (_options.ConnectionFilePath != null)
                return Path.GetFullPath(_options.ConnectionFilePath);
            var fromEnvironment = Environment.GetEnvironmentVariable("SIGNALROUTER_CONNECTION_FILE");
            if (!string.IsNullOrEmpty(fromEnvironment))
                return Path.GetFullPath(fromEnvironment!);
            return Path.Combine(Directory.GetCurrentDirectory(), ".signalrouter", "connection.json");
        }

        private void WriteConnectionFile()
        {
            var connection = _connection!;
            var path = connection.ConnectionFilePath;
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory!);
            var payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["protocolVersion"] = (long)connection.ProtocolVersion,
                ["pid"] = (long)connection.ProcessId,
                ["appName"] = connection.ApplicationName,
                ["baseUrl"] = connection.BaseUrl,
                ["token"] = connection.Token,
                ["startedAtUtc"] = connection.StartedAtUtc.ToString("o", CultureInfo.InvariantCulture),
            };
            var tempPath = path + "." + connection.ProcessId.ToString(CultureInfo.InvariantCulture) + ".tmp";
            File.WriteAllText(tempPath, JsonWriter.Write(payload));
            RestrictToOwner(tempPath);
            if (File.Exists(path))
                File.Replace(tempPath, path, null);
            else
                File.Move(tempPath, path);
        }

        private void DeleteConnectionFile()
        {
            if (_connection == null)
                return;
            try
            {
                File.Delete(_connection.ConnectionFilePath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void RestrictToOwner(string path)
        {
            try
            {
                if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && NativeMethods.Chmod(path, OwnerOnlyFileMode) != 0)
                    return;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        private void StopListener()
        {
            try
            {
                _listener?.Stop();
                _listener?.Close();
            }
            catch (ObjectDisposedException) { }

            _listener = null;
        }

        private static int FindFreePort()
        {
            var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            try
            {
                return ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            finally
            {
                probe.Stop();
            }
        }

        private static string GenerateToken()
        {
            var bytes = new byte[TokenByteCount];
            using (var generator = RandomNumberGenerator.Create())
            {
                generator.GetBytes(bytes);
            }

            return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        }

        private static int CurrentProcessId()
        {
            using (var process = Process.GetCurrentProcess())
            {
                return process.Id;
            }
        }

        private static void Forget(Task task) => task.ContinueWith(completed => _ = completed.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SignalRouterHost));
        }
    }
}
