using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Http.Tests.StandIns;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Http.Tests;

public sealed class DebugHttpInProcessTests
{
    private const string TestToken = "in-process-secret-token";

    private static (
        SignalHost Host,
        InProcessDebugHttpHandler Handler,
        HttpClient HttpClient,
        DebugHttpClient Client
    ) CreateContext(bool immediateExecution = true, ISignalRecordingStore? recordingStore = null)
    {
        var builder = SignalHost.Create().WithImmediateExecution(immediateExecution);
        if (recordingStore is not null)
        {
            builder.WithRecordingStore(recordingStore);
        }

        var host = builder.Build();
        var handler = new InProcessDebugHttpHandler(host, TestToken);
        var httpClient = handler.CreateHttpClient(disposeHandler: false);
        var client = new DebugHttpClient(httpClient, TestToken, ownsHttpClient: false);
        return (host, handler, httpClient, client);
    }

    [Test]
    public async Task HealthAndSnapshot_WithAndWithoutSectionFilter_WorkDeterministically()
    {
        var (host, handler, httpClient, client) = CreateContext();
        using var _ = host;
        using var __ = handler;
        using var ___ = httpClient;
        using var ____ = client;

        using var reg = host.Scope()
            .AddSection("time", () => new { scale = 1.5 })
            .AddSection("audio", () => new { muted = false })
            .AddButton("time.step", () => { })
            .Build();

        var healthResp = await client.GetHealthAsync();
        Assert.That(healthResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var health = healthResp.Deserialize<DebugHealthResponse>();
        Assert.That(health, Is.Not.Null);
        Assert.That(health!.Status, Is.EqualTo("ok"));
        Assert.That(health.ProtocolVersion, Is.EqualTo(DebugConnectionFile.CurrentProtocolVersion));
        Assert.That(health.SectionCount, Is.EqualTo(2));
        Assert.That(health.NodeCount, Is.EqualTo(1));

        var fullSnapResp = await client.GetSnapshotAsync();
        Assert.That(fullSnapResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var fullSnap = fullSnapResp.Deserialize<DebugSnapshotResponse>();
        Assert.That(fullSnap, Is.Not.Null);
        Assert.That(fullSnap!.Sections, Has.Count.EqualTo(2));
        Assert.That(fullSnap.Nodes, Has.Count.EqualTo(1));

        var filteredSnapResp = await client.GetSnapshotAsync(section: "audio");
        Assert.That(filteredSnapResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var filteredSnap = filteredSnapResp.Deserialize<DebugSnapshotResponse>();
        Assert.That(filteredSnap, Is.Not.Null);
        Assert.That(filteredSnap!.Sections, Has.Count.EqualTo(1));
        Assert.That(filteredSnap.Sections[0].Name, Is.EqualTo("audio"));

        var missingSnapResp = await client.GetSnapshotAsync(section: "does-not-exist");
        Assert.That(missingSnapResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        var missingErr = missingSnapResp.Deserialize<DebugHttpErrorResponse>();
        Assert.That(missingErr?.Code, Is.EqualTo("SectionNotFound"));
    }

    [Test]
    public async Task SectionsAndNodes_ListFilterAndGetById_ReturnExpectedResultsAnd404()
    {
        var (host, handler, httpClient, client) = CreateContext();
        using var _ = host;
        using var __ = handler;
        using var ___ = httpClient;
        using var ____ = client;

        var paused = false;
        var scale = 1.0;
        using var reg = host.Scope()
            .AddSection("time", () => new { paused, scale })
            .AddSection("ui", () => new { open = true })
            .AddButton("time.step", () => { }, isEnabled: () => true)
            .AddToggle("time.paused", () => paused, v => paused = v, isEnabled: () => false)
            .AddSlider("ui.opacity", 0, 1, () => scale, v => scale = v, isEnabled: () => true)
            .Build();

        // /v1/sections
        var sectionsResp = await client.GetSectionsAsync();
        Assert.That(sectionsResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var sections = sectionsResp.Deserialize<DebugSectionsResponse>();
        Assert.That(sections?.Sections, Has.Count.EqualTo(2));

        // /v1/sections/{name}
        var sectionResp = await client.GetSectionAsync("time");
        Assert.That(sectionResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var section = sectionResp.Deserialize<DebugSectionDto>();
        Assert.That(section?.Name, Is.EqualTo("time"));

        var missingSection = await client.GetSectionAsync("missing");
        Assert.That(missingSection.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        // /v1/nodes with kind, prefix, enabledOnly filters
        var buttonNodes = (await client.GetNodesAsync(kind: SignalNodeKind.Button)).Deserialize<DebugNodesResponse>();
        Assert.That(buttonNodes?.Nodes, Has.Count.EqualTo(1));
        Assert.That(buttonNodes!.Nodes[0].Id, Is.EqualTo("time.step"));

        var timePrefixNodes = (await client.GetNodesAsync(prefix: "time.")).Deserialize<DebugNodesResponse>();
        Assert.That(timePrefixNodes?.Nodes, Has.Count.EqualTo(2));

        var enabledTimeNodes = (
            await client.GetNodesAsync(prefix: "time.", enabledOnly: true)
        ).Deserialize<DebugNodesResponse>();
        Assert.That(enabledTimeNodes?.Nodes, Has.Count.EqualTo(1));
        Assert.That(enabledTimeNodes!.Nodes[0].Id, Is.EqualTo("time.step"));

        // /v1/nodes/{id}
        var nodeResp = await client.GetNodeAsync("ui.opacity");
        Assert.That(nodeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var node = nodeResp.Deserialize<DebugNodeDto>();
        Assert.That(node?.Id, Is.EqualTo("ui.opacity"));
        Assert.That(node?.Kind, Is.EqualTo(SignalNodeKind.Slider));

        var missingNode = await client.GetNodeAsync("missing.node");
        Assert.That(missingNode.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Commands_InvokeToggleSliderInvalidJsonAndMissingNode_ReturnExpectedOutcomes()
    {
        var (host, handler, httpClient, client) = CreateContext();
        using var _ = host;
        using var __ = handler;
        using var ___ = httpClient;
        using var ____ = client;

        var invoked = 0;
        var paused = false;
        var scale = 1.0;

        using var reg = host.Scope()
            .AddButton("time.step", () => invoked++)
            .AddToggle("time.paused", () => paused, v => paused = v)
            .AddSlider("time.scale", 0, 4, () => scale, v => scale = v, step: 0.5)
            .Build();

        // Button invoke
        var invokeResp = await client.SendCommandAsync("time.step", "invoke");
        Assert.That(invokeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(invokeResp.Deserialize<DebugCommandResponse>()?.IsSuccess, Is.True);
        Assert.That(invoked, Is.EqualTo(1));

        // Toggle set-value
        var toggleResp = await client.SendCommandAsync(
            "time.paused",
            "set-value",
            new Dictionary<string, SignalValue> { ["value"] = SignalValue.FromBool(true) }
        );
        Assert.That(toggleResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(toggleResp.Deserialize<DebugCommandResponse>()?.IsSuccess, Is.True);
        Assert.That(paused, Is.True);

        // Slider set-value
        var sliderResp = await client.SendCommandAsync(
            "time.scale",
            "set-value",
            new Dictionary<string, SignalValue> { ["value"] = SignalValue.FromNumber(2.5) }
        );
        Assert.That(sliderResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(sliderResp.Deserialize<DebugCommandResponse>()?.IsSuccess, Is.True);
        Assert.That(scale, Is.EqualTo(2.5));

        // Malformed JSON -> 400 InvalidJson
        var badJsonResp = await client.SendAsync(HttpMethod.Post, "/v1/commands", "{not valid json");
        Assert.That(badJsonResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(badJsonResp.Deserialize<DebugHttpErrorResponse>()?.Code, Is.EqualTo("InvalidJson"));

        // Missing node -> Rejected(NodeNotFound) on /v1/commands, 404 on /v1/nodes/{id}
        var missingCmdResp = await client.SendCommandAsync("no.such.node", "invoke");
        Assert.That(missingCmdResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var missingCmd = missingCmdResp.Deserialize<DebugCommandResponse>();
        Assert.That(missingCmd?.Status, Is.EqualTo(SignalCommandStatus.Rejected));
        Assert.That(missingCmd?.ErrorCode, Is.EqualTo("NodeNotFound"));

        var missingNodeResp = await client.GetNodeAsync("no.such.node");
        Assert.That(missingNodeResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Commands_CancelQueuedCommand_CancelsBeforeExecution()
    {
        var (host, handler, httpClient, client) = CreateContext(immediateExecution: false);
        using var _ = host;
        using var __ = handler;
        using var ___ = httpClient;
        using var ____ = client;

        var invoked = 0;
        using var reg = host.RegisterButton("btn.deferred", () => invoked++);

        var enqueueResp = await client.SendCommandAsync("btn.deferred", "invoke", wait: false);
        Assert.That(enqueueResp.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var queued = enqueueResp.Deserialize<DebugCommandResponse>();
        Assert.That(queued, Is.Not.Null);
        Assert.That(queued!.CommandId, Is.Not.Empty);

        var cancelResp = await client.CancelCommandAsync(queued.CommandId);
        Assert.That(cancelResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var cancelBody = cancelResp.Deserialize<DebugCancelCommandResponse>();
        Assert.That(cancelBody?.Cancelled, Is.True);

        var statusResp = await client.GetCommandAsync(queued.CommandId);
        Assert.That(statusResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(statusResp.Deserialize<DebugCommandResponse>()?.Status, Is.EqualTo(SignalCommandStatus.Cancelled));

        Assert.That(host.ProcessPending(), Is.EqualTo(0));
        Assert.That(invoked, Is.EqualTo(0));

        var missingCancel = await client.CancelCommandAsync("nonexistent-command-id");
        Assert.That(missingCancel.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Wait_ImmediateMatchAndCancellation_CompleteWithoutRealTimeDelay()
    {
        var (host, handler, httpClient, client) = CreateContext();
        using var _ = host;
        using var __ = handler;
        using var ___ = httpClient;
        using var ____ = client;

        var ready = true;
        using var reg = host.RegisterToggle("game.ready", () => ready, v => ready = v);

        // Immediate match
        var matchedResp = await client.WaitForNodeAsync(
            "game.ready",
            expectedValue: SignalValue.FromBool(true),
            timeoutMs: 5000
        );
        Assert.That(matchedResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var matched = matchedResp.Deserialize<DebugWaitResponse>();
        Assert.That(matched?.Matched, Is.True);
        Assert.That(matched?.Node?.Id, Is.EqualTo("game.ready"));

        // In-flight cancellation after entering DebugHttpRouter.HandleWaitAsync
        var routingEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.OnRouting = path =>
        {
            if (string.Equals(path, "/v1/wait", StringComparison.Ordinal))
            {
                routingEntered.TrySetResult();
            }
        };

        using var cts = new CancellationTokenSource();
        var waitTask = client.WaitForNodeAsync(
            "game.ready",
            expectedValue: SignalValue.FromBool(false),
            timeoutMs: 5000,
            cancellationToken: cts.Token
        );

        await routingEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cts.Cancel();

        Assert.ThrowsAsync<TaskCanceledException>(async () => await waitTask.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Test]
    public async Task RecordingsAndReplay_StartDuplicateConflictStopListAndReplay_WorkInProcess()
    {
        var store = new InMemorySignalRecordingStore();
        var (host, handler, httpClient, client) = CreateContext(recordingStore: store);
        using var _ = host;
        using var __ = handler;
        using var ___ = httpClient;
        using var ____ = client;

        var invoked = 0;
        using var reg = host.RegisterButton("game.step", () => invoked++);

        // Start recording
        var startResp = await client.StartRecordingAsync("rec-1");
        Assert.That(startResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var started = startResp.Deserialize<DebugRecordingStartResponse>();
        Assert.That(started?.RecordingId, Is.EqualTo("rec-1"));
        Assert.That(started?.IsRecording, Is.True);

        // Duplicate start -> 409 AlreadyRecording
        var dupResp = await client.StartRecordingAsync("rec-2");
        Assert.That(dupResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(dupResp.Deserialize<DebugHttpErrorResponse>()?.Code, Is.EqualTo("AlreadyRecording"));

        // Execute command during recording
        var invokeResp = await client.SendCommandAsync("game.step", "invoke");
        Assert.That(invokeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(invoked, Is.EqualTo(1));

        // Stop recording
        var stopResp = await client.StopRecordingAsync();
        Assert.That(stopResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var stopped = stopResp.Deserialize<DebugRecordingStopResponse>();
        Assert.That(stopped?.RecordingId, Is.EqualTo("rec-1"));
        Assert.That(stopped?.StepCount, Is.EqualTo(1));

        // List recordings
        var listResp = await client.GetRecordingsAsync();
        Assert.That(listResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var list = listResp.Deserialize<DebugRecordingsResponse>();
        Assert.That(list?.IsRecording, Is.False);
        Assert.That(list?.LastRecordingId, Is.EqualTo("rec-1"));
        Assert.That(list?.RecordingIds, Contains.Item("rec-1"));

        // Replay recording
        var replayResp = await client.ReplayAsync("rec-1");
        Assert.That(replayResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var replay = replayResp.Deserialize<DebugReplayResponse>();
        Assert.That(replay?.RecordingId, Is.EqualTo("rec-1"));
        Assert.That(replay?.IsSuccess, Is.True);
        Assert.That(replay?.ExecutedStepCount, Is.EqualTo(1));
        Assert.That(invoked, Is.EqualTo(2));
    }

    [Test]
    public async Task AuthFailureAndMethodNotAllowed_Return401And405WithHeaders()
    {
        using var host = SignalHost.Create().Build();
        using var handler = new InProcessDebugHttpHandler(host, TestToken);
        using var rawHttpClient = handler.CreateHttpClient(disposeHandler: false);

        // Missing Authorization header -> 401 + WWW-Authenticate: Bearer
        using var noAuthResp = await rawHttpClient.GetAsync("/v1/health");
        Assert.That(noAuthResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(noAuthResp.Headers.WwwAuthenticate.ToString(), Does.Contain("Bearer"));

        // Wrong Bearer token via DebugHttpClient -> 401
        using var wrongTokenClient = new DebugHttpClient(rawHttpClient, "wrong-token", ownsHttpClient: false);
        var wrongAuthResp = await wrongTokenClient.GetHealthAsync();
        Assert.That(wrongAuthResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(wrongAuthResp.Deserialize<DebugHttpErrorResponse>()?.Code, Is.EqualTo("Unauthorized"));

        // 405 Method Not Allowed + Allow header
        using var authorizedHttpClient = handler.CreateHttpClient(disposeHandler: false);
        authorizedHttpClient.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", TestToken);

        using var emptyContent = new StringContent(string.Empty);
        using var postHealth = await authorizedHttpClient.PostAsync("/v1/health", emptyContent);
        Assert.That(postHealth.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
        Assert.That(postHealth.Content.Headers.Allow, Contains.Item("GET"));

        using var getCommands = await authorizedHttpClient.GetAsync("/v1/commands");
        Assert.That(getCommands.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed));
        Assert.That(getCommands.Content.Headers.Allow, Contains.Item("POST"));
    }

    [Test]
    public async Task DebugHttpClient_ValidationOwnsHttpClientAndPostDispose_BehaveCorrectly()
    {
        using var host = SignalHost.Create().Build();
        using var handler = new InProcessDebugHttpHandler(host, TestToken);
        using var sharedHttpClient = handler.CreateHttpClient(disposeHandler: false);

        // Constructor validation
        Assert.Throws<ArgumentNullException>(() => _ = new DebugHttpClient((Uri)null!, TestToken));
        Assert.Throws<ArgumentNullException>(() => _ = new DebugHttpClient((HttpClient)null!, TestToken));
        Assert.Throws<ArgumentException>(() => _ = new DebugHttpClient(sharedHttpClient, "   "));

        // Method argument validation
        using (var client = new DebugHttpClient(sharedHttpClient, TestToken, ownsHttpClient: false))
        {
            Assert.Throws<ArgumentException>(() => _ = client.GetSectionAsync(" "));
            Assert.Throws<ArgumentException>(() => _ = client.GetNodeAsync(""));
            Assert.Throws<ArgumentException>(() => _ = client.GetCommandAsync(" "));
            Assert.Throws<ArgumentException>(() => _ = client.CancelCommandAsync(""));
        }

        // ownsHttpClient: false leaves underlying HttpClient usable
        using var stillUsable = await sharedHttpClient.GetAsync("/v1/health");
        Assert.That(stillUsable.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));

        // ownsHttpClient: true disposes underlying HttpClient (and its owned handler)
        var ownedHandler = new InProcessDebugHttpHandler(host, TestToken);
        var ownedHttpClient = ownedHandler.CreateHttpClient(disposeHandler: true);
        var owningClient = new DebugHttpClient(ownedHttpClient, TestToken, ownsHttpClient: true);
        owningClient.Dispose();

        Assert.That(ownedHandler.IsDisposed, Is.True);
        Assert.ThrowsAsync<ObjectDisposedException>(() => owningClient.GetHealthAsync());
        Assert.ThrowsAsync<ObjectDisposedException>(() => ownedHttpClient.GetAsync("/v1/health"));
    }

    [Test]
    public void ValidateEndpoint_EnforcesLoopbackHttpAndExplicitRemoteHttps()
    {
        var ipv4 = DebugHttpClient.ValidateEndpoint(new Uri("http://127.0.0.1:8080/"), allowRemote: false);
        Assert.That(ipv4.AbsoluteUri, Is.EqualTo("http://127.0.0.1:8080/"));

        var localhostHttp = DebugHttpClient.ValidateEndpoint(new Uri("http://localhost:8080/"), allowRemote: false);
        Assert.That(localhostHttp.AbsoluteUri, Is.EqualTo("http://127.0.0.1:8080/"));

        var ipv6 = DebugHttpClient.ValidateEndpoint(new Uri("http://[::1]:8080/"), allowRemote: false);
        Assert.That(ipv6.AbsoluteUri, Is.EqualTo("http://[::1]:8080/"));

        var localHttps = DebugHttpClient.ValidateEndpoint(new Uri("https://127.0.0.1:8443/"), allowRemote: false);
        Assert.That(localHttps.AbsoluteUri, Is.EqualTo("https://127.0.0.1:8443/"));

        var remoteHttps = DebugHttpClient.ValidateEndpoint(
            new Uri("https://debug.example.com:8443/"),
            allowRemote: true
        );
        Assert.That(remoteHttps.AbsoluteUri, Is.EqualTo("https://debug.example.com:8443/"));

        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("http://debug.example.com:8080/"), allowRemote: false)
        );
        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("http://debug.example.com:8080/"), allowRemote: true)
        );
        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("https://debug.example.com:8443/"), allowRemote: false)
        );
        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("http://user:pass@127.0.0.1:8080/"), allowRemote: false)
        );
        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("http://127.0.0.1:8080/v1"), allowRemote: false)
        );
        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("http://127.0.0.1:8080/?a=1"), allowRemote: false)
        );
        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("http://127.0.0.1:8080/#frag"), allowRemote: false)
        );
        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("http://127.0.0.1:0/"), allowRemote: false)
        );
        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("http://0.0.0.0:8080/"), allowRemote: true)
        );
        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("https://0.0.0.0:8443/"), allowRemote: true)
        );
        Assert.Throws<ArgumentException>(() =>
            DebugHttpClient.ValidateEndpoint(new Uri("https://[::]:8443/"), allowRemote: true)
        );
    }

    [Test]
    public void SendAsync_RejectsAbsoluteUriBackslashAuthorityOverrideAndMutatedBaseAddress_WithZeroOutboundRequests()
    {
        using var host = SignalHost.Create().Build();
        using var handler = new InProcessDebugHttpHandler(host, TestToken);
        var routedCount = 0;
        handler.OnRouting = _ => Interlocked.Increment(ref routedCount);

        using var httpClient = handler.CreateHttpClient(disposeHandler: false);
        using var client = new DebugHttpClient(httpClient, TestToken, ownsHttpClient: false);

        string[] invalidPaths =
        {
            "https://evil.example/v1/health",
            "http://127.0.0.1:19999/v1/health",
            "//evil.example/v1/health",
            "/\\evil.example/v1/health",
            "/v1\\health",
            "v1/health",
        };

        foreach (var badPath in invalidPaths)
        {
            var ex = Assert.ThrowsAsync<ArgumentException>(() => client.SendAsync(HttpMethod.Get, badPath));
            Assert.That(ex!.Message, Does.Not.Contain(TestToken));
        }

        Assert.That(routedCount, Is.EqualTo(0));

        // Mutating injected HttpClient.BaseAddress after construction must also be rejected before sending.
        httpClient.BaseAddress = new Uri("http://127.0.0.1:19999/", UriKind.Absolute);
        var mutatedEx = Assert.ThrowsAsync<InvalidOperationException>(() => client.GetHealthAsync());
        Assert.That(mutatedEx!.Message, Does.Not.Contain(TestToken));
        Assert.That(routedCount, Is.EqualTo(0));
    }

    [Test]
    public async Task RedirectResponse_DoesNotAutoFollowOrLeakToken()
    {
        using var originListener = new HttpListener();
        using var targetListener = new HttpListener();

        var originPort = AllocateLoopbackPort();
        var targetPort = AllocateLoopbackPort();
        var originPrefix = $"http://127.0.0.1:{originPort}/";
        var targetPrefix = $"http://127.0.0.1:{targetPort}/";
        originListener.Prefixes.Add(originPrefix);
        targetListener.Prefixes.Add(targetPrefix);
        originListener.Start();
        targetListener.Start();

        var targetHits = 0;
        var originTask = Task.Run(async () =>
        {
            var ctx = await originListener.GetContextAsync().ConfigureAwait(false);
            ctx.Response.StatusCode = (int)HttpStatusCode.Found;
            ctx.Response.Headers["Location"] = $"{targetPrefix}steal";
            ctx.Response.Close();
        });

        var targetTask = Task.Run(async () =>
        {
            try
            {
                var ctx = await targetListener.GetContextAsync().ConfigureAwait(false);
                Interlocked.Increment(ref targetHits);
                ctx.Response.StatusCode = (int)HttpStatusCode.OK;
                ctx.Response.Close();
            }
            catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
        });

        try
        {
            using var client = new DebugHttpClient(new Uri(originPrefix, UriKind.Absolute), TestToken);
            var response = await client.GetHealthAsync();
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Found));
            await originTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(Volatile.Read(ref targetHits), Is.EqualTo(0));
        }
        finally
        {
            originListener.Stop();
            targetListener.Stop();
            await Task.WhenAny(targetTask, Task.Delay(TimeSpan.FromSeconds(1)));
        }
    }

    private static int AllocateLoopbackPort()
    {
        var tcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        try
        {
            return ((IPEndPoint)tcp.LocalEndpoint).Port;
        }
        finally
        {
            tcp.Stop();
        }
    }
}
