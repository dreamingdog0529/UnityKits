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

namespace UnityKits.SignalRouter.Http.Tests
{
    [TestFixture]
    public sealed class SignalHttpServerAndCliTests
    {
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
                int maxBodyBytes = SignalHttpServerBuilder.DefaultMaxRequestBodyBytes,
                string? connectionFilePath = null
            )
            {
                Store = new InMemorySignalRecordingStore();
                Host = CreateHost(withRecordingAndReplay ? Store : null, out var state);
                State = state;

                Server = SignalHttpServer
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

            internal SignalHttpServer Server { get; }

            internal sealed class WorldState
            {
                internal int InvokeCount { get; set; }
                internal int CloseCount { get; set; }
                internal string Name { get; set; } = "init";
                internal string? LastPing { get; set; }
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
                    () => localState.InvokeCount++,
                    "Start",
                    onClose: () => localState.CloseCount++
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
            var cli = new SignalRouterCli(stdout, stderr);
            var code = await cli.RunAsync(args);
            return (code, stdout.ToString().Trim(), stderr.ToString().Trim());
        }

        [Test]
        public async Task SecurityChecks_RejectMissingAuth_OriginHeader_AndOversizedBody()
        {
            using var world = new SandboxWorld(maxBodyBytes: 64);
            using var client = new HttpClient { BaseAddress = world.Server.Endpoint };

            using (var unauth = await client.GetAsync(SignalHttpRoutes.Nodes))
            {
                Assert.That(unauth.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            }

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", world.Server.Token);

            using (var originReq = new HttpRequestMessage(HttpMethod.Get, SignalHttpRoutes.Nodes))
            {
                originReq.Headers.Add("Origin", "http://evil.example");
                using var originResp = await client.SendAsync(originReq);
                Assert.That(originResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            using (var bigReq = new HttpRequestMessage(HttpMethod.Post, SignalHttpRoutes.Commands))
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
                var help = await RunCliAsync("--help");
                Assert.That(help.ExitCode, Is.EqualTo(0));
                Assert.That(help.Stdout, Does.Contain("Usage: signalrouter"));

                var version = await RunCliAsync("--version");
                Assert.That(version.ExitCode, Is.EqualTo(0));
                Assert.That(version.Stdout, Is.EqualTo("0.6.0"));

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
                        SignalHttpJson.Options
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

            var missing = await RunCliAsync(
                "--connection-file",
                "/tmp/nonexistent-signalrouter-" + Guid.NewGuid().ToString("N") + ".json",
                "nodes"
            );
            Assert.That(missing.ExitCode, Is.EqualTo(1));

            var stalePath = Path.Combine(Path.GetTempPath(), "sr-stale-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                SignalConnectionFile.Write(
                    stalePath,
                    new SignalConnectionInfo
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
                SignalConnectionFile.Delete(stalePath);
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
    }
}
