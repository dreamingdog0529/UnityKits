using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace SceneScope.Navigation.Tests.EditMode
{
    public class ScreenPresentationTests
    {
        private EventLog _log = null!;

        [SetUp]
        public void SetUp() => _log = new EventLog();

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private Func<ScreenCreationContext, CancellationToken, UniTask<CreatedScreen>> Factory<TRoute>(IScreenLifecycleHandler<TRoute> handler, IScreenPresentation? presentation = null)
            where TRoute : Route => (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(handler, presentation));

        [Test]
        public void Navigator_OnlyTogglesPresentationState()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var presentationB = new FakePresentation("B", _log);
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA, presentationA));
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerB, presentationB));
                }),
                NullLogger<ScreenNavigator>.Instance
            );

            Run(navigator.PushAsync(new RouteA()));
            Run(navigator.PushAsync(new RouteB()));

            Assert.AreEqual(new[] { "A.Show", "A.Boundary(True)" }, PresentationEventsFor("A"));
            Assert.AreEqual(new[] { "B.Show" }, PresentationEventsFor("B"));
            Assert.IsTrue(presentationA.Shown);
            Assert.IsTrue(presentationA.Boundary);

            Run(navigator.PopAsync());

            Assert.AreEqual(new[] { "A.Show", "A.Boundary(True)", "A.Boundary(False)" }, PresentationEventsFor("A"));
            Assert.AreEqual(new[] { "B.Show", "B.Hide" }, PresentationEventsFor("B"));
            Assert.IsTrue(presentationA.Shown);
            Assert.IsFalse(presentationA.Boundary);
        }

        private string[] PresentationEventsFor(string name)
        {
            var events = new List<string>();
            foreach (var entry in _log.Events)
            {
                if (entry.StartsWith($"{name}.Show") || entry.StartsWith($"{name}.Hide") || entry.StartsWith($"{name}.Boundary"))
                    events.Add(entry);
            }

            return events.ToArray();
        }
    }
}
