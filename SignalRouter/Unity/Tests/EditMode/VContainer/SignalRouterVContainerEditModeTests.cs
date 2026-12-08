using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityKits.SignalRouter.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SignalRouter.VContainer.Tests.EditMode
{
    [TestFixture]
    public sealed class SignalRouterVContainerEditModeTests
    {
        [Test]
        public void RegisterSignalRouter_NullBuilder_ThrowsArgumentNullException()
        {
            IContainerBuilder nullBuilder = null!;
            Assert.Throws<ArgumentNullException>(() => nullBuilder.RegisterSignalRouter());
        }

        [Test]
        public void RegisterSignalRouter_ResolvesSingletons_AppliesConfigure_AndDrivesEntryPointLifecycle()
        {
            var store = new InMemorySignalRecordingStore();
            var builder = new ContainerBuilder();
            builder.RegisterSignalRouter(hostBuilder =>
                hostBuilder.WithMaxCommandsPerFrame(1).WithRecordingStore(store)
            );

            UnitySignalHost unityHost;
            using (var resolver = builder.Build())
            {
                unityHost = resolver.Resolve<UnitySignalHost>();
                var signalHost = resolver.Resolve<SignalHost>();

                Assert.That(signalHost, Is.SameAs(unityHost.Host));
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

                // MaxCommandsPerFrame(1) により Tick で 1 件、LateTick で残り 1 件が処理される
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
    }
}
