using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityKits.SignalRouter.Hosting;

namespace UnityKits.SignalRouter.Adapter.Unity.Tests
{
    public sealed class SignalRouterHostBehaviourTests
    {
        private GameObject _gameObject;
        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _gameObject = new GameObject("SignalRouterHostBehaviourTests");
            _directory = Path.Combine(Path.GetTempPath(), "signalrouter-unity-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(_gameObject);
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }

        [Test]
        public void StartHostWritesTheConnectionFileAndTickRunsInvocations()
        {
            var behaviour = _gameObject.AddComponent<SignalRouterHostBehaviour>();
            var connectionFile = Path.Combine(_directory, "connection.json");
            var invoked = new List<string>();
            var host = behaviour.StartHost(
                builder =>
                {
                    builder.AddInvokeNode("title.start");
                    builder.AddStateDocument("game.state", document => document.AddInt32("score"));
                },
                request =>
                {
                    invoked.Add(request.NodeId);
                    return SideEffectResult.Succeeded();
                },
                new SignalRouterHostOptions { ConnectionFilePath = connectionFile }
            );

            Assert.That(File.Exists(connectionFile), Is.True);
            Assert.That(host.Connection.ConnectionFilePath, Is.EqualTo(connectionFile));

            host.State.Publish("game.state", writer => writer.Set("score", 10));
            var operationId = host.Submit("title.start", "invoke");
            behaviour.Tick();

            var result = host.Kernel.GetOperation(operationId);
            Assert.That(result, Is.Not.Null);
            Assert.That(result.Outcome, Is.EqualTo(OutcomeKind.Succeeded));
            Assert.That(invoked, Is.EqualTo(new[] { "title.start" }));
            var document = host.State.GetDocument("game.state");
            Assert.That(document, Is.Not.Null);
            Assert.That(document["score"].Int32Value, Is.EqualTo(10));

            UnityEngine.Object.DestroyImmediate(_gameObject);
            Assert.That(File.Exists(connectionFile), Is.False, "OnDestroy disposes the host, which removes the connection file.");
            _gameObject = new GameObject("SignalRouterHostBehaviourTestsCleanup");
        }

        [Test]
        public void StartHostWithoutAnExplicitPathUsesTheUnityDefaultConnectionFile()
        {
            var behaviour = _gameObject.AddComponent<SignalRouterHostBehaviour>();
            var host = behaviour.StartHost(builder => builder.AddInvokeNode("title.start"), _ => SideEffectResult.Succeeded());

            Assert.That(host.Connection.ConnectionFilePath, Is.EqualTo(UnityConnectionFilePath.ResolveDefault()));
            Assert.That(File.Exists(host.Connection.ConnectionFilePath), Is.True);
        }
    }
}
