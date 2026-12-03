using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.SignalRouter.Hosting;
using UnityKits.SignalRouter.Replay;

namespace UnityKits.SignalRouter.Tck
{
    public static class HostRoundTripConformanceTests
    {
        public static TckReport Run()
        {
            var cases = new List<TckCaseResult> { RunCase("ConnectionFileIsWrittenAndRemovedOnDispose", ConnectionFileLifecycle), RunCase("HttpAuthenticationIsEnforced", HttpAuthentication), RunCase("RequestsAreProcessedOnlyOnTheHostTick", MainThreadQueueOrdering), RunCase("RecordAndReplayOverHttpMatches", RecordAndReplay) };
            return new TckReport(cases);
        }

        private static string? ConnectionFileLifecycle()
        {
            using (var fixture = new RunningHost())
            {
                var path = fixture._host.Connection.ConnectionFilePath;
                if (!File.Exists(path))
                    return "The connection file was not written.";
                var text = File.ReadAllText(path);
                if (!text.Contains("\"protocolVersion\":1"))
                    return "The connection file lacks the protocol version: " + text;
                if (!text.Contains("\"baseUrl\":\"http://127.0.0.1:"))
                    return "The connection file lacks the base URL: " + text;
                if (!text.Contains("\"token\":\"" + fixture._host.Connection.Token + "\""))
                    return "The connection file does not carry the session token.";
                if (!text.Contains("\"appName\":\"default\""))
                    return "The connection file lacks the application name: " + text;
                if (!text.Contains("\"pid\":"))
                    return "The connection file lacks the process id: " + text;
                fixture._host.Dispose();
                if (File.Exists(path))
                    return "The connection file was not removed on dispose.";
                return null;
            }
        }

        private static string? HttpAuthentication()
        {
            using (var fixture = new RunningHost())
            {
                var noToken = WaitWithoutTick(fixture.SendAsync("GET", "/v1/status", null, false, null, false));
                if (noToken.StatusCode != HttpStatusCode.Unauthorized)
                    return "A request without a token returned " + (int)noToken.StatusCode + ".";
                var wrongToken = WaitWithoutTick(fixture.SendAsync("GET", "/v1/status", null, true, "wrong-token", false));
                if (wrongToken.StatusCode != HttpStatusCode.Unauthorized)
                    return "A request with a wrong token returned " + (int)wrongToken.StatusCode + ".";
                var withOrigin = WaitWithoutTick(fixture.SendAsync("GET", "/v1/status", null, true, null, true));
                if (withOrigin.StatusCode != HttpStatusCode.Forbidden)
                    return "A request with an Origin header returned " + (int)withOrigin.StatusCode + ".";
                var accepted = fixture.Pump(fixture.SendAsync("GET", "/v1/status", null, true, null, false));
                if (accepted.StatusCode != HttpStatusCode.OK)
                    return "An authorized request returned " + (int)accepted.StatusCode + ".";
                var body = ReadBody(accepted);
                if (!body.Contains("\"appName\":\"default\""))
                    return "The status body lacks the application name: " + body;
                if (!body.Contains("\"recording\":false"))
                    return "The status body lacks the recording flag: " + body;
                return null;
            }
        }

        private static string? MainThreadQueueOrdering()
        {
            using (var fixture = new RunningHost())
            {
                var first = fixture.SendAsync("POST", "/v1/invocations", "{\"nodeId\":\"node\",\"capability\":\"invoke\"}", true, null, false);
                Thread.Sleep(300);
                if (first.IsCompleted)
                    return "A request completed before the host ticked; the receive path must not touch the kernel.";
                var second = fixture.SendAsync("POST", "/v1/invocations", "{\"nodeId\":\"node\",\"capability\":\"invoke\"}", true, null, false);
                Thread.Sleep(100);
                if (first.IsCompleted || second.IsCompleted)
                    return "A request completed before the host ticked; the receive path must not touch the kernel.";
                var firstResponse = fixture.Pump(first);
                var secondResponse = fixture.Pump(second);
                if (firstResponse.StatusCode != HttpStatusCode.OK || secondResponse.StatusCode != HttpStatusCode.OK)
                    return "An invocation returned " + (int)firstResponse.StatusCode + " / " + (int)secondResponse.StatusCode + ".";
                var firstBody = ReadBody(firstResponse);
                var secondBody = ReadBody(secondResponse);
                if (!firstBody.Contains("\"operationId\":1") || !firstBody.Contains("\"outcome\":\"Succeeded\""))
                    return "The first invocation body was unexpected: " + firstBody;
                if (!secondBody.Contains("\"operationId\":2") || !secondBody.Contains("\"outcome\":\"Succeeded\""))
                    return "The second invocation body was unexpected: " + secondBody;
                return null;
            }
        }

