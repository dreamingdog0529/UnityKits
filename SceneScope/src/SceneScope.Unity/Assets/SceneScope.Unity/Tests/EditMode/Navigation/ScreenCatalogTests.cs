using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace SceneScope.Navigation.Tests.EditMode
{
    public class ScreenCatalogTests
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

        private UniTask<CreatedScreen> CreateA(ScreenCreationContext context, CancellationToken cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_handlerA));

        [Test]
        public void Build_DuplicateRegistration_Throws()
        {
            Assert.Throws<InvalidOperationException>(() =>
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, CreateA);
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, CreateA);
                })
            );
        }

        [Test]
        public void Push_UnregisteredRoute_Throws()
        {
            var navigator = new ScreenNavigator(ScreenCatalog.Build(builder => { }), NullLogger<ScreenNavigator>.Instance);

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(new RouteA())));
        }

        [Test]
        public void Push_DisallowedOperation_Throws()
        {
            var catalog = ScreenCatalog.Build(builder => builder.Register<RouteA>(RouteEntryOperations.Replace, LowerPresentationPolicy.Preserve, CreateA));
            var navigator = new ScreenNavigator(catalog, NullLogger<ScreenNavigator>.Instance);

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(new RouteA())));
        }

        [Test]
        public void Push_ResultRoute_Throws()
        {
            var confirmHandler = new FakeResultHandler<ConfirmRoute, bool>("Confirm", _log);
            var catalog = ScreenCatalog.Build(builder => builder.Register<ConfirmRoute>(RouteEntryOperations.Invoke, LowerPresentationPolicy.Preserve, (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(confirmHandler))));
            var navigator = new ScreenNavigator(catalog, NullLogger<ScreenNavigator>.Instance);

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(new ConfirmRoute())));
        }
    }
}
