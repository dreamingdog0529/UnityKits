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
        public void RegisterDebug_ReturnsBuilderAndResolvesSharedSingletons()
        {
            var builder = new ContainerBuilder();
            var returned = builder.RegisterDebug();

            Assert.That(returned, Is.SameAs(builder));

            using var resolver = builder.Build();
            var hub = resolver.Resolve<DebugHub>();
            var sections = resolver.Resolve<DebugSectionRegistry>();
            var controls = resolver.Resolve<DebugControlRegistry>();

            Assert.That(hub.Sections, Is.SameAs(sections));
            Assert.That(hub.Controls, Is.SameAs(controls));
            Assert.That(resolver.Resolve<DebugHub>(), Is.SameAs(hub));
        }

        [Test]
        public void RegisterDebug_NullBuilder_ThrowsArgumentNullException()
        {
            IContainerBuilder? builder = null;
            Assert.Throws<ArgumentNullException>(() => builder!.RegisterDebug());
        }

        [Test]
        public void RegisterDebug_RegistrationsThroughResolvedRegistries_AreReflectedInDebugHub()
        {
            var builder = new ContainerBuilder();
            builder.RegisterDebug();

            using var resolver = builder.Build();
            var sections = resolver.Resolve<DebugSectionRegistry>();
            var controls = resolver.Resolve<DebugControlRegistry>();
            var hub = resolver.Resolve<DebugHub>();

            var invoked = 0;
            using var sectionReg = sections.Register(DebugSection.Create("player", () => new { hp = 100 }));
            using var controlReg = controls.Register(new DebugButton("player.heal", () => invoked++));

            var snapshot = hub.CaptureSnapshot();
            Assert.That(hub.CaptureSection("player"), Is.Not.Null);
            Assert.That(hub.CaptureSection("signals"), Is.Not.Null);
            Assert.That(snapshot.Sections, Has.Count.EqualTo(2));
            Assert.That(snapshot.Controls, Has.Count.EqualTo(1));
            Assert.That(snapshot.Controls[0].Id, Is.EqualTo("player.heal"));

            var result = hub.Invoke("player.heal");
            Assert.That(result.IsSuccess, Is.True);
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
                var hub = resolver.Resolve<DebugHub>();
                var signalHost = resolver.Resolve<SignalHost>();

                Assert.That(hub, Is.SameAs(unityHost.Hub));
                Assert.That(signalHost, Is.SameAs(unityHost.Signals));
                Assert.That(unityHost.IsStarted, Is.False);
                Assert.That(hub.CaptureSection("signals"), Is.Not.Null);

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
                Assert.DoesNotThrow(() =>
                {
                    foreach (var startable in startables)
                    {
                        startable.Start();
                    }
                });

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
                Assert.That(clicks, Is.EqualTo(1));

                foreach (var lateTickable in lateTickables)
                {
                    lateTickable.LateTick();
                }

                Assert.That(t2.IsCompleted, Is.True);
                Assert.That(clicks, Is.EqualTo(2));

                signalHost.StopRecording();
                Assert.That(store.TryLoad("vc-rec", out var recording), Is.True);
                Assert.That(recording, Is.Not.Null);
                Assert.That(recording!.Steps.Count, Is.EqualTo(2));
            }

            Assert.That(unityHost.IsStarted, Is.False);
            Assert.Throws<ObjectDisposedException>(() => unityHost.Start());
        }

        [Test]
        public void RegisterDebug_DisposeOrder_DisposesUnityDebugHostBeforeSignals()
        {
            var builder = new ContainerBuilder();
            builder.RegisterDebug();

            UnityDebugHost unityHost;
            SignalHost signalHost;
            var hostWasStoppedWhenSignalsDisposed = false;
            var hubSectionRemovedWhenSignalsDisposed = false;

            using (var resolver = builder.Build())
            {
                unityHost = resolver.Resolve<UnityDebugHost>();
                signalHost = resolver.Resolve<SignalHost>();
                var hub = resolver.Resolve<DebugHub>();

                Assert.That(resolver.Resolve<SignalHost>(), Is.SameAs(signalHost));
                unityHost.Start();

                signalHost.StartRecording("dispose-order-rec");
                signalHost.IsRecordingChanged += isRecording =>
                {
                    if (!isRecording)
                    {
                        hostWasStoppedWhenSignalsDisposed = !unityHost.IsStarted;
                        hubSectionRemovedWhenSignalsDisposed = hub.CaptureSection("signals") is null;
                    }
                };
            }

            Assert.That(hostWasStoppedWhenSignalsDisposed, Is.True);
            Assert.That(hubSectionRemovedWhenSignalsDisposed, Is.True);
            Assert.Throws<ObjectDisposedException>(() => signalHost.CaptureSnapshot());
        }
    }
}