        private static string? RecordAndReplay()
        {
            using (var fixture = new RunningHost())
            {
                var recordingPath = Path.Combine(fixture._directory, "roundtrip.srec");
                var start = fixture.Pump(fixture.SendAsync("POST", "/v1/recordings/start", "{\"path\":" + Quote(recordingPath) + "}", true, null, false));
                if (start.StatusCode != HttpStatusCode.OK)
                    return "Recording start returned " + (int)start.StatusCode + ": " + ReadBody(start);
                fixture._host.State.Publish("doc", writer => writer.Set("score", 7));
                var invoke = fixture.Pump(fixture.SendAsync("POST", "/v1/invocations", "{\"nodeId\":\"node\",\"capability\":\"invoke\"}", true, null, false));
                if (invoke.StatusCode != HttpStatusCode.OK)
                    return "The recorded invocation returned " + (int)invoke.StatusCode + ": " + ReadBody(invoke);
                var stop = fixture.Pump(fixture.SendAsync("POST", "/v1/recordings/stop", "{}", true, null, false));
                if (stop.StatusCode != HttpStatusCode.OK)
                    return "Recording stop returned " + (int)stop.StatusCode + ": " + ReadBody(stop);
                var stopBody = ReadBody(stop);
                if (!stopBody.Contains("\"isComplete\":true"))
                    return "The recording summary was not complete: " + stopBody;
                var result = new ReplayRunner().Run(recordingPath, () => SideEffectExecutorConformanceTests.BuildKernel());
                return result.IsMatch ? null : "Replay verdict was " + result.Verdict + ".";
            }
        }

        private static HttpResponseMessage WaitWithoutTick(Task<HttpResponseMessage> task)
        {
            var completed = Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10))).GetAwaiter().GetResult();
            if (completed != task)
                throw new TimeoutException("The host did not answer an immediately rejected request.");
            return task.GetAwaiter().GetResult();
        }

        private static string ReadBody(HttpResponseMessage response) => response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

        private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        private static TckCaseResult RunCase(string name, Func<string?> check)
        {
            try
            {
                var detail = check();
                return new TckCaseResult(name, detail == null, detail ?? "ok");
            }
            catch (Exception exception)
            {
                return new TckCaseResult(name, false, exception.GetType().Name + ": " + exception.Message);
            }
        }

        private sealed class RunningHost : IDisposable
        {
            internal readonly SignalRouterHost _host;
            internal readonly string _directory;
            private readonly HttpClient _client;

            internal RunningHost()
            {
                _directory = Path.Combine(Path.GetTempPath(), "signalrouter-tck-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(_directory);
                _host = SignalRouterHost.StartNew(
                    builder =>
                    {
                        builder.AddInvokeNode("node");
                        builder.AddStateDocument("doc", doc => doc.AddInt32("score"));
                    },
                    _ => SideEffectResult.Succeeded(),
                    new SignalRouterHostOptions { ConnectionFilePath = Path.Combine(_directory, "connection.json") }
                );
                _client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(_host.Connection.BaseUrl) };
            }

            internal Task<HttpResponseMessage> SendAsync(string method, string path, string? body, bool authorize, string? tokenOverride, bool withOrigin)
            {
                var request = new HttpRequestMessage(new HttpMethod(method), path);
                if (authorize)
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenOverride ?? _host.Connection.Token);
                if (withOrigin)
                    request.Headers.TryAddWithoutValidation("Origin", "http://example.invalid");
                if (body != null)
                    request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                return _client.SendAsync(request);
            }

            internal HttpResponseMessage Pump(Task<HttpResponseMessage> task)
            {
                for (var i = 0; i < 10000 && !task.IsCompleted; i++)
                {
                    _host.Tick();
                    if (!task.IsCompleted)
                        Thread.Sleep(1);
                }

                if (!task.IsCompleted)
                    throw new TimeoutException("The host did not answer while being ticked.");
                return task.GetAwaiter().GetResult();
            }

            public void Dispose()
            {
                _client.Dispose();
                _host.Dispose();
                try
                {
                    Directory.Delete(_directory, true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
