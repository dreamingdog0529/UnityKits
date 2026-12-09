using System;
using System.Collections;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Debug.Http;
using UnityKits.Debug.Unity;

namespace UnityKits.Debug.Tests
{
    public sealed class UnityDebugHostPlayModeTests
    {
        [UnityTest]
        public IEnumerator DebugHostBehaviour_PumpsHttpRequestsOnMainThreadUpdate()
        {
            var mainThreadId = Environment.CurrentManagedThreadId;
            var invoked = 0;
            var sectionThreadId = -1;
            var buttonThreadId = -1;

            var go = new GameObject("DebugHostPlayModeTest");
            var host = UnityDebugHost.Create().WithHttpServer().Build();
            try
            {
                using var reg = host
                    .Hub.Scope()
                    .AddSection("playmode", () =>
                    {
                        sectionThreadId = Environment.CurrentManagedThreadId;
                        return new { alive = true };
                    })
                    .AddButton("playmode.ping", () =>
                    {
                        buttonThreadId = Environment.CurrentManagedThreadId;
                        invoked++;
                    })
                    .Build();

                var behaviour = go.AddComponent<DebugHostBehaviour>();
                behaviour.Bind(host);
                host.Start();

                Assert.That(host.IsStarted, Is.True);
                Assert.That(host.HttpServer, Is.Not.Null);
                Assert.That(host.HttpServer!.IsStarted, Is.True);

                using var client = new HttpClient { BaseAddress = host.HttpServer.Endpoint };
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                    "Bearer",
                    host.HttpServer.Token
                );

                var getTask = client.GetAsync(DebugHttpRoutes.DebugSectionByName("playmode"));
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (!getTask.IsCompleted && DateTime.UtcNow < deadline)
                {
                    yield return null;
                }

                Assert.That(
                    getTask.IsCompleted,
                    Is.True,
                    "GET /v1/debug/sections/playmode did not complete within 5s."
                );
                using var response = getTask.GetAwaiter().GetResult();
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(sectionThreadId, Is.EqualTo(mainThreadId));

                var postTask = client.PostAsync(
                    DebugHttpRoutes.DebugControlInvoke("playmode.ping"),
                    new StringContent(string.Empty)
                );
                deadline = DateTime.UtcNow.AddSeconds(5);
                while (!postTask.IsCompleted && DateTime.UtcNow < deadline)
                {
                    yield return null;
                }

                Assert.That(
                    postTask.IsCompleted,
                    Is.True,
                    "POST /v1/debug/controls/playmode.ping/invoke did not complete within 5s."
                );
                using var postResponse = postTask.GetAwaiter().GetResult();
                Assert.That(postResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(invoked, Is.EqualTo(1));
                Assert.That(buttonThreadId, Is.EqualTo(mainThreadId));

                UnityEngine.Object.Destroy(go);
                go = null!;
                yield return null;

                Assert.That(host.IsStarted, Is.False);
            }
            finally
            {
                if (go != null)
                {
                    UnityEngine.Object.Destroy(go);
                }

                host.Dispose();
            }
        }
    }
}
