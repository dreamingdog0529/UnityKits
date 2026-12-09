using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Http.Tests
{
    [TestFixture]
    [NonParallelizable]
    public sealed class DebugSignalHttpAndCliTests
    {
        private string? _savedEnvUrl;
        private string? _savedEnvToken;
        private string? _savedEnvConnectionFile;

        [SetUp]
        public void SaveAndClearEnvironmentVariables()
        {
            _savedEnvUrl = Environment.GetEnvironmentVariable("UNITYKITS_DEBUG_URL");
            _savedEnvToken = Environment.GetEnvironmentVariable("UNITYKITS_DEBUG_TOKEN");
            _savedEnvConnectionFile = Environment.GetEnvironmentVariable("UNITYKITS_DEBUG_CONNECTION_FILE");
            Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_URL", null);
            Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_TOKEN", null);
            Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_CONNECTION_FILE", null);
        }

        [TearDown]
        public void RestoreEnvironmentVariables()
        {
            Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_URL", _savedEnvUrl);
            Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_TOKEN", _savedEnvToken);
            Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_CONNECTION_FILE", _savedEnvConnectionFile);
        }

        private static string ReadExpectedVersion()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current is not null)
            {
                var propsPath = Path.Combine(current.FullName, "packages", "Debug", "Directory.Build.props");
                if (File.Exists(propsPath))
                {
                    var content = File.ReadAllText(propsPath);
                    var start = content.IndexOf("<Version>", StringComparison.Ordinal);
                    var end = content.IndexOf("</Version>", StringComparison.Ordinal);
                    if (start >= 0 && end > start)
                    {
                        return content.Substring(start + 9, end - start - 9).Trim();
                    }
                }

                current = current.Parent;
            }

            throw new InvalidOperationException("Could not locate packages/Debug/Directory.Build.props.");
        }

        private sealed class CustomActionNode : SignalNodeBase
        {
            private static readonly string[] _actions = { "ping" };
            private readonly Action<string> _onPing;

            internal CustomActionNode(string id, Action<string> onPing)
                : base(id)
            {
                _onPing = onPing;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(Id, SignalNodeKind.Custom, true, _actions);

            protected override SignalResult OnCustomAction(SignalCommand command)
            {
                if (string.Equals(command.Action, "ping", StringComparison.Ordinal))
                {
                    var message =
                        command.TryGetArgument("message", out var val) && val.TryGetString(out var text)
                            ? text
                            : "pong";
                    _onPing(message);
                    return SignalResult.Succeeded();
                }

                return base.OnCustomAction(command);
            }
        }

        private sealed class SandboxWorld : IDisposable
        {
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly Task _pumpTask;
            private readonly object _gate = new object();

            internal SandboxWorld(
                bool withRecordingAndReplay = false,
                int maxBodyBytes = DebugHttpServerBuilder.DefaultMaxRequestBodyBytes,
                string? connectionFilePath = null
            )
            {
                Store = new InMemorySignalRecordingStore();
                Host = CreateHost(withRecordingAndReplay ? Store : null, out var state);
                State = state;

                Server = DebugHttpServer
                    .Create(Host)
                    .WithConnectionFile(connectionFilePath)
                    .WithMaxRequestBodyBytes(maxBodyBytes)
                    .WithReplayHostFactory(withRecordingAndReplay ? () => CreateHost(null, out _) : null)
                    .Build()
                    .Start();

                _pumpTask = Task.Run(() => PumpLoop(_cts.Token));
            }

            internal SignalHost Host { get; }

            internal WorldState State { get; }

            internal InMemorySignalRecordingStore Store { get; }

            internal DebugHttpServer Server { get; }

            internal sealed class WorldState
            {
                private int _invokeCount;
                private int _closeCount;
                private string _name = "init";
                private string? _lastPing;

                internal int InvokeCount => Volatile.Read(ref _invokeCount);
                internal int CloseCount => Volatile.Read(ref _closeCount);

                internal string Name
                {
                    get => Volatile.Read(ref _name);
                    set => Volatile.Write(ref _name, value);
                }

                internal string? LastPing
                {
                    get => Volatile.Read(ref _lastPing);
                    set => Volatile.Write(ref _lastPing, value);
                }

                internal void IncrementInvoke() => Interlocked.Increment(ref _invokeCount);

                internal void IncrementClose() => Interlocked.Increment(ref _closeCount);
            }

            private void PumpLoop(CancellationToken token)
            {
                while (!token.IsCancellationRequested)
                {
                    lock (_gate)
                    {
                        Server.ProcessPendingRequests(16);
                        Host.ProcessPending(32);
                    }

                    Thread.Sleep(2);
                }
            }

            internal static SignalHost CreateHost(ISignalRecordingStore? store, out WorldState state)
            {
                var localState = new WorldState();
                state = localState;

                var host = SignalHost.Create().WithRecordingStore(store).Build();
                host.RegisterButton(
                    "menu.start",
                    () => localState.IncrementInvoke(),
                    "Start",
                    onClose: () => localState.IncrementClose()
                );
                host.RegisterNode(
                    new StringInputNode("settings.name", () => localState.Name, v => localState.Name = v)
                );
                host.RegisterNode(new CustomActionNode("debug.ping", msg => localState.LastPing = msg));
                host.RegisterStateProvider("world", () =>
                    new Dictionary<string, SignalValue>
                    {
                        ["invokes"] = SignalValue.From(localState.InvokeCount),
                        ["closes"] = SignalValue.From(localState.CloseCount),
                        ["name"] = SignalValue.From(localState.Name),
                        ["lastPing"] = SignalValue.From(localState.LastPing),
                    }
                );
                return host;
            }

            private sealed class StringInputNode : SignalNodeBase
            {
                private static readonly string[] _actions = { SignalActions.SetValue };
                private readonly Func<string> _getter;
                private readonly Action<string> _setter;

                internal StringInputNode(string id, Func<string> getter, Action<string> setter)
                    : base(id)
                {
                    _getter = getter;
                    _setter = setter;
                }

                public override SignalNodeSnapshot CaptureSnapshot() =>
                    new SignalNodeSnapshot(Id, SignalNodeKind.Input, true, _actions, SignalValue.From(_getter()));

                protected override SignalResult OnSetValue(SignalValue value)
                {
                    if (!value.TryGetString(out var text))
                    {
                        return SignalResult.Rejected("InvalidValue", "String required.");
                    }

                    _setter(text);
                    return SignalResult.Succeeded();
                }
            }

            public void Dispose()
            {
                _cts.Cancel();
                try
                {
                    _pumpTask.Wait(TimeSpan.FromSeconds(2));
                }
                catch (AggregateException) { }

                Server.Dispose();
                Host.Dispose();
                _cts.Dispose();
            }
        }

        private static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(params string[] args)
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            var cli = new DebugCli(stdout, stderr);
            var code = await cli.RunAsync(args);
            return (code, stdout.ToString().Trim(), stderr.ToString().Trim());
        }

        [Test]
        public async Task SecurityChecks_RejectMissingAuth_OriginHeader_AndOversizedBody()
        {
            using var world = new SandboxWorld(maxBodyBytes: 64);
            using var client = new HttpClient { BaseAddress = world.Server.Endpoint };

            using (var unauth = await client.GetAsync(DebugHttpRoutes.SignalNodes))
            {
                Assert.That(unauth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            }

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", world.Server.Token);

            using (var originReq = new HttpRequestMessage(HttpMethod.Get, DebugHttpRoutes.SignalNodes))
            {
                originReq.Headers.Add("Origin", "http://evil.example");
                using var originResp = await client.SendAsync(originReq);
                Assert.That(originResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            using (var bigReq = new HttpRequestMessage(HttpMethod.Post, DebugHttpRoutes.SignalCommands))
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
            var connectionFile = Path.Combine(tempDir, "unitykits-debug.json");
            try
            {
                var help = await RunCliAsync("--help");
                Assert.That(help.ExitCode, Is.EqualTo(0));
                Assert.That(help.Stdout, Does.Contain("Usage: unitykits-debug"));

                var version = await RunCliAsync("--version");
                Assert.That(version.ExitCode, Is.EqualTo(0));
                Assert.That(version.Stdout, Is.EqualTo(ReadExpectedVersion()));

                using (var world = new SandboxWorld(withRecordingAndReplay: true, connectionFilePath: connectionFile))
                {
                    Assert.That(File.Exists(connectionFile), Is.True);

                    var status = await RunCliAsync("--connection-file", connectionFile, "status");
                    Assert.That(status.ExitCode, Is.EqualTo(0), status.Stderr);
                    Assert.That(status.Stdout, Does.Contain("\"nodeCount\":3"));

                    var nodes = await RunCliAsync("--connection-file", connectionFile, "nodes");
                    Assert.That(nodes.ExitCode, Is.EqualTo(0), nodes.Stderr);
                    Assert.That(nodes.Stdout, Does.Contain("menu.start"));
                    Assert.That(nodes.Stdout, Does.Contain("settings.name"));

                    var node = await RunCliAsync("--connection-file", connectionFile, "node", "menu.start");
                    Assert.That(node.ExitCode, Is.EqualTo(0), node.Stderr);
                    Assert.That(node.Stdout, Does.Contain("invoke"));

                    var snapshot = await RunCliAsync("--connection-file", connectionFile, "snapshot");
                    Assert.That(snapshot.ExitCode, Is.EqualTo(0), snapshot.Stderr);
                    Assert.That(snapshot.Stdout, Does.Contain("sha256:"));

                    var recStart = await RunCliAsync(
                        "--connection-file",
                        connectionFile,
                        "record",
                        "start",
                        "--id",
                        "e2e-session"
                    );
                    Assert.That(recStart.ExitCode, Is.EqualTo(0), recStart.Stderr);
                    Assert.That(recStart.Stdout, Does.Contain("\"isRecording\":true"));

                    var invoke = await RunCliAsync("--connection-file", connectionFile, "invoke", "menu.start");
                    Assert.That(invoke.ExitCode, Is.EqualTo(0), invoke.Stderr);
                    var invokeDto = JsonSerializer.Deserialize<SignalCommandResponseDto>(
                        invoke.Stdout,
                        DebugHttpJson.Options
                    )!;
                    Assert.That(invokeDto.Status, Is.EqualTo("Succeeded"));
                    Assert.That(world.State.InvokeCount, Is.EqualTo(1));

                    var cmdQuery = await RunCliAsync(
                        "--connection-file",
                        connectionFile,
                        "command",
                        invokeDto.CommandId
                    );
                    Assert.That(cmdQuery.ExitCode, Is.EqualTo(0), cmdQuery.Stderr);
                    Assert.That(cmdQuery.Stdout, Does.Contain("Succeeded"));

                    var set = await RunCliAsync(
                        "--connection-file",
                        connectionFile,
                        "set",
                        "settings.name",
                        "player-one"
                    );
                    Assert.That(set.ExitCode, Is.EqualTo(0), set.Stderr);
                    Assert.That(world.State.Name, Is.EqualTo("player-one"));

                    var custom = await RunCliAsync(
                        "--connection-file",
                        connectionFile,
                        "send",
                        "debug.ping",
                        "ping",
                        "--arg",
                        "message=hello"
                    );
                    Assert.That(custom.ExitCode, Is.EqualTo(0), custom.Stderr);
                    Assert.That(world.State.LastPing, Is.EqualTo("hello"));

                    var close = await RunCliAsync("--connection-file", connectionFile, "close", "menu.start");
                    Assert.That(close.ExitCode, Is.EqualTo(0), close.Stderr);
                    Assert.That(world.State.CloseCount, Is.EqualTo(1));

                    var recStop = await RunCliAsync("--connection-file", connectionFile, "record", "stop");
                    Assert.That(recStop.ExitCode, Is.EqualTo(0), recStop.Stderr);
                    Assert.That(recStop.Stdout, Does.Contain("\"isRecording\":false"));
                    Assert.That(recStop.Stdout, Does.Contain("\"stepCount\":4"));

                    var recordings = await RunCliAsync("--connection-file", connectionFile, "recordings");
                    Assert.That(recordings.ExitCode, Is.EqualTo(0), recordings.Stderr);
                    Assert.That(recordings.Stdout, Does.Contain("e2e-session"));

                    var replay = await RunCliAsync("--connection-file", connectionFile, "replay");
                    Assert.That(replay.ExitCode, Is.EqualTo(0), replay.Stderr);
                    Assert.That(replay.Stdout, Does.Contain("\"status\":\"Matched\""));
                }

                Assert.That(File.Exists(connectionFile), Is.False, "Dispose must delete unitykits-debug.json.");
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

            var missing = await RunCliAsync(
                "--connection-file",
                Path.Combine(Path.GetTempPath(), "nonexistent-debug-" + Guid.NewGuid().ToString("N") + ".json"),
                "nodes"
            );
            Assert.That(missing.ExitCode, Is.EqualTo(1));

            var stalePath = Path.Combine(Path.GetTempPath(), "sr-stale-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                DebugConnectionFile.Write(
                    stalePath,
                    new DebugConnectionInfo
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
                DebugConnectionFile.Delete(stalePath);
            }
        }

        [Test]
        public async Task Cli_NodesFilter_Wait_Cancel_AndPrettyOutput_Work()
        {
            using var world = new SandboxWorld();

            var (filterCode, filterOut, _) = await RunCliAsync(
                "--url",
                world.Server.Endpoint.ToString(),
                "--token",
                world.Server.Token,
                "--pretty",
                "nodes",
                "--kind",
                "Button",
                "--prefix",
                "menu.",
                "--enabled-only"
            );
            Assert.That(filterCode, Is.EqualTo(0));
            Assert.That(filterOut, Does.Contain("\n"));
            using (var doc = JsonDocument.Parse(filterOut))
            {
                var nodes = doc.RootElement.GetProperty("nodes");
                Assert.That(nodes.GetArrayLength(), Is.EqualTo(1));
                Assert.That(nodes[0].GetProperty("id").GetString(), Is.EqualTo("menu.start"));
            }

            var (waitOkCode, waitOkOut, _) = await RunCliAsync(
                "--url",
                world.Server.Endpoint.ToString(),
                "--token",
                world.Server.Token,
                "wait",
                "settings.name",
                "--value",
                "init",
                "--enabled",
                "true",
                "--timeout",
                "1000"
            );
            Assert.That(waitOkCode, Is.EqualTo(0));
            using (var doc = JsonDocument.Parse(waitOkOut))
            {
                Assert.That(doc.RootElement.GetProperty("matched").GetBoolean(), Is.True);
            }

            var (waitTimeoutCode, _, waitTimeoutErr) = await RunCliAsync(
                "--url",
                world.Server.Endpoint.ToString(),
                "--token",
                world.Server.Token,
                "wait",
                "settings.name",
                "--value",
                "never-set",
                "--timeout",
                "30"
            );
            Assert.That(waitTimeoutCode, Is.EqualTo(1));
            Assert.That(waitTimeoutErr, Does.Contain("\"matched\":false"));

            var (cancelCode, cancelOut, _) = await RunCliAsync(
                "--url",
                world.Server.Endpoint.ToString(),
                "--token",
                world.Server.Token,
                "cancel",
                "cmd-nonexistent"
            );
            Assert.That(cancelCode, Is.EqualTo(0));
            using (var doc = JsonDocument.Parse(cancelOut))
            {
                Assert.That(doc.RootElement.GetProperty("cancelled").GetBoolean(), Is.False);
            }
        }

        [Test]
        public async Task Cli_ConnectionPrecedence_AndEmptyEnvFallback_Work()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "sr-prec-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var connFileA = Path.Combine(tempDir, "a.json");
            var connFileB = Path.Combine(tempDir, "b.json");
            try
            {
                using var worldA = new SandboxWorld(connectionFilePath: connFileA);
                using var worldB = new SandboxWorld(connectionFilePath: connFileB);
                worldB.Host.RegisterButton("only.in.b", () => { });

                // 1. --connection-file overrides UNITYKITS_DEBUG_URL / UNITYKITS_DEBUG_TOKEN
                Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_URL", worldA.Server.Endpoint.ToString());
                Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_TOKEN", worldA.Server.Token);
                var viaConnFile = await RunCliAsync("--connection-file", connFileB, "node", "only.in.b");
                Assert.That(viaConnFile.ExitCode, Is.EqualTo(0), viaConnFile.Stderr);

                // 2. --url / --token override --connection-file and env vars
                Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_CONNECTION_FILE", connFileA);
                var viaExplicit = await RunCliAsync(
                    "--url",
                    worldB.Server.Endpoint.ToString(),
                    "--token",
                    worldB.Server.Token,
                    "--connection-file",
                    connFileA,
                    "node",
                    "only.in.b"
                );
                Assert.That(viaExplicit.ExitCode, Is.EqualTo(0), viaExplicit.Stderr);

                // 3. Empty/whitespace env URL/token falls back to UNITYKITS_DEBUG_CONNECTION_FILE
                Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_URL", "");
                Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_TOKEN", "   ");
                Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_CONNECTION_FILE", connFileB);
                var viaFallback = await RunCliAsync("node", "only.in.b");
                Assert.That(viaFallback.ExitCode, Is.EqualTo(0), viaFallback.Stderr);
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
        public async Task Cli_AdditionalUsageErrors_AndNoWaitWithRealCancel_Work()
        {
            Assert.That((await RunCliAsync("--url")).ExitCode, Is.EqualTo(2));
            Assert.That((await RunCliAsync("--token")).ExitCode, Is.EqualTo(2));
            Assert.That((await RunCliAsync("--connection-file")).ExitCode, Is.EqualTo(2));
            Assert.That((await RunCliAsync("--unknown-opt", "status")).ExitCode, Is.EqualTo(2));
            Assert.That((await RunCliAsync()).ExitCode, Is.EqualTo(2));
            Assert.That((await RunCliAsync("wait", "n", "--timeout", "-1")).ExitCode, Is.EqualTo(2));
            Assert.That((await RunCliAsync("wait", "n", "--enabled", "maybe")).ExitCode, Is.EqualTo(2));
            Assert.That((await RunCliAsync("send", "n", "act", "--arg", "noequals")).ExitCode, Is.EqualTo(2));

            // --no-wait + real command cancel while Host.ProcessPending is paused
            using var host = new SignalHost();
            var executed = 0;
            host.RegisterButton("btn.real", () => executed++);
            using var server = DebugHttpServer.Create(host).Build().Start();
            using var pumpCts = new CancellationTokenSource();
            var pumpTask = Task.Run(() =>
            {
                while (!pumpCts.IsCancellationRequested)
                {
                    server.ProcessPendingRequests(16);
                    Thread.Sleep(2);
                }
            });

            try
            {
                var (invokeCode, invokeOut, invokeErr) = await RunCliAsync(
                    "--url",
                    server.Endpoint.ToString(),
                    "--token",
                    server.Token,
                    "--no-wait",
                    "invoke",
                    "btn.real"
                );
                Assert.That(invokeCode, Is.EqualTo(0), invokeErr);
                var invokeDto = JsonSerializer.Deserialize<SignalCommandResponseDto>(invokeOut, DebugHttpJson.Options)!;
                Assert.That(invokeDto.Status, Is.EqualTo("Pending"));

                var (cancelCode, cancelOut, cancelErr) = await RunCliAsync(
                    "--url",
                    server.Endpoint.ToString(),
                    "--token",
                    server.Token,
                    "cancel",
                    invokeDto.CommandId
                );
                Assert.That(cancelCode, Is.EqualTo(0), cancelErr);
                using (var doc = JsonDocument.Parse(cancelOut))
                {
                    Assert.That(doc.RootElement.GetProperty("cancelled").GetBoolean(), Is.True);
                }

                host.ProcessPending();
                Assert.That(executed, Is.EqualTo(0));
                Assert.That(host.TryGetCommand(invokeDto.CommandId, out var finalResult), Is.True);
                Assert.That(finalResult!.Status, Is.EqualTo(SignalStatus.Cancelled));
            }
            finally
            {
                pumpCts.Cancel();
                await pumpTask;
            }
        }

        [Test]
        public async Task DebugHttpServer_ErrorCodesValidationAndNonLoopbackRejection()
        {
            using var dummyHost = new SignalHost();
            Assert.That(
                (Action)(() => DebugHttpServer.Create(dummyHost).WithBindAddress("http://0.0.0.0:8080/").Build()),
                Throws.TypeOf<ArgumentException>()
            );
            Assert.That(
                (Action)(() => DebugHttpServer.Create(dummyHost).WithBindAddress("https://127.0.0.1:8080/").Build()),
                Throws.TypeOf<ArgumentException>()
            );
            Assert.That(
                (Action)(() => DebugHttpServer.Create(dummyHost).WithBindAddress("not-a-uri").Build()),
                Throws.TypeOf<ArgumentException>()
            );

            using var world = new SandboxWorld(withRecordingAndReplay: false);
            using var rawHttp = new HttpClient { BaseAddress = world.Server.Endpoint };

            // Invalid Bearer token -> 401
            using (var badAuthReq = new HttpRequestMessage(HttpMethod.Get, DebugHttpRoutes.Health))
            {
                badAuthReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-token");
                using var badAuthResp = await rawHttp.SendAsync(badAuthReq);
                Assert.That(badAuthResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            }

            using var client = new DebugHttpClient(world.Server.Endpoint, world.Server.Token);

            // 400 InvalidQuery (kind / enabledOnly)
            var badKind = await client.GetNodesAsync(kind: "NoSuchKind");
            Assert.That(badKind.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(badKind.Body, Does.Contain("InvalidQuery"));

            var badEnabled = await client.SendAsync(
                HttpMethod.Get,
                DebugHttpRoutes.SignalNodes + "?enabledOnly=notabool"
            );
            Assert.That(badEnabled.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(badEnabled.Body, Does.Contain("InvalidQuery"));

            // 400 InvalidWait (timeoutMs < 0) & InvalidJson
            var badWait = await client.WaitForNodeAsync(
                new SignalWaitRequestDto { NodeId = "menu.start", TimeoutMs = -1 }
            );
            Assert.That(badWait.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(badWait.Body, Does.Contain("InvalidWait"));

            var badJson = await client.SendAsync(HttpMethod.Post, DebugHttpRoutes.SignalCommands, "{invalid");
            Assert.That(badJson.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(badJson.Body, Does.Contain("InvalidJson"));

            // 404 NotFound / NodeNotFound / CommandNotFound
            var unknownRoute = await client.SendAsync(HttpMethod.Get, "/unknown/route");
            Assert.That(unknownRoute.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            var missingNode = await client.GetNodeAsync("no.such.node");
            Assert.That(missingNode.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(missingNode.Body, Does.Contain("NodeNotFound"));

            var missingCmd = await client.GetCommandAsync("cmd-missing");
            Assert.That(missingCmd.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(missingCmd.Body, Does.Contain("CommandNotFound"));

            // 409 NotRecording / RecordingAlreadyActive
            var stopBeforeStart = await client.StopRecordingAsync();
            Assert.That(stopBeforeStart.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(stopBeforeStart.Body, Does.Contain("NotRecording"));

            // 501 ReplayNotConfigured
            var replayNotConfigured = await client.ReplayAsync("any");
            Assert.That(replayNotConfigured.StatusCode, Is.EqualTo(HttpStatusCode.NotImplemented));
            Assert.That(replayNotConfigured.Body, Does.Contain("ReplayNotConfigured"));
        }

        [Test]
        public async Task DebugHttpServer_RecordingConflict_QueueFull503_AndNoWait202()
        {
            using var host = SignalHost.Create().WithMaxQueueSize(1).Build();
            host.RegisterButton("btn.q", () => { });
            using var server = DebugHttpServer.Create(host).Build().Start();
            using var pumpCts = new CancellationTokenSource();
            var pumpTask = Task.Run(() =>
            {
                while (!pumpCts.IsCancellationRequested)
                {
                    server.ProcessPendingRequests(16);
                    Thread.Sleep(2);
                }
            });

            try
            {
                using var client = new DebugHttpClient(server.Endpoint, server.Token);

                // RecordingAlreadyActive (409)
                var start1 = await client.StartRecordingAsync("r1");
                Assert.That(start1.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var start2 = await client.StartRecordingAsync("r2");
                Assert.That(start2.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(start2.Body, Does.Contain("RecordingAlreadyActive"));

                // 202 Accepted when WaitForCompletion=false and queued
                var noWaitQueued = await client.SendCommandAsync(
                    new SignalCommandRequestDto
                    {
                        NodeId = "btn.q",
                        Action = SignalActions.Invoke,
                        WaitForCompletion = false,
                    }
                );
                Assert.That(noWaitQueued.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));

                // 503 ServiceUnavailable when QueueFull with WaitForCompletion=false
                var queueFullNoWait = await client.SendCommandAsync(
                    new SignalCommandRequestDto
                    {
                        NodeId = "btn.q",
                        Action = SignalActions.Invoke,
                        WaitForCompletion = false,
                    }
                );
                Assert.That(queueFullNoWait.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                Assert.That(queueFullNoWait.Body, Does.Contain("QueueFull"));

                // 503 ServiceUnavailable when QueueFull with WaitForCompletion=true as well
                var queueFullWait = await client.SendCommandAsync(
                    new SignalCommandRequestDto
                    {
                        NodeId = "btn.q",
                        Action = SignalActions.Invoke,
                        WaitForCompletion = true,
                    }
                );
                Assert.That(queueFullWait.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
                Assert.That(queueFullWait.Body, Does.Contain("QueueFull"));
            }
            finally
            {
                pumpCts.Cancel();
                await pumpTask;
            }
        }

        private sealed class AsyncButtonNode : ISignalNode
        {
            internal AsyncButtonNode(string id) => Id = id;

            public string Id { get; }

            public SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(Id, SignalNodeKind.Button, true, new[] { SignalActions.Invoke });

            public async ValueTask<SignalResult> ExecuteAsync(
                SignalCommand command,
                CancellationToken cancellationToken
            )
            {
                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
                return SignalResult.Succeeded();
            }
        }

        [Test]
        public async Task DebugHttpServer_HandleReplay_CompletesAsynchronously()
        {
            var store = new InMemorySignalRecordingStore();
            static SignalHost CreateAsyncHost(ISignalRecordingStore? s)
            {
                var h = SignalHost.Create().WithRecordingStore(s).WithImmediateExecution().Build();
                h.RegisterNode(new AsyncButtonNode("async.btn"));
                return h;
            }

            using var host = CreateAsyncHost(store);
            host.StartRecording("async-rec");
            await host.InvokeAsync("async.btn");
            host.StopRecording();

            using var server = DebugHttpServer
                .Create(host)
                .WithReplayHostFactory(() => CreateAsyncHost(null))
                .Build()
                .Start();
            using var pumpCts = new CancellationTokenSource();
            var pumpTask = Task.Run(() =>
            {
                while (!pumpCts.IsCancellationRequested)
                {
                    server.ProcessPendingRequests(16);
                    host.ProcessPending(16);
                    Thread.Sleep(2);
                }
            });

            try
            {
                using var client = new DebugHttpClient(server.Endpoint, server.Token);
                var resp = await client.ReplayAsync("async-rec");
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(resp.Body, Does.Contain("\"status\":\"Matched\""));
            }
            finally
            {
                pumpCts.Cancel();
                await pumpTask;
            }
        }

        private sealed class RecordingHttpMessageHandler : HttpMessageHandler
        {
            internal List<Uri> RequestedUris { get; } = new List<Uri>();
            internal bool Disposed { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken
            )
            {
                RequestedUris.Add(request.RequestUri!);
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                };
                return Task.FromResult(resp);
            }

            protected override void Dispose(bool disposing)
            {
                Disposed = true;
                base.Dispose(disposing);
            }
        }

        [Test]
        public async Task DebugHttpClient_DoesNotPolluteHeaders_ValidatesBaseAddress_RespectsOwnership_AndEscapesUrls()
        {
            using var noBaseClient = new HttpClient();
            Assert.That(
                (Action)(() => _ = new DebugHttpClient(noBaseClient, "tok")),
                Throws.TypeOf<ArgumentException>()
            );

            using var handler = new RecordingHttpMessageHandler();
            using var externalHttp = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:5000/") };

            using (var client = new DebugHttpClient(externalHttp, "secret-token", ownsHttpClient: false))
            {
                await client.GetStatusAsync();
                await client.GetNodeAsync("a/b c");
                await client.GetNodesAsync(kind: "Button", prefix: "a&b=1", enabledOnly: true);
                await client.GetCommandAsync("cmd/1");
                await client.CancelCommandAsync("cmd/1");
            }

            // External HttpClient DefaultRequestHeaders must not be polluted
            Assert.That(externalHttp.DefaultRequestHeaders.Authorization, Is.Null);
            // External HttpClient must not be disposed when ownsHttpClient: false
            Assert.That(handler.Disposed, Is.False);
            using var pingResp = await externalHttp.GetAsync("ping");
            Assert.That(pingResp.IsSuccessStatusCode, Is.True);

            Assert.That(handler.RequestedUris[1].AbsoluteUri, Does.Contain("/nodes/a%2Fb%20c"));
            Assert.That(handler.RequestedUris[2].Query, Does.Contain("prefix=a%26b%3D1"));
            Assert.That(handler.RequestedUris[2].Query, Does.Contain("enabledOnly=true"));
            Assert.That(handler.RequestedUris[3].AbsoluteUri, Does.Contain("/commands/cmd%2F1"));
            Assert.That(handler.RequestedUris[4].AbsoluteUri, Does.Contain("/commands/cmd%2F1/cancel"));
        }

        [Test]
        public void DebugConnectionFile_HandlesMissingCorruptOverwriteAndIsProcessAlive()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "sr-conn-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var path = Path.Combine(tempDir, "conn.json");
            try
            {
                Assert.That(DebugConnectionFile.TryRead(path, out var missingInfo), Is.False);
                Assert.That(missingInfo, Is.Null);

                File.WriteAllText(path, "{corrupt json");
                Assert.That(DebugConnectionFile.TryRead(path, out var corruptInfo), Is.False);
                Assert.That(corruptInfo, Is.Null);

                DebugConnectionFile.Write(
                    path,
                    new DebugConnectionInfo
                    {
                        ProcessId = 1,
                        Url = "http://127.0.0.1:1001/",
                        Port = 1001,
                        Token = "t1",
                    }
                );
                DebugConnectionFile.Write(
                    path,
                    new DebugConnectionInfo
                    {
                        ProcessId = 2,
                        Url = "http://127.0.0.1:1002/",
                        Port = 1002,
                        Token = "t2",
                    }
                );

                var readBack = DebugConnectionFile.Read(path);
                Assert.That(readBack.Port, Is.EqualTo(1002));
                Assert.That(readBack.Token, Is.EqualTo("t2"));

                Assert.That(DebugConnectionFile.IsProcessAlive(Environment.ProcessId), Is.True);
                Assert.That(DebugConnectionFile.IsProcessAlive(0), Is.False);
                Assert.That(DebugConnectionFile.IsProcessAlive(-1), Is.False);
                Assert.That(DebugConnectionFile.IsProcessAlive(999999999), Is.False);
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
        public async Task DebugHttpServer_MaxQueuedRequestsExceeded_Returns503QueueFull()
        {
            using var host = new SignalHost();
            using var server = DebugHttpServer.Create(host).WithMaxQueuedRequests(1).Build().Start();
            using var client = new DebugHttpClient(server.Endpoint, server.Token);

            // First request sits in the server queue because ProcessPendingRequests is not called yet.
            var firstTask = client.GetStatusAsync();
            await Task.Delay(50);

            // Second request exceeds MaxQueuedRequests(1) and is rejected immediately with 503 QueueFull.
            var secondResp = await client.GetStatusAsync();
            Assert.That(secondResp.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            Assert.That(secondResp.Body, Does.Contain("QueueFull"));

            server.ProcessPendingRequests(1);
            var firstResp = await firstTask;
            Assert.That(firstResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        [Test]
        public async Task DebugHttpServer_RequestTimeoutExceeded_Returns504RequestTimeout()
        {
            using var host = new SignalHost();
            using var server = DebugHttpServer
                .Create(host)
                .WithRequestTimeout(TimeSpan.FromMilliseconds(100))
                .Build()
                .Start();
            using var client = new DebugHttpClient(server.Endpoint, server.Token);

            // Never call ProcessPendingRequests so the request times out waiting for the host.
            var resp = await client.GetStatusAsync();
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
            Assert.That(resp.Body, Does.Contain("RequestTimeout"));
        }

        [Test]
        public async Task DebugHttpServer_DisposeWithPendingRequest_Returns503ServerShuttingDown()
        {
            using var host = new SignalHost();
            using var server = DebugHttpServer.Create(host).Build().Start();
            using var client = new DebugHttpClient(server.Endpoint, server.Token);

            var pendingTask = client.GetStatusAsync();
            await Task.Delay(50);

            server.Dispose();

            var resp = await pendingTask;
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            Assert.That(resp.Body, Does.Contain("ServerShuttingDown"));
        }

        private sealed class NonSeekableStream : Stream
        {
            private readonly MemoryStream _inner;

            internal NonSeekableStream(byte[] data) => _inner = new MemoryStream(data, writable: false);

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush() { }

            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

            public override ValueTask<int> ReadAsync(
                Memory<byte> buffer,
                CancellationToken cancellationToken = default
            ) => _inner.ReadAsync(buffer, cancellationToken);

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }

        [Test]
        public async Task DebugHttpServer_ChunkedOversizedBody_Returns413PayloadTooLarge()
        {
            using var world = new SandboxWorld(maxBodyBytes: 64);
            using var client = new HttpClient { BaseAddress = world.Server.Endpoint };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", world.Server.Token);

            var payload = Encoding.UTF8.GetBytes(new string('a', 200));
            using var stream = new NonSeekableStream(payload);
            using var req = new HttpRequestMessage(HttpMethod.Post, DebugHttpRoutes.SignalCommands)
            {
                Content = new StreamContent(stream),
            };
            req.Headers.TransferEncodingChunked = true;
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            Assert.That(req.Content.Headers.ContentLength, Is.Null);

            using var resp = await client.SendAsync(req);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
            var body = await resp.Content.ReadAsStringAsync();
            Assert.That(body, Does.Contain("PayloadTooLarge"));
        }

        [Test]
        public async Task DebugHttpServer_ResponseIncludesSecurityHeaders()
        {
            using var world = new SandboxWorld();
            using var client = new HttpClient { BaseAddress = world.Server.Endpoint };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", world.Server.Token);

            using var resp = await client.GetAsync(DebugHttpRoutes.Health);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(resp.Headers.CacheControl?.NoStore, Is.True);
            Assert.That(resp.Headers.TryGetValues("X-Content-Type-Options", out var nosniffValues), Is.True);
            Assert.That(nosniffValues, Does.Contain("nosniff"));
        }

        [Test]
        public void DebugConnectionFile_InvalidProtocolVersion_ThrowsInvalidDataException_AndUnixModeIs0600()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "sr-proto-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var invalidPath = Path.Combine(tempDir, "invalid-proto.json");
            var validPath = Path.Combine(tempDir, "valid-mode.json");
            try
            {
                File.WriteAllText(
                    invalidPath,
                    "{\"protocolVersion\":99,\"processId\":1,\"url\":\"http://127.0.0.1:1001/\",\"port\":1001,\"token\":\"tok\"}"
                );
                Assert.That(
                    (Action)(() => DebugConnectionFile.Read(invalidPath)),
                    Throws.TypeOf<InvalidDataException>()
                );
                Assert.That(DebugConnectionFile.TryRead(invalidPath, out var info), Is.False);
                Assert.That(info, Is.Null);

                DebugConnectionFile.Write(
                    validPath,
                    new DebugConnectionInfo
                    {
                        ProcessId = Environment.ProcessId,
                        Url = "http://127.0.0.1:1002/",
                        Port = 1002,
                        Token = "secret-token",
                    }
                );

                if (!OperatingSystem.IsWindows())
                {
                    var mode = File.GetUnixFileMode(validPath);
                    Assert.That(mode, Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
                }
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
        public async Task Cli_RejectsNonLoopbackUrlInConnectionFile_WithExitCode1()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "sr-nonloop-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var connFile = Path.Combine(tempDir, "nonloopback.json");
            try
            {
                DebugConnectionFile.Write(
                    connFile,
                    new DebugConnectionInfo
                    {
                        ProcessId = Environment.ProcessId,
                        Url = "https://example.com/",
                        Port = 443,
                        Token = "tok",
                        StartedAtUtc = DateTimeOffset.UtcNow,
                    }
                );

                var (exitCode, _, stderr) = await RunCliAsync("--connection-file", connFile, "status");
                Assert.That(exitCode, Is.EqualTo(1));
                Assert.That(stderr, Does.Contain("non-loopback"));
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
        public async Task Cli_ConnectsUsingEnvironmentVariablesOnly()
        {
            using var world = new SandboxWorld();
            Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_URL", world.Server.Endpoint.ToString());
            Environment.SetEnvironmentVariable("UNITYKITS_DEBUG_TOKEN", world.Server.Token);

            var (exitCode, stdout, stderr) = await RunCliAsync("status");
            Assert.That(exitCode, Is.EqualTo(0), stderr);
            Assert.That(stdout, Does.Contain("\"nodeCount\":3"));
        }

        [Test]
        public async Task Cli_SubcommandMissingOptionValue_ReturnsExitCode2WithMissingValueMessage()
        {
            var cases = new[]
            {
                new[] { "nodes", "--kind" },
                new[] { "nodes", "--prefix" },
                new[] { "send", "n1", "act", "--arg" },
                new[] { "wait", "node1", "--value" },
                new[] { "wait", "node1", "--enabled" },
                new[] { "wait", "node1", "--timeout" },
                new[] { "record", "start", "--id" },
                new[] { "replay", "--id" },
            };

            foreach (var args in cases)
            {
                var (exitCode, _, stderr) = await RunCliAsync(args);
                Assert.That(exitCode, Is.EqualTo(2), $"Expected exit code 2 for: {string.Join(" ", args)}");
                Assert.That(
                    stderr,
                    Does.Contain("Missing value for option"),
                    $"Expected missing value error for: {string.Join(" ", args)}"
                );
            }
        }

        [Test]
        public async Task Cli_DebugSubcommand_ErrorCases_ReturnExpectedExitCodes()
        {
            // Usage errors -> exit code 2
            var noSub = await RunCliAsync("debug");
            Assert.That(noSub.ExitCode, Is.EqualTo(2));

            var unknownSub = await RunCliAsync("debug", "unknown");
            Assert.That(unknownSub.ExitCode, Is.EqualTo(2));

            var missingSetArgs = await RunCliAsync("debug", "set", "only.id");
            Assert.That(missingSetArgs.ExitCode, Is.EqualTo(2));

            var missingSectionArg = await RunCliAsync("debug", "section");
            Assert.That(missingSectionArg.ExitCode, Is.EqualTo(2));

            var missingSnapshotOptionValue = await RunCliAsync("debug", "snapshot", "--section");
            Assert.That(missingSnapshotOptionValue.ExitCode, Is.EqualTo(2));

            // HTTP 404 against live DebugHub server -> exit code 1
            var hub = new DebugHub();
            using var server = DebugHttpServer.Create(hub).WithAutoDispatch().Build().Start();

            var missingSection = await RunCliAsync(
                "--url",
                server.Endpoint.ToString(),
                "--token",
                server.Token,
                "debug",
                "section",
                "does-not-exist"
            );
            Assert.That(missingSection.ExitCode, Is.EqualTo(1));
            Assert.That(missingSection.Stderr, Does.Contain("SectionNotFound"));

            var missingControl = await RunCliAsync(
                "--url",
                server.Endpoint.ToString(),
                "--token",
                server.Token,
                "debug",
                "invoke",
                "does-not-exist"
            );
            Assert.That(missingControl.ExitCode, Is.EqualTo(1));
            Assert.That(missingControl.Stderr, Does.Contain("notFound").IgnoreCase);
        }
    }
}
