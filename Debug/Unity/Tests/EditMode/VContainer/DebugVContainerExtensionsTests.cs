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
            Assert.That(snapshot.Sections, Has.Count.EqualTo(1));
            Assert.That(snapshot.Sections[0].Name, Is.EqualTo("player"));
            Assert.That(snapshot.Controls, Has.Count.EqualTo(1));
            Assert.That(snapshot.Controls[0].Id, Is.EqualTo("player.heal"));

            var result = hub.Invoke("player.heal");
            Assert.That(result.IsSuccess, Is.True);
            Assert.That(invoked, Is.EqualTo(1));
        }
    }
}
