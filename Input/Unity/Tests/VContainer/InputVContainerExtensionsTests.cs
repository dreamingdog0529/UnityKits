using System;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityKits.Input.Tests;
using VContainer;

namespace UnityKits.Input.VContainer.Tests
{
    public sealed class InputVContainerExtensionsTests
    {
        [Test]
        public void RegisterInput_ClonesTemplateAppliesOptionsAndDisposesWithContainer()
        {
            using var templateMaster = new TestInputMaster();
            var configured = false;
            var builder = new ContainerBuilder();
            builder
                .RegisterInput(templateMaster.Asset)
                .WithInitialMap("Player")
                .WithOverlayMap("Overlay")
                .Configure(_ => configured = true);

            InputService service;
            InputBindings bindings;
            using (var container = builder.Build())
            {
                service = container.Resolve<InputService>();
                bindings = container.Resolve<InputBindings>();

                Assert.That(service.Asset, Is.Not.SameAs(templateMaster.Asset));
                Assert.That(bindings, Is.SameAs(service.Bindings));
                Assert.That(configured, Is.True);
                Assert.That(service.ActiveMaps, Has.Count.EqualTo(2));
                Assert.That(service.GetMap("Player").enabled, Is.True);
                Assert.That(service.GetMap("Overlay").enabled, Is.True);
            }

            Assert.That(service.IsDisposed, Is.True);
            Assert.That(templateMaster.Asset != null, Is.True);
        }

        [Test]
        public void RegisterInputAsset_WithOwnsAssetFalse_DoesNotDestroyExternalAsset()
        {
            using var master = new TestInputMaster();
            var builder = new ContainerBuilder();
            builder.RegisterInputAsset(master.Asset, ownsAsset: false).WithInitialMap("UI");

            using (var container = builder.Build())
            {
                var service = container.Resolve<InputService>();
                Assert.That(service.Asset, Is.SameAs(master.Asset));
                Assert.That(service.ActiveMaps, Has.Count.EqualTo(1));
                Assert.That(service.ActiveMaps[0].name, Is.EqualTo("UI"));
            }

            Assert.That(master.Asset != null, Is.True);
        }

        [Test]
        public void RegisterInput_WhenConfigureThrows_DisposesServiceAndClonedAsset()
        {
            using var templateMaster = new TestInputMaster();
            var beforeCount = Resources.FindObjectsOfTypeAll<InputActionAsset>().Length;
            var builder = new ContainerBuilder();
            builder.RegisterInput(templateMaster.Asset).Configure(_ => throw new InvalidOperationException("boom"));

            using var container = builder.Build();
            Assert.Throws<InvalidOperationException>(() => container.Resolve<InputService>());

            var afterCount = Resources.FindObjectsOfTypeAll<InputActionAsset>().Length;
            Assert.That(afterCount, Is.EqualTo(beforeCount));
        }

        [Test]
        public void RegisterInputAsset_WithOwnsAssetTrue_DestroysAssetOnContainerDispose()
        {
            using var master = new TestInputMaster();
            var asset = master.Asset;
            var builder = new ContainerBuilder();
            builder.RegisterInputAsset(asset, ownsAsset: true).WithInitialMap("Player");

            using (var container = builder.Build())
            {
                var service = container.Resolve<InputService>();
                Assert.That(service.Asset, Is.SameAs(asset));
            }

            Assert.That(asset == null, Is.True);
        }

        [Test]
        public void RegisterInputAsset_ResolvesRegisteredBindingStoreAndLoggerFromContainer()
        {
            using var master = new TestInputMaster();
            var store = new FakeBindingStore { Content = "{\"bindings\":[]}" };
            var logger = new FakeLogger();

            var builder = new ContainerBuilder();
            builder.RegisterInstance<IInputBindingStore>(store);
            builder.RegisterInstance<ILogger<InputService>>(logger);
            builder.RegisterInputAsset(master.Asset, ownsAsset: false).LoadBindings();

            using (var container = builder.Build())
            {
                var service = container.Resolve<InputService>();
                Assert.That(store.LoadCount, Is.EqualTo(1));
                Assert.That(logger.LogCount, Is.GreaterThanOrEqualTo(1));

                service.Bindings.Save();
                Assert.That(store.SaveCount, Is.EqualTo(1));
            }
        }

        [Test]
        public void RegisterInputAsset_WithExplicitNullStoreAndLogger_DoesNotFallbackToContainer()
        {
            using var master = new TestInputMaster();

            var storeForNullStore = new FakeBindingStore { Content = "{\"bindings\":[]}" };
            var loggerForNullStore = new FakeLogger();
            var nullStoreBuilder = new ContainerBuilder();
            nullStoreBuilder.RegisterInstance<IInputBindingStore>(storeForNullStore);
            nullStoreBuilder.RegisterInstance<ILogger<InputService>>(loggerForNullStore);
            nullStoreBuilder.RegisterInputAsset(master.Asset, ownsAsset: false).WithBindingStore(null).LoadBindings();

            using (var container = nullStoreBuilder.Build())
            {
                var service = container.Resolve<InputService>();
                Assert.That(storeForNullStore.LoadCount, Is.EqualTo(0));
                service.Bindings.Save();
                Assert.That(storeForNullStore.SaveCount, Is.EqualTo(0));
            }

            var storeForNullLogger = new FakeBindingStore { Content = "{\"bindings\":[]}" };
            var loggerForNullLogger = new FakeLogger();
            var nullLoggerBuilder = new ContainerBuilder();
            nullLoggerBuilder.RegisterInstance<IInputBindingStore>(storeForNullLogger);
            nullLoggerBuilder.RegisterInstance<ILogger<InputService>>(loggerForNullLogger);
            nullLoggerBuilder.RegisterInputAsset(master.Asset, ownsAsset: false).WithLogger(null).LoadBindings();

            using (var container = nullLoggerBuilder.Build())
            {
                container.Resolve<InputService>();
                Assert.That(storeForNullLogger.LoadCount, Is.EqualTo(1));
                Assert.That(loggerForNullLogger.LogCount, Is.EqualTo(0));
            }
        }

        [Test]
        public void RegisterInput_NullArguments_ThrowArgumentNullException()
        {
            var builder = new ContainerBuilder();
            Assert.Throws<ArgumentNullException>(() => builder.RegisterInput(null!));
            Assert.Throws<ArgumentNullException>(() => builder.RegisterInputAsset(null!));
        }

        private sealed class FakeBindingStore : IInputBindingStore
        {
            public string? Content { get; set; }

            public int LoadCount { get; private set; }

            public int SaveCount { get; private set; }

            public string? LoadOverridesJson()
            {
                LoadCount++;
                return Content;
            }

            public void SaveOverridesJson(string overridesJson)
            {
                SaveCount++;
                Content = overridesJson;
            }

            public void Clear() => Content = null;
        }

        private sealed class FakeLogger : ILogger<InputService>
        {
            public int LogCount { get; private set; }

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                LogCount++;
            }
        }
    }
}
