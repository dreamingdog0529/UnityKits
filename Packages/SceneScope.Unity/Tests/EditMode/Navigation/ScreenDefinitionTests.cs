using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace UnityKits.SceneScope.Navigation.Tests.EditMode
{
    public class ScreenDefinitionTests
    {
        private EventLog _log = null!;
        private FakeScreenHandler<RouteA> _handlerA = null!;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _handlerA = new FakeScreenHandler<RouteA>("A", _log);
        }

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private UniTask<CreatedScreen> CreateA(CancellationToken cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_handlerA));

        [Test]
        public void Constructor_DuplicateRoute_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => new ScreenNavigator(new[] { FakeScreenDefinition.Create<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, CreateA), FakeScreenDefinition.Create<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, CreateA) }, NullLogger<ScreenNavigator>.Instance));
        }

        [Test]
        public void Defaults_AllowAllOperationsAndPreserveLower()
        {
            var definition = new MinimalDefinition();

            Assert.AreEqual(RouteEntryOperations.Push | RouteEntryOperations.Replace | RouteEntryOperations.Reset | RouteEntryOperations.Invoke, definition.AllowedOperations);
            Assert.AreEqual(LowerPresentationPolicy.Preserve, definition.LowerScreenPolicy);
            Assert.AreEqual(ScreenInstancePolicy.Single, definition.InstancePolicy);
            Assert.AreEqual(typeof(RouteA), definition.ScreenRouteType);
        }

        [Test]
        public void Push_UnregisteredRoute_Throws()
        {
            var navigator = new ScreenNavigator(Array.Empty<ScreenDefinition>(), NullLogger<ScreenNavigator>.Instance);

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(new RouteA())));
        }

        [Test]
        public void Push_DisallowedOperation_Throws()
        {
            var navigator = new ScreenNavigator(new[] { FakeScreenDefinition.Create<RouteA>(RouteEntryOperations.Replace, LowerPresentationPolicy.Preserve, CreateA) }, NullLogger<ScreenNavigator>.Instance);

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(new RouteA())));
        }

        [Test]
        public void Push_ResultRoute_Throws()
        {
            var confirmHandler = new FakeResultHandler<ConfirmRoute, bool>("Confirm", _log);
            var navigator = new ScreenNavigator(new[] { FakeScreenDefinition.Create<ConfirmRoute>(RouteEntryOperations.Invoke, LowerPresentationPolicy.Preserve, (cancellationToken) => UniTask.FromResult(CreatedScreen.Create(confirmHandler))) }, NullLogger<ScreenNavigator>.Instance);

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(new ConfirmRoute())));
        }

        private sealed class MinimalDefinition : ScreenDefinition
        {
            public override Type ScreenRouteType => typeof(RouteA);

            protected override UniTask<CreatedScreen> CreateAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        }
    }
}
