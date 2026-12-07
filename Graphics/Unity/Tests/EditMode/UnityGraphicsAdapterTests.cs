using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Graphics;
using UnityKits.Graphics.Unity;
#if UNITYKITS_GRAPHICS_R3
using R3;
#endif
#if UNITYKITS_GRAPHICS_VCONTAINER
using VContainer;
#endif
#if UNITYKITS_GRAPHICS_DEBUG
using UnityKits.Debug;
using UnityKits.Graphics.Debug;
#endif

namespace UnityKits.Graphics.Unity.Tests.EditMode
{
    public sealed class UnityGraphicsAdapterTests
    {
        [Test]
        public void UnityGraphicsDisplaySource_ReadsValidCurrentRuntimeState()
        {
            var source = new UnityGraphicsDisplaySource();

            Assert.That(source.CurrentResolution.Width, Is.GreaterThan(0));
            Assert.That(source.CurrentResolution.Height, Is.GreaterThan(0));
            Assert.That(source.AvailableResolutions, Is.Not.Empty);
            Assert.That(source.QualityLevelNames, Is.EqualTo(QualitySettings.names));
            Assert.That(source.CurrentQualityLevel, Is.EqualTo(QualitySettings.GetQualityLevel()));
            Assert.That(source.CurrentVSyncCount, Is.EqualTo(QualitySettings.vSyncCount));
            Assert.That(source.CurrentTargetFrameRate, Is.EqualTo(Application.targetFrameRate));
        }

        [Test]
        public void UnityGraphicsCreateService_ProducesDeduplicatedSortedResolutions()
        {
            var service = UnityGraphics.CreateService();

            Assert.That(service.AvailableResolutions, Is.Not.Empty);
            var seen = new HashSet<(int, int)>();
            long previousArea = -1;
            foreach (var r in service.AvailableResolutions)
            {
                Assert.That(seen.Add((r.Width, r.Height)), Is.True);
                Assert.That(r.PixelCount, Is.GreaterThanOrEqualTo(previousArea));
                previousArea = r.PixelCount;
            }
        }

        [Test]
        public void ConversionHelpers_RoundTripModesAndRefreshRates()
        {
            foreach (
                var mode in new[]
                {
                    DisplayFullScreenMode.ExclusiveFullScreen,
                    DisplayFullScreenMode.FullScreenWindow,
                    DisplayFullScreenMode.MaximizedWindow,
                    DisplayFullScreenMode.Windowed,
                }
            )
            {
                Assert.That(mode.ToUnity().ToDisplayFullScreenMode(), Is.EqualTo(mode));
            }

            var rate = new DisplayRefreshRate(60000, 1001);
            Assert.That(rate.ToUnity().ToDisplayRefreshRate(), Is.EqualTo(rate));
        }

#if UNITYKITS_GRAPHICS_R3
        [Test]
        public void R3Adapter_ObservesChangesOnGraphicsService()
        {
            var service = new GraphicsService(new FakeApplier(), new UnityGraphicsDisplaySource());
            var observed = new List<int>();
            using var sub = service.ObserveTargetFrameRate().Subscribe(observed.Add);

            service.SetTargetFrameRate(120);

            Assert.That(observed[^1], Is.EqualTo(120));
        }
#endif

#if UNITYKITS_GRAPHICS_VCONTAINER
        [Test]
        public void VContainerAdapter_RegistersServiceAsSelfAndInterface()
        {
            var applier = new FakeApplier();
            var builder = new ContainerBuilder();
            builder
                .RegisterGraphics()
                .WithApplier(applier)
                .WithPreferredFullScreenMode(DisplayFullScreenMode.ExclusiveFullScreen)
                .Configure(g => g.SetTargetFrameRate(90));

            using var container = builder.Build();
            var iface = container.Resolve<IGraphicsService>();
            var concrete = container.Resolve<GraphicsService>();

            Assert.That(iface, Is.SameAs(concrete));
            Assert.That(iface.TargetFrameRate, Is.EqualTo(90));
            Assert.That(applier.FrameRateCalls, Is.EqualTo(new[] { 90 }));
        }
#endif

#if UNITYKITS_GRAPHICS_DEBUG
        [Test]
        public void DebugAdapter_BindsSnapshotAndControls()
        {
            var applier = new FakeApplier();
            var service = new GraphicsService(applier, new UnityGraphicsDisplaySource());
            var hub = new DebugHub();

            using var binding = service.BindDebug(hub);
            var snapshot = hub.CaptureSnapshot();

            Assert.That(snapshot.Sections.Count, Is.EqualTo(1));
            Assert.That(snapshot.Sections[0].Name, Is.EqualTo("graphics"));
        }
#endif

        private sealed class FakeApplier : IGraphicsApplier
        {
            public List<int> FrameRateCalls { get; } = new();

            public void ApplyResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode) { }

            public void ApplyQualityLevel(int qualityLevel, bool applyExpensiveChanges = true) { }

            public void ApplyVSyncCount(int vSyncCount) { }

            public void ApplyTargetFrameRate(int targetFrameRate) => FrameRateCalls.Add(targetFrameRate);
        }
    }
}
