using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Http.Tests
{
    [TestFixture]
    public sealed class SignalRouterHttpHostAndCliTests
    {
        private static readonly CapabilityId _invokeCap = new CapabilityId("ui.invoke");
        private static readonly CapabilityId _setValueCap = new CapabilityId("ui.set-value");
        private static readonly CapabilityId _closeCap = new CapabilityId("ui.close");

        private sealed class SandboxWorld : IDisposable
        {
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly Task _pumpTask;
            private readonly object _gate = new object();

            internal SandboxWorld(bool withRecordingAndReplay = false, int maxBodyBytes = HttpHostOptions.DefaultMaxRequestBodyBytes, string? connectionFilePath = null)
            {
                Store = new InMemorySessionStore();
                var options = new SignalRouterOptions
                {
                    Recorder = withRecordingAndReplay ? new DurableSessionRecorder(Store, new RecordingOptions(allowNonDurableStore: true)) : NullSessionRecorder.Instance,
                };
                Kernel = CreateKernel(options, out var executor);
                Executor = executor;

                var hostOptions = new HttpHostOptions
                {
                    ConnectionFilePath = connectionFilePath,
                    MaxRequestBodyBytes = maxBodyBytes,
                    SessionStore = withRecordingAndReplay ? Store : null,
                    ReplayEnvironmentFactory = withRecordingAndReplay ? new SandboxReplayFactory() : null,
                };
                Host = new SignalRouterHttpHost(Kernel, hostOptions);
                Host.Start();

                _pumpTask = Task.Run(() => PumpLoop(_cts.Token));
            }

            internal SignalRouterKernel Kernel { get; }

            internal SandboxExecutor Executor { get; }

            internal InMemorySessionStore Store { get; }

            internal SignalRouterHttpHost Host { get; }

            private void PumpLoop(CancellationToken token)
            {
                while (!token.IsCancellationRequested)
                {
                    lock (_gate)
                    {
                        Host.ProcessPendingRequests(16);
                        Kernel.Advance(new AdvanceBudget(32));
                    }

                    Thread.Sleep(2);
                }
            }

            internal static SignalRouterKernel CreateKernel(SignalRouterOptions options, out SandboxExecutor executor)
            {
                var kernel = new SignalRouterKernel(options);
                kernel.Registry.RegisterCapability(new CapabilityDescriptor(_invokeCap));
                kernel.Registry.RegisterCapability(new CapabilityDescriptor(_setValueCap, new ArgumentSchema(ImmutableArray.Create(new ArgumentField("value", FieldType.String, required: true, Sensitivity.Standard)))));
                kernel.Registry.RegisterCapability(new CapabilityDescriptor(_closeCap));
                kernel.Registry.RegisterNode(new NodeDescriptor(new NodeId("menu.start"), new[] { _invokeCap, _closeCap }, NodeRole.Button, attributes: ImmutableArray.Create(new NodeAttribute("label", FieldValue.FromString("Start")))));
                kernel.Registry.RegisterNode(new NodeDescriptor(new NodeId("settings.name"), new[] { _setValueCap }, NodeRole.Textbox, attributes: ImmutableArray.Create(new NodeAttribute("value", FieldValue.FromString("init")))));
                kernel.Registry.RegisterViewContract(new ViewContractDescriptor(RecordingOpenRequest.DefaultRecordViewId, ViewFamily.Record, ViewContractDescriptor.RootScope, 128, 4096, includeKeylessNodes: false));

                executor = new SandboxExecutor(kernel);
                kernel.Start(executor);
                kernel.Advance(new AdvanceBudget(16));
                return kernel;
            }

            public void Dispose()
            {
                _cts.Cancel();
                try
                {
                    _pumpTask.Wait(TimeSpan.FromSeconds(2));
                }
                catch (AggregateException) { }

                Host.Dispose();
                Kernel.Dispose();
                _cts.Dispose();
            }
        }

        private sealed class SandboxExecutor : ISideEffectExecutor
        {
            private readonly SignalRouterKernel _kernel;

            internal SandboxExecutor(SignalRouterKernel kernel)
            {
                _kernel = kernel;
            }

            internal int InvokeCount { get; private set; }

            internal int CloseCount { get; private set; }

            internal string? LastSetValue { get; private set; }

            public SideEffectResolution Execute(SideEffectRequest request)
            {
                if (request.Invocation.Capability.Equals(_invokeCap))
                {
                    InvokeCount++;
                    _kernel.Registry.UpdateAttributes(request.Target, ImmutableArray.Create(new NodeAttribute("clicks", FieldValue.FromInt64(InvokeCount))));
                    return SideEffectResolution.Succeeded(CompletionEvidence.DefaultApplied);
                }

                if (request.Invocation.Capability.Equals(_setValueCap))
                {
                    foreach (var field in request.Payload.Fields)
                    {
                        if (string.Equals(field.Name, "value", StringComparison.Ordinal) && field.Value.Kind == FieldValueKind.String)
                        {
                            LastSetValue = field.Value.AsString;
                            _kernel.Registry.UpdateAttributes(request.Target, ImmutableArray.Create(new NodeAttribute("value", field.Value)));
                        }
                    }

                    return SideEffectResolution.Succeeded(CompletionEvidence.DefaultApplied);
                }

                if (request.Invocation.Capability.Equals(_closeCap))
                {
                    CloseCount++;
                    _kernel.Registry.UpdateAttributes(request.Target, ImmutableArray.Create(new NodeAttribute("closed", FieldValue.FromBoolean(true))));
                    return SideEffectResolution.Succeeded(CompletionEvidence.DefaultApplied);
                }

                return SideEffectResolution.Rejected(OutcomeReason.CapabilityUnavailable);
            }

            public void Attach(ISideEffectCompletionSink sink) { }

            public void Detach() { }

            public void RequestCancel(OperationId operationId) { }
        }

        private sealed class SandboxReplayFactory : IReplayEnvironmentFactory
        {
            public IReplayEnvironment Create(EvidenceCheckpoint opened, ISessionRecorder capture)
            {
                var options = new SignalRouterOptions { InstanceId = opened.InstanceId, Recorder = capture };
                var kernel = SandboxWorld.CreateKernel(options, out _);
                return new SandboxReplayEnvironment(kernel);
            }

            private sealed class SandboxReplayEnvironment : IReplayEnvironment
            {
                internal SandboxReplayEnvironment(SignalRouterKernel kernel)
                {
                    Kernel = kernel;
                }

                public SignalRouterKernel Kernel { get; }

                public bool Advance()
                {
                    var report = Kernel.Advance(new AdvanceBudget(16));
                    return report.TurnsExecuted > 0 || report.WorkRemaining;
                }

                public void AdvanceAdmissionOnly() => Kernel.Advance(new AdvanceBudget(1));

                public void Dispose() => Kernel.Dispose();
            }
        }

        private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(params string[] args)
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var cli = new SignalRouterCli(stdout, stderr);
            var code = await cli.RunAsync(args);
            return (code, stdout.ToString().Trim(), stderr.ToString().Trim());
        }

        [Test]
        public async Task SecurityChecks_RejectMissingAuth_OriginHeader_AndOversizedBody()
        {
            using var world = new SandboxWorld(maxBodyBytes: 64);
            using var client = new HttpClient { BaseAddress = world.Host.Endpoint };

            using (var unauth = await client.GetAsync(SignalRouterHttpRoutes.Nodes))
            {
                Assert.That(unauth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            }

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", world.Host.Token);

            using (var originReq = new HttpRequestMessage(HttpMethod.Get, SignalRouterHttpRoutes.Nodes))
            {
                originReq.Headers.Add("Origin", "http://evil.example");
                using var originResp = await client.SendAsync(originReq);
                Assert.That(originResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            using (var bigReq = new HttpRequestMessage(HttpMethod.Post, SignalRouterHttpRoutes.Invocations))
            {
                bigReq.Content = new StringContent(new string('x', 200), Encoding.UTF8, "application/json");
                using var bigResp = await client.SendAsync(bigReq);
                Assert.That(bigResp.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
            }
        }

        [Test]
        public async Task CliRoundTrip_CoversAllEndpoints_RecordingAndReplay()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "sr-http-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var connectionFile = Path.Combine(tempDir, "signalrouter.json");
            try
            {
                using (var world = new SandboxWorld(withRecordingAndReplay: true, connectionFilePath: connectionFile))
                {
                    Assert.That(File.Exists(connectionFile), Is.True);

                    var nodes = await RunCliAsync("--connection-file", connectionFile, "nodes");
                    Assert.That(nodes.ExitCode, Is.EqualTo(0), nodes.Stderr);
                    Assert.That(nodes.Stdout, Does.Contain("menu.start"));
                    Assert.That(nodes.Stdout, Does.Contain("settings.name"));

                    var node = await RunCliAsync("--connection-file", connectionFile, "node", "menu.start");
                    Assert.That(node.ExitCode, Is.EqualTo(0), node.Stderr);
                    Assert.That(node.Stdout, Does.Contain("ui.invoke"));

                    var recStart = await RunCliAsync("--connection-file", connectionFile, "record", "start");
                    Assert.That(recStart.ExitCode, Is.EqualTo(0), recStart.Stderr);
                    Assert.That(recStart.Stdout, Does.Contain("\"isRecording\":true"));

                    var invoke = await RunCliAsync("--connection-file", connectionFile, "invoke", "menu.start");
                    Assert.That(invoke.ExitCode, Is.EqualTo(0), invoke.Stderr);
                    var invokeDto = JsonSerializer.Deserialize<OperationResponseDto>(invoke.Stdout, SignalRouterWireJson.Options)!;
                    Assert.That(invokeDto.Outcome, Is.EqualTo("Succeeded"));
                    Assert.That(world.Executor.InvokeCount, Is.EqualTo(1));

                    var opQuery = await RunCliAsync("--connection-file", connectionFile, "request", invokeDto.OperationId);
                    Assert.That(opQuery.ExitCode, Is.EqualTo(0), opQuery.Stderr);
                    Assert.That(opQuery.Stdout, Does.Contain("Succeeded"));

                    var set = await RunCliAsync("--connection-file", connectionFile, "set", "settings.name", "player-one");
                    Assert.That(set.ExitCode, Is.EqualTo(0), set.Stderr);
                    Assert.That(world.Executor.LastSetValue, Is.EqualTo("player-one"));

                    var close = await RunCliAsync("--connection-file", connectionFile, "close", "menu.start");
                    Assert.That(close.ExitCode, Is.EqualTo(0), close.Stderr);
                    Assert.That(world.Executor.CloseCount, Is.EqualTo(1));

                    var recStop = await RunCliAsync("--connection-file", connectionFile, "record", "stop");
                    Assert.That(recStop.ExitCode, Is.EqualTo(0), recStop.Stderr);
                    Assert.That(recStop.Stdout, Does.Contain("\"isRecording\":false"));

                    var replay = await RunCliAsync("--connection-file", connectionFile, "replay");
                    Assert.That(replay.ExitCode, Is.EqualTo(0), replay.Stderr);
                    Assert.That(replay.Stdout, Does.Contain("\"status\":\"Matched\""));
                }

                Assert.That(File.Exists(connectionFile), Is.False, "Dispose must delete signalrouter.json.");
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        [Test]
        public async Task CliExitCodes_UsageIs2_MissingConnectionOrStalePidIs1()
        {
            var usage = await RunCliAsync("not-a-command");
            Assert.That(usage.ExitCode, Is.EqualTo(2));

            var missing = await RunCliAsync("--connection-file", "/tmp/nonexistent-signalrouter-" + Guid.NewGuid().ToString("N") + ".json", "nodes");
            Assert.That(missing.ExitCode, Is.EqualTo(1));

            var stalePath = Path.Combine(Path.GetTempPath(), "sr-stale-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                ConnectionFile.Write(
                    stalePath,
                    new ConnectionFileData
                    {
                        ProcessId = 999999999,
                        Url = "http://127.0.0.1:65432/",
                        Port = 65432,
                        Token = "dead-token",
                        StartedAtUtc = DateTimeOffset.UtcNow,
                    }
                );
                var stale = await RunCliAsync("--connection-file", stalePath, "nodes");
                Assert.That(stale.ExitCode, Is.EqualTo(1));
                Assert.That(stale.Stderr, Does.Contain("stopped process"));
            }
            finally
            {
                ConnectionFile.Delete(stalePath);
            }
        }
    }
}
