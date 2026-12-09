using System;
using System.Collections;
using System.Net;
using System.Net.Http;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Debug.Http;
using UnityKits.Debug.Http.Unity;

namespace UnityKits.Debug.Tests
{
    public sealed class UnityDebugHttpHostTests
    {
        [UnityTest]
        public IEnumerator Start_WithFluentOptions_PumpsRequestsOnMainThreadUpdate()
        {
            var mainThreadId = Environment.CurrentManagedThreadId;
            var hub = new DebugHub();
            var invoked = 0;
            var sectionThreadId = -1;
            var buttonThreadId = -1;
            using var reg = hub.Scope()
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

            using var host = UnityDebugHttpHost.Start(hub, options => options.WithPort(0));
            Assert.That(host.IsRunning, Is.True);
            Assert.That(host.BoundPort, Is.GreaterThan(0));

            using var client = new HttpClient { BaseAddress = host.BaseUri };
            var getTask = client.GetAsync("/sections/playmode");
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!getTask.IsCompleted && DateTime.UtcNow < deadline)
            {
                yield return null;
            }

            Assert.That(getTask.IsCompleted, Is.True, "GET /sections/playmode did not complete within 5s.");
            using var response = getTask.GetAwaiter().GetResult();
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(sectionThreadId, Is.EqualTo(mainThreadId));

            var postTask = client.PostAsync("/controls/playmode.ping/invoke", new StringContent(string.Empty));
            deadline = DateTime.UtcNow.AddSeconds(5);
            while (!postTask.IsCompleted && DateTime.UtcNow < deadline)
            {
                yield return null;
            }

            Assert.That(
                postTask.IsCompleted,
                Is.True,
                "POST /controls/playmode.ping/invoke did not complete within 5s."
            );
            using var postResponse = postTask.GetAwaiter().GetResult();
            Assert.That(postResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(invoked, Is.EqualTo(1));
            Assert.That(buttonThreadId, Is.EqualTo(mainThreadId));

            host.Dispose();
            host.Dispose();
            Assert.That(host.IsRunning, Is.False);
        }

        [UnityTest]
        public IEnumerator Start_WithAutoDispatchTrue_StillExecutesOnMainThread()
        {
            var mainThreadId = Environment.CurrentManagedThreadId;
            var hub = new DebugHub();
            var sectionThreadId = -1;
            var buttonThreadId = -1;
            using var reg = hub.Scope()
                .AddSection("playmode", () =>
                {
                    sectionThreadId = Environment.CurrentManagedThreadId;
                    return new { alive = true };
                })
                .AddButton("playmode.ping", () => buttonThreadId = Environment.CurrentManagedThreadId)
                .Build();

            using var host = UnityDebugHttpHost.Start(hub, new DebugHttpOptions { Port = 0, AutoDispatch = true });
            using var client = new HttpClient { BaseAddress = host.BaseUri };

            var getTask = client.GetAsync("/sections/playmode");
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!getTask.IsCompleted && DateTime.UtcNow < deadline)
            {
                yield return null;
            }

            Assert.That(getTask.IsCompleted, Is.True, "GET /sections/playmode did not complete within 5s.");
            using var getResponse = getTask.GetAwaiter().GetResult();
            Assert.That(getResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(sectionThreadId, Is.EqualTo(mainThreadId));

            var postTask = client.PostAsync("/controls/playmode.ping/invoke", new StringContent(string.Empty));
            deadline = DateTime.UtcNow.AddSeconds(5);
            while (!postTask.IsCompleted && DateTime.UtcNow < deadline)
            {
                yield return null;
            }

            Assert.That(
                postTask.IsCompleted,
                Is.True,
                "POST /controls/playmode.ping/invoke did not complete within 5s."
            );
            using var postResponse = postTask.GetAwaiter().GetResult();
            Assert.That(postResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(buttonThreadId, Is.EqualTo(mainThreadId));
        }

        [UnityTest]
        public IEnumerator DestroyPumpRunner_StopsServer()
        {
            var hub = new DebugHub();
            using var host = UnityDebugHttpHost.Start(hub, options => options.WithPort(0));
            Assert.That(host.IsRunning, Is.True);

            var runnerObject = GameObject.Find(nameof(UnityDebugHttpHost));
            Assert.That(runnerObject, Is.Not.Null);

            UnityEngine.Object.Destroy(runnerObject);
            yield return null;

            Assert.That(host.IsRunning, Is.False);
        }

        [Test]
        public void Start_InvalidArguments_Throw()
        {
            var hub = new DebugHub();
            Assert.Throws<ArgumentNullException>(() => UnityDebugHttpHost.Start(null!));
            Assert.Throws<ArgumentNullException>(() => UnityDebugHttpHost.Start(hub, (Action<DebugHttpOptions>)null!));
            Assert.Throws<ArgumentOutOfRangeException>(() => UnityDebugHttpHost.Start(hub, maxRequestsPerFrame: 0));
        }
    }
}
