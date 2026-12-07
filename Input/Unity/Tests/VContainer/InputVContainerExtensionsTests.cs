using NUnit.Framework;
using UnityEngine;
using UnityKits.Input.Tests;
using VContainer;

namespace UnityKits.Input.VContainer.Tests
{
    public sealed class InputVContainerExtensionsTests
    {
        [Test]
        public void RegisterInput_ClonesTemplateAppliesOptionsAndDisposesWithContainer()
        {
            var templateMaster = new TestInputMaster();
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
            UnityEngine.Object.DestroyImmediate(templateMaster.Asset);
        }

        [Test]
        public void RegisterInputAsset_WithOwnsAssetFalse_DoesNotDestroyExternalAsset()
        {
            var master = new TestInputMaster();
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
            UnityEngine.Object.DestroyImmediate(master.Asset);
        }
    }
}
