using System;
using System.Collections.Generic;
using NUnit.Framework;
using VContainer;

namespace UnityKits.Graphics.VContainer.Tests.EditMode
{
    public sealed class GraphicsVContainerEditModeTests
    {
        [Test]
        public void RegisterGraphics_RegistersSingletonAsSelfAndInterfaceWithConfigOrdering()
        {
            var applier = new FakeApplier();
            var display = new FakeDisplaySource();
            var order = new List<string>();
            var initialSnapshot = new GraphicsSettingsSnapshot(
                new DisplayResolution(1920, 1080, DisplayRefreshRate.FromHz(60)),
                DisplayFullScreenMode.FullScreenWindow,
                qualityLevel: 2,
                vSyncCount: 1,
                targetFrameRate: 90
            );

            var builder = new ContainerBuilder();
            builder
                .RegisterGraphics()
                .WithApplier(applier)
                .WithDisplaySource(display)
                .WithPreferredFullScreenMode(DisplayFullScreenMode.ExclusiveFullScreen)
                .WithInitialSnapshot(initialSnapshot, applyExpensiveChanges: false)
                .Configure(g =>
                {
                    order.Add("first");
                    g.SetTargetFrameRate(120);
                })
                .Configure(g =>
                {
                    order.Add("second");
                    g.SetTargetFrameRate(144);
                });

            using var container = builder.Build();
            var iface1 = container.Resolve<IGraphicsService>();
            var iface2 = container.Resolve<IGraphicsService>();
            var concrete = container.Resolve<GraphicsService>();

            Assert.That(iface1, Is.SameAs(iface2));
            Assert.That(iface1, Is.SameAs(concrete));
            Assert.That(iface1.PreferredFullScreenMode, Is.EqualTo(DisplayFullScreenMode.ExclusiveFullScreen));
            Assert.That(iface1.Resolution, Is.EqualTo(initialSnapshot.Resolution));
            Assert.That(iface1.QualityLevel, Is.EqualTo(2));
            Assert.That(iface1.TargetFrameRate, Is.EqualTo(144));
            Assert.That(order, Is.EqualTo(new[] { "first", "second" }));
            Assert.That(applier.QualityCalls, Is.EqualTo(new[] { (2, false) }));
            Assert.That(applier.FrameRateCalls, Is.EqualTo(new[] { 144 }));
        }

        [Test]
        public void RegisterGraphics_FactoryOverloadsResolveDependenciesFromContainer()
        {
            var applier = new FakeApplier();
            var display = new FakeDisplaySource();

            var builder = new ContainerBuilder();
            builder.RegisterInstance(applier);
            builder.RegisterInstance(display);
            builder
                .RegisterGraphics()
                .WithApplier(resolver => resolver.Resolve<FakeApplier>())
                .WithDisplaySource(resolver => resolver.Resolve<FakeDisplaySource>())
                .Configure(g => g.SetTargetFrameRate(75));

            using var container = builder.Build();
            var service = container.Resolve<IGraphicsService>();

            Assert.That(service.TargetFrameRate, Is.EqualTo(75));
            Assert.That(applier.FrameRateCalls, Is.EqualTo(new[] { 75 }));
        }

        [Test]
        public void RegisterGraphics_ValidatesInvalidArgumentsImmediately()
        {
            IContainerBuilder? nullBuilder = null;
            Assert.That(() => nullBuilder!.RegisterGraphics(), Throws.TypeOf<ArgumentNullException>());

            var builder = new ContainerBuilder();
            var reg = builder.RegisterGraphics();

            Assert.That(() => reg.WithApplier((IGraphicsApplier)null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(
                () => reg.WithApplier((Func<IObjectResolver, IGraphicsApplier>)null!),
                Throws.TypeOf<ArgumentNullException>()
            );
            Assert.That(
                () => reg.WithDisplaySource((IGraphicsDisplaySource)null!),
                Throws.TypeOf<ArgumentNullException>()
            );
            Assert.That(
                () => reg.WithDisplaySource((Func<IObjectResolver, IGraphicsDisplaySource>)null!),
                Throws.TypeOf<ArgumentNullException>()
            );
            Assert.That(
                () => reg.WithPreferredFullScreenMode(DisplayFullScreenMode.Windowed),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(
                () => reg.WithPreferredFullScreenMode((DisplayFullScreenMode)99),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(() => reg.WithInitialSnapshot(default), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(
                () =>
                    reg.WithInitialSnapshot(
                        new GraphicsSettingsSnapshot(
                            new DisplayResolution(1280, 720),
                            (DisplayFullScreenMode)99,
                            0,
                            0,
                            60
                        )
                    ),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
            Assert.That(() => reg.Configure(null!), Throws.TypeOf<ArgumentNullException>());
        }

        private sealed class FakeApplier : IGraphicsApplier
        {
            public List<(int Level, bool Expensive)> QualityCalls { get; } = new();
            public List<int> FrameRateCalls { get; } = new();

            public void ApplyResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode) { }

            public void ApplyQualityLevel(int qualityLevel, bool applyExpensiveChanges = true) =>
                QualityCalls.Add((qualityLevel, applyExpensiveChanges));

            public void ApplyVSyncCount(int vSyncCount) { }

            public void ApplyTargetFrameRate(int targetFrameRate) => FrameRateCalls.Add(targetFrameRate);
        }

        private sealed class FakeDisplaySource : IGraphicsDisplaySource
        {
            public DisplayResolution CurrentResolution =>
                new DisplayResolution(1280, 720, DisplayRefreshRate.FromHz(60));
            public DisplayFullScreenMode CurrentFullScreenMode => DisplayFullScreenMode.Windowed;
            public IReadOnlyList<DisplayResolution> AvailableResolutions => new[] { CurrentResolution };
            public IReadOnlyList<string> QualityLevelNames => new[] { "Low", "Medium", "High" };
            public int CurrentQualityLevel => 1;
            public int CurrentVSyncCount => 0;
            public int CurrentTargetFrameRate => 60;
        }
    }
}
