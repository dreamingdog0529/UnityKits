using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;

namespace UnityKits.SceneScope.Tests.EditMode
{
    public class ScreenNavigatorTests
    {
        private EventLog _log = null!;

        [SetUp]
        public void SetUp() => _log = new EventLog();

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        private void AssertEvents(params string[] expected) => Assert.AreEqual(expected, _log.Events.ToArray());

        private static ScreenRegistration Registration<TRoute>(Screen<TRoute> screen, IScreenPresentation? presentation = null, Action<Screen<TRoute>>? teardown = null)
            where TRoute : ScreenRoute => ScreenRegistration.FromFactory<TRoute>(_ => UniTask.FromResult(screen), _ => presentation, teardown);

        [Test]
        public void Push_FirstScreen_RunsLifecycleInOrder()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var navigator = new ScreenNavigator(new[] { Registration(screenA, presentationA) });
            var route = new RouteA();
            try
            {
                Run(navigator.PushAsync(route));

                AssertEvents("A.Enter", "A.Show", "A.Activate");
                Assert.AreEqual(1, navigator.Depth);
                Assert.AreSame(route, navigator.Current);
                Assert.AreSame(route, screenA.BoundRoute);
                Assert.AreSame(navigator, screenA.BoundNavigator);
                Assert.IsFalse(navigator.IsTransitioning.CurrentValue);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void Push_KeepVisible_KeepsLowerShownWithInputBlocked()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var screenB = new FakeScreen<RouteB>("B", _log, LowerScreenPolicy.KeepVisible);
            var presentationB = new FakePresentation("B", _log);
            var navigator = new ScreenNavigator(new[] { Registration(screenA, presentationA), Registration(screenB, presentationB) });
            try
            {
                Run(navigator.PushAsync(new RouteA()));
                _log.Clear();
                Run(navigator.PushAsync(new RouteB()));

                AssertEvents("A.Deactivate", "A.Capture", "A.InputBlocked(True)", "B.Enter", "B.Show", "B.Activate");
                Assert.IsTrue(presentationA.Shown);
                Assert.IsTrue(presentationA.InputBlocked);
                Assert.AreEqual(2, navigator.Depth);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void Pop_RevealsRetainedScreen_WithoutReEntering()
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
                _log.Clear();
                Run(navigator.PopAsync());

                AssertEvents("B.Deactivate", "B.Hide", "B.Exit", "A.InputBlocked(False)", "A.Activate");
                Assert.AreEqual(1, screenA.Entries.Count);
                Assert.AreEqual(2, screenA.ActivateCount);
                Assert.AreEqual(1, navigator.Depth);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void Push_Hide_HidesLowerAndRetainsInstance()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var screenB = new FakeScreen<RouteB>("B", _log, LowerScreenPolicy.Hide);
            var navigator = new ScreenNavigator(new[] { Registration(screenA, presentationA), Registration(screenB) });
            try
            {
                Run(navigator.PushAsync(new RouteA()));
                Run(navigator.PushAsync(new RouteB()));

                Assert.IsFalse(presentationA.Shown);
                Assert.AreEqual(0, screenA.ExitCount);

                _log.Clear();
                Run(navigator.PopAsync());

                AssertEvents("B.Deactivate", "B.Exit", "A.Show", "A.Activate");
                Assert.AreEqual(1, screenA.Entries.Count);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void Pop_Release_ReconstructsWithRestoredState()
        {
            var poolA = new ScreenPool<RouteA>("A", _log, presentationFactory: () => new FakePresentation("A", _log));
            var screenB = new FakeScreen<RouteB>("B", _log, LowerScreenPolicy.Release);
            var navigator = new ScreenNavigator(new[] { poolA.CreateRegistration(), Registration(screenB) });
            try
            {
                Run(navigator.PushAsync(new RouteA()));
                poolA.Created[0].StateToCapture = "stateA";
                _log.Clear();
                Run(navigator.PushAsync(new RouteB()));

                AssertEvents("A.Deactivate", "A.Capture", "A.Hide", "A.Exit", "B.Enter", "B.Activate");

                _log.Clear();
                Run(navigator.PopAsync());

                AssertEvents("B.Deactivate", "B.Exit", "A.Enter", "A.Show", "A.Activate");
                Assert.AreEqual(2, poolA.Created.Count);
                Assert.AreEqual("stateA", poolA.Created[1].Entries[0].RestoredState);
                Assert.IsTrue(poolA.Created[1].Entries[0].IsHistoryReturn);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void PushSameRouteTwice_EachEntryHasOwnInstance()
        {
            var pool = new ScreenPool<ChapterRoute>("Chapter", _log);
            var navigator = new ScreenNavigator(new[] { pool.CreateRegistration() });
            try
            {
                Run(navigator.PushAsync(new ChapterRoute(1)));
                Run(navigator.PushAsync(new ChapterRoute(2)));

                Assert.AreEqual(2, pool.Created.Count);
                Assert.AreEqual(1, pool.Created[0].DeactivateCount);
                Assert.AreEqual(1, pool.Created[1].ActivateCount);
                Assert.AreEqual(1, pool.Created[0].BoundRoute.Chapter);
                Assert.AreEqual(2, pool.Created[1].BoundRoute.Chapter);

                Run(navigator.PopAsync());

                Assert.AreEqual(1, pool.Created[1].ExitCount);
                Assert.AreEqual(1, pool.Created[0].Entries.Count);
                Assert.AreEqual(2, pool.Created[0].ActivateCount);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void Replace_SwapsTopScreenAndReappliesLowerPolicy()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var screenB = new FakeScreen<RouteB>("B", _log, LowerScreenPolicy.Hide);
            var presentationB = new FakePresentation("B", _log);
            var screenC = new FakeScreen<RouteC>("C", _log, LowerScreenPolicy.KeepVisible);
            var presentationC = new FakePresentation("C", _log);
            var routeA = new RouteA();
            var routeC = new RouteC();
            var navigator = new ScreenNavigator(new[] { Registration(screenA, presentationA), Registration(screenB, presentationB), Registration(screenC, presentationC) });
            try
            {
                Run(navigator.PushAsync(routeA));
                Run(navigator.PushAsync(new RouteB()));
                _log.Clear();
                Run(navigator.ReplaceAsync(routeC));

                AssertEvents("B.Deactivate", "B.Hide", "B.Exit", "A.Show", "A.InputBlocked(True)", "C.Enter", "C.Show", "C.Activate");
                Assert.AreEqual(2, navigator.Depth);
                Assert.AreEqual(new ScreenRoute[] { routeA, routeC }, navigator.History);
                Assert.AreEqual(0, screenA.ExitCount);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void ResetTo_ExitsAllTopDown()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var screenB = new FakeScreen<RouteB>("B", _log, LowerScreenPolicy.Hide);
            var presentationB = new FakePresentation("B", _log);
            var screenC = new FakeScreen<RouteC>("C", _log, LowerScreenPolicy.Hide);
            var presentationC = new FakePresentation("C", _log);
            var screenD = new FakeScreen<RouteD>("D", _log, LowerScreenPolicy.KeepVisible);
            var presentationD = new FakePresentation("D", _log);
            var routeD = new RouteD();
            var navigator = new ScreenNavigator(new[] { Registration(screenA, presentationA), Registration(screenB, presentationB), Registration(screenC, presentationC), Registration(screenD, presentationD) });
            try
            {
                Run(navigator.PushAsync(new RouteA()));
                Run(navigator.PushAsync(new RouteB()));
                Run(navigator.PushAsync(new RouteC()));
                _log.Clear();
                Run(navigator.ResetToAsync(routeD));

                AssertEvents("C.Deactivate", "C.Hide", "C.Exit", "B.Exit", "A.Exit", "D.Enter", "D.Show", "D.Activate");
                Assert.AreEqual(1, navigator.Depth);
                Assert.AreSame(routeD, navigator.Current);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void ClearHistory_DropsLowerEntriesAndKeepsTop()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var screenB = new FakeScreen<RouteB>("B", _log, LowerScreenPolicy.KeepVisible);
            var presentationB = new FakePresentation("B", _log);
            var routeB = new RouteB();
            var navigator = new ScreenNavigator(new[] { Registration(screenA, presentationA), Registration(screenB, presentationB) });
            try
            {
                Run(navigator.PushAsync(new RouteA()));
                Run(navigator.PushAsync(routeB));
                _log.Clear();
                Run(navigator.ClearHistoryAsync());

                AssertEvents("A.Hide", "A.Exit");
                Assert.AreEqual(1, navigator.Depth);
                Assert.AreSame(routeB, navigator.Current);
                Assert.AreEqual(0, screenB.DeactivateCount);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void Pop_SingleEntry_TryPopReturnsFalseAndPopThrows()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var navigator = new ScreenNavigator(new[] { Registration(screenA) });
            try
            {
                Run(navigator.PushAsync(new RouteA()));

                Assert.IsFalse(Run(navigator.TryPopAsync()));
                Assert.Throws<InvalidOperationException>(() => Run(navigator.PopAsync()));
                Assert.AreEqual(1, navigator.Depth);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void NavigationFromLifecycleCallback_ThrowsInvalidOperationException()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var screenB = new FakeScreen<RouteB>("B", _log);
            var screenC = new FakeScreen<RouteC>("C", _log);
            Exception? caught = null;
            screenB.OnActivate = nav =>
            {
                try
                {
                    nav.PushAsync(new RouteC()).GetAwaiter().GetResult();
                }
                catch (Exception exception)
                {
                    caught = exception;
                }

                return UniTask.CompletedTask;
            };
            var navigator = new ScreenNavigator(new[] { Registration(screenA), Registration(screenB), Registration(screenC) });
            try
            {
                Run(navigator.PushAsync(new RouteA()));
                Run(navigator.PushAsync(new RouteB()));

                Assert.IsInstanceOf<InvalidOperationException>(caught);
                Assert.AreEqual(2, navigator.Depth);
                Assert.AreEqual(0, screenC.ActivateCount);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void Push_WhenLifecycleCallbackThrows_AppliedStateRemainsAndTransitionEnds()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var screenB = new FakeScreen<RouteB>("B", _log);
            var routeB = new RouteB();
            screenB.OnActivate = _ => throw new InvalidOperationException("activate failed (injected)");
            var navigator = new ScreenNavigator(new[] { Registration(screenA), Registration(screenB) });
            try
            {
                Run(navigator.PushAsync(new RouteA()));

                var exception = Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(routeB)));

                Assert.AreEqual("activate failed (injected)", exception!.Message);
                Assert.AreEqual(2, navigator.Depth);
                Assert.AreSame(routeB, navigator.Current);
                Assert.AreEqual(1, screenB.ActivateCount);
                Assert.IsFalse(navigator.IsTransitioning.CurrentValue);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void IsTransitioning_ReactivePropertyPublishesChanges()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var navigator = new ScreenNavigator(new[] { Registration(screenA) });
            var observed = new List<bool>();
            try
            {
                using var subscription = navigator.IsTransitioning.Subscribe(value => observed.Add(value));

                Run(navigator.PushAsync(new RouteA()));

                Assert.AreEqual(new[] { false, true, false }, observed);
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void DisposeAsync_RunsTeardownAfterExitCallback()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var navigator = new ScreenNavigator(new[] { Registration(screenA, null, _ => _log.Add("Owned.Teardown")) });

            Run(navigator.PushAsync(new RouteA()));
            _log.Clear();
            Run(navigator.DisposeAsync());

            AssertEvents("A.Deactivate", "A.Exit", "Owned.Teardown");
        }

        [Test]
        public void DisposeAsync_ExitsEverythingTopDownAndRejectsFurtherOperations()
        {
            var screenA = new FakeScreen<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var screenB = new FakeScreen<RouteB>("B", _log, LowerScreenPolicy.Hide);
            var presentationB = new FakePresentation("B", _log);
            var navigator = new ScreenNavigator(new[] { Registration(screenA, presentationA), Registration(screenB, presentationB) });

            Run(navigator.PushAsync(new RouteA()));
            Run(navigator.PushAsync(new RouteB()));
            _log.Clear();
            Run(navigator.DisposeAsync());

            AssertEvents("B.Deactivate", "B.Hide", "B.Exit", "A.Exit");
            Assert.AreEqual(0, navigator.Depth);
            Assert.Throws<ObjectDisposedException>(() => Run(navigator.PushAsync(new RouteA())));
            Assert.DoesNotThrow(() => Run(navigator.DisposeAsync()));
        }

        [Test]
        public void Logger_ReceivesTransitionRecord()
        {
            var logger = new ListLogger<ScreenNavigator>();
            var screenA = new FakeScreen<RouteA>("A", _log);
            var navigator = new ScreenNavigator(new[] { Registration(screenA) }, logger);
            try
            {
                Run(navigator.PushAsync(new RouteA()));

                Assert.IsTrue(logger.Messages.Exists(message => message.Contains("Push")));
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        private sealed class ListLogger<T> : ILogger<T>
        {
            public List<string> Messages { get; } = new();

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new();

                public void Dispose() { }
            }
        }
    }
}
