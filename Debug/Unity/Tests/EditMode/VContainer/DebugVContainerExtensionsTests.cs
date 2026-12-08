using System;
using NUnit.Framework;
using UnityKits.Debug.VContainer;
using VContainer;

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
    }
}
