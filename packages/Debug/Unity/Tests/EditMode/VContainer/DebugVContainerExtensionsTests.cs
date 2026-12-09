using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityKits.Debug.Signals;
using UnityKits.Debug.Unity;
using UnityKits.Debug.VContainer;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Debug.Tests.VContainer
{
    public sealed class DebugVContainerExtensionsTests
    {
        [Test]
        public void RegisterDebug_ReturnsBuilderAndResolvesSharedHost()
        {
            var builder = new ContainerBuilder();
            var returned = builder.RegisterDebug();

            Assert.That(returned, Is.SameAs(builder));

            using var resolver = builder.Build();
            var unityHost = resolver.Resolve<UnityDebugHost>();
            var signalHost = resolver.Resolve<SignalHost>();

            Assert.That(signalHost, Is.SameAs(unityHost.Signals));
            Assert.That(resolver.Resolve<UnityDebugHost>(), Is.SameAs(unityHost));
        }

        [Test]
        public void RegisterDebug_NullBuilder_ThrowsArgumentNullException()
        {
            IContainerBuilder? builder = null;
            Assert.Throws<ArgumentNullException>(() => builder!.RegisterDebug());
        }

        [Test]
        public void RegisterDebug_RegistrationsThroughSignalHost_AreReflectedInSnapshot()
        {
            var builder = new ContainerBuilder();
            builder.RegisterDebug();

            using var resolver = builder.Build();
            var unityHost = resolver.Resolve<UnityDebugHost>();
            var signalHost = resolver.Resolve<SignalHost>();
            unityHost.Start();

            var invoked = 0;
            using var scope = signalHost
                .Scope()
                .AddSection("player", () => new { hp = 100 })
                .AddButton("player.heal", () => invoked++)
                .Build();

            var snapshot = signalHost.CaptureSnapshot();
            Assert.That(snapshot.TryGetSection("player", out _), Is.True);
            Assert.That(snapshot.Sections, Has.Count.EqualTo(1));
            Assert.That(snapshot.Nodes, Has.Count.EqualTo(1));
            Assert.That(snapshot.Nodes[0].Id, Is.EqualTo("player.heal"));

            var task = signalHost.InvokeAsync("player.heal");
            unityHost.ProcessFrame();
            Assert.That(task.IsCompleted, Is.True);
            Assert.That(task.Result.IsSuccess, Is.True);
            Assert.That(invoked, Is.EqualTo(1));
        }

        [Test]
        public void RegisterDebug_ResolvesUnityDebugHostAndSignals_AndDrivesEntryPointLifecycle()
        {
            var store = new InMemorySignalRecordingStore();
            var builder = new ContainerBuilder();
            builder.RegisterDebug(hostBuilder => hostBuilder.WithMaxCommandsPerFrame(1).WithRecordingStore(store));

            UnityDebugHost unityHost;
            using (var resolver = builder.Build())
            {
                unityHost = resolver.Resolve<UnityDebugHost>();
                var signalHost = resolver.Resolve<SignalHost>();

                Assert.That(signalHost, Is.SameAs(unityHost.Signals));
                Assert.That(unityHost.IsStarted, Is.False);

                var startables = resolver.Resolve<IReadOnlyList<IStartable>>();
                var tickables = resolver.Resolve<IReadOnlyList<ITickable>>();
                var lateTickables = resolver.Resolve<IReadOnlyList<ILateTickable>>();

                Assert.That(startables.Count, Is.GreaterThanOrEqualTo(1));
                Assert.That(tickables.Count, Is.GreaterThanOrEqualTo(1));
                Assert.That(lateTickables.Count, Is.GreaterThanOrEqualTo(1));

                foreach (var startable in startables)
                {
                    startable.Start();
                }

                Assert.That(unityHost.IsStarted, Is.True);

                var clicks = 0;
                using var reg = signalHost.RegisterButton("vc.btn", () => clicks++, "VC");
                signalHost.StartRecording("vc-rec");

                var t1 = signalHost.InvokeAsync("vc.btn");
                var t2 = signalHost.InvokeAsync("vc.btn");

                foreach (var tickable in tickables)
                {
                    tickable.Tick();
                }

                Assert.That(t1.IsCompleted, Is.True);
                Assert.That(t2.IsCompleted, Is.False);

                foreach (var lateTickable in lateTickables)
                {
                    lateTickable.LateTick();
                }

                Assert.That(t2.IsCompleted, Is.True);
                Assert.That(clicks, Is.EqualTo(2));

                var rec = signalHost.StopRecording();
                Assert.That(rec.Steps, Has.Count.EqualTo(2));
            }

            Assert.That(unityHost.IsStarted, Is.False);
            Assert.Throws<ObjectDisposedException>(() => unityHost.Start());
        }
    }
}
