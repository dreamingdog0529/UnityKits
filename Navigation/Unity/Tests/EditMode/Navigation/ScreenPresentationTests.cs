using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class ScreenPresentationTests
    {
        private EventLog _log = null!;

        [SetUp]
        public void SetUp() => _log = new EventLog();

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static ScreenRegistration Registration<TRoute>(Screen<TRoute> screen, IScreenPresentation? presentation = null)
            where TRoute : ScreenRoute => ScreenRegistration.FromFactory<TRoute>(_ => UniTask.FromResult(screen), _ => presentation);

        [Test]
        public void Navigator_OnlyTogglesPresentationState()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var screenB = new FakeScreen<RouteB>("B", _log, LowerScreenPolicy.KeepVisible);
            var presentationB = new FakePresentation("B", _log);
            var navigator = new ScreenNavigator(new[] { Registration(screenA, presentationA), Registration(screenB, presentationB) });
            try
            {
                Run(navigator.PushAsync(new RouteA()));
                Run(navigator.PushAsync(new RouteB()));

                Assert.AreEqual(new[] { "A.Show", "A.InputBlocked(True)" }, PresentationEventsFor("A"));
                Assert.AreEqual(new[] { "B.Show" }, PresentationEventsFor("B"));
                Assert.IsTrue(presentationA.Shown);
                Assert.IsTrue(presentationA.InputBlocked);

                Run(navigator.PopAsync());

                Assert.AreEqual(new[] { "A.Show", "A.InputBlocked(True)", "A.InputBlocked(False)" }, PresentationEventsFor("A"));
                Assert.AreEqual(new[] { "B.Show", "B.Hide" }, PresentationEventsFor("B"));
                Assert.IsTrue(presentationA.Shown);
                Assert.IsFalse(presentationA.InputBlocked);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        private string[] PresentationEventsFor(string name)
        {
            var events = new List<string>();
            foreach (var entry in _log.Events)
            {
                if (entry.StartsWith($"{name}.Show") || entry.StartsWith($"{name}.Hide") || entry.StartsWith($"{name}.InputBlocked"))
                    events.Add(entry);
            }

            return events.ToArray();
        }
    }
}
