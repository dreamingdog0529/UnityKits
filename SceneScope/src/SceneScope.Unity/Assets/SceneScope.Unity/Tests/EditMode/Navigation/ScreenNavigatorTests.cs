using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace SceneScope.Navigation.Tests.EditMode
{
    public class ScreenNavigatorTests
    {
        private EventLog _log = null!;

        [SetUp]
        public void SetUp() => _log = new EventLog();

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        private void AssertEvents(params string[] expected) => Assert.AreEqual(expected, _log.Events.ToArray());

        private Func<ScreenCreationContext, CancellationToken, UniTask<CreatedScreen>> Factory<TRoute>(IScreenLifecycleHandler<TRoute> handler, IScreenPresentation? presentation = null)
            where TRoute : Route => (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(handler, presentation));

        [Test]
        public void Push_FirstScreen_RunsLifecycleInOrder()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var navigator = new ScreenNavigator(ScreenCatalog.Build(builder => builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA, presentationA))));
            var route = new RouteA();

            Run(navigator.PushAsync(route));

            AssertEvents("A.Initialize", "A.Prepare", "A.Show", "A.Activate");
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(route, navigator.Current);
            Assert.IsFalse(navigator.CanGoBack);
            Assert.IsFalse(navigator.IsTransitioning);
        }

        [Test]
        public void Push_Preserve_KeepsLowerShownWithBoundary()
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
                })
            );

            Run(navigator.PushAsync(new RouteA()));
            _log.Clear();
            Run(navigator.PushAsync(new RouteB()));

            AssertEvents("A.Deactivate", "A.Capture", "A.Boundary(True)", "B.Initialize", "B.Prepare", "B.Show", "B.Activate");
            Assert.IsTrue(presentationA.Shown);
            Assert.IsTrue(presentationA.Boundary);
            Assert.AreEqual(2, navigator.Depth);
            Assert.IsTrue(navigator.CanGoBack);
        }

        [Test]
        public void Back_RevealsRetainedScreen_WithoutPrepare()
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
                })
            );

            Run(navigator.PushAsync(new RouteA()));
            Run(navigator.PushAsync(new RouteB()));
            _log.Clear();
            Run(navigator.BackAsync());

            AssertEvents("B.Deactivate", "B.Capture", "B.Hide", "B.Terminate", "A.Boundary(False)", "A.Activate");
            Assert.AreEqual(1, handlerA.Preparations.Count);
            Assert.AreEqual(1, handlerA.InitializeCount);
            Assert.AreEqual(2, handlerA.Activations.Count);
            Assert.AreEqual(1, navigator.Depth);
        }

        [Test]
        public void Push_HideAndRetain_HidesLowerAndRetainsInstance()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA, presentationA));
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.HideAndRetain, Factory(handlerB));
                })
            );

            Run(navigator.PushAsync(new RouteA()));
            Run(navigator.PushAsync(new RouteB()));

            Assert.IsFalse(presentationA.Shown);
            Assert.AreEqual(0, handlerA.TerminateCount);

            _log.Clear();
            Run(navigator.BackAsync());

            AssertEvents("B.Deactivate", "B.Capture", "B.Terminate", "A.Show", "A.Activate");
            Assert.AreEqual(1, handlerA.InitializeCount);
            Assert.AreEqual(1, handlerA.Preparations.Count);
        }

        [Test]
        public void Back_HideAndRelease_ReconstructsWithSavedState()
        {
            var poolA = new HandlerPool<RouteA>("A", _log, () => new FakePresentation("A", _log));
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, poolA.CreateAsync);
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.HideAndRelease, Factory(handlerB));
                })
            );

            Run(navigator.PushAsync(new RouteA()));
            poolA.Created[0].StateToCapture = "stateA";
            _log.Clear();
            Run(navigator.PushAsync(new RouteB()));

            AssertEvents("A.Deactivate", "A.Capture", "A.Hide", "A.Terminate", "B.Initialize", "B.Prepare", "B.Activate");

            _log.Clear();
            Run(navigator.BackAsync());

            AssertEvents("B.Deactivate", "B.Capture", "B.Terminate", "A.Initialize", "A.Prepare", "A.Show", "A.Activate");
            Assert.AreEqual(2, poolA.Created.Count);
            Assert.AreEqual("stateA", poolA.Created[1].Preparations[0].SavedState);
            Assert.AreEqual(ScreenPreparationReason.HistoryReturn, poolA.Created[1].Preparations[0].Reason);
        }

        [Test]
        public void SingleInstance_TwoEntriesShareInstanceAndKeepSeparateStates()
        {
            var pool = new HandlerPool<ChapterRoute>("Chapter", _log);
            var navigator = new ScreenNavigator(ScreenCatalog.Build(builder => builder.Register<ChapterRoute>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, pool.CreateAsync)));
            var chapter1 = new ChapterRoute(1);
            var chapter2 = new ChapterRoute(2);

            Run(navigator.PushAsync(chapter1));
            var handler = pool.Created[0];
            handler.StateToCapture = "s1";
            _log.Clear();
            Run(navigator.PushAsync(chapter2));

            AssertEvents("Chapter.Deactivate", "Chapter.Capture", "Chapter.Prepare", "Chapter.Activate");
            Assert.AreEqual(1, pool.Created.Count);
            Assert.AreEqual(2, handler.Preparations[1].Route.Chapter);

            handler.StateToCapture = "s2";
            _log.Clear();
            Run(navigator.BackAsync());

            AssertEvents("Chapter.Deactivate", "Chapter.Capture", "Chapter.Prepare", "Chapter.Activate");
            Assert.AreEqual(0, handler.TerminateCount);
            Assert.AreEqual(1, handler.Preparations[2].Route.Chapter);
            Assert.AreEqual("s1", handler.Preparations[2].SavedState);
            Assert.AreEqual(ScreenPreparationReason.HistoryReturn, handler.Preparations[2].Reason);
        }

        [Test]
        public void MultipleInstance_EachEntryHasOwnInstance()
        {
            var pool = new HandlerPool<ChapterRoute>("Chapter", _log);
            var navigator = new ScreenNavigator(ScreenCatalog.Build(builder => builder.Register<ChapterRoute>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, ScreenInstancePolicy.Multiple, pool.CreateAsync)));

            Run(navigator.PushAsync(new ChapterRoute(1)));
            Run(navigator.PushAsync(new ChapterRoute(2)));

            Assert.AreEqual(2, pool.Created.Count);
            Assert.AreEqual(1, pool.Created[0].DeactivateCount);
            Assert.AreEqual(1, pool.Created[1].Activations.Count);

            Run(navigator.BackAsync());

            Assert.AreEqual(1, pool.Created[1].TerminateCount);
            Assert.AreEqual(1, pool.Created[0].Preparations.Count);
            Assert.AreEqual(2, pool.Created[0].Activations.Count);
        }

        [Test]
        public void Replace_SwapsTopScreen()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var presentationB = new FakePresentation("B", _log);
            var handlerC = new FakeScreenHandler<RouteC>("C", _log);
            var presentationC = new FakePresentation("C", _log);
            var routeA = new RouteA();
            var routeC = new RouteC();
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA, presentationA));
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.HideAndRetain, Factory(handlerB, presentationB));
                    builder.Register<RouteC>(RouteEntryOperations.Replace, LowerPresentationPolicy.Modal, Factory(handlerC, presentationC));
                })
            );

            Run(navigator.PushAsync(routeA));
            Run(navigator.PushAsync(new RouteB()));
            _log.Clear();
            Run(navigator.ReplaceAsync(routeC));

            AssertEvents("B.Deactivate", "B.Capture", "B.Hide", "B.Terminate", "A.Show", "A.Boundary(True)", "C.Initialize", "C.Prepare", "C.Show", "C.Activate");
            Assert.AreEqual(2, navigator.Depth);
            Assert.AreEqual(new Route[] { routeA, routeC }, navigator.History);
            Assert.AreEqual(0, handlerA.TerminateCount);
        }

        [Test]
        public void Reset_TerminatesAllTopDown()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var presentationB = new FakePresentation("B", _log);
            var handlerC = new FakeScreenHandler<RouteC>("C", _log);
            var presentationC = new FakePresentation("C", _log);
            var handlerD = new FakeScreenHandler<RouteD>("D", _log);
            var presentationD = new FakePresentation("D", _log);
            var routeD = new RouteD();
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA, presentationA));
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.HideAndRetain, Factory(handlerB, presentationB));
                    builder.Register<RouteC>(RouteEntryOperations.Push, LowerPresentationPolicy.HideAndRetain, Factory(handlerC, presentationC));
                    builder.Register<RouteD>(RouteEntryOperations.Reset, LowerPresentationPolicy.Preserve, Factory(handlerD, presentationD));
                })
            );

            Run(navigator.PushAsync(new RouteA()));
            Run(navigator.PushAsync(new RouteB()));
            Run(navigator.PushAsync(new RouteC()));
            _log.Clear();
            Run(navigator.ResetAsync(routeD));

            AssertEvents("C.Deactivate", "C.Capture", "C.Hide", "C.Terminate", "B.Terminate", "A.Terminate", "D.Initialize", "D.Prepare", "D.Show", "D.Activate");
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(routeD, navigator.Current);
        }

        [Test]
        public void Reload_RecreatesTopInstance()
        {
            var pool = new HandlerPool<RouteA>("A", _log);
            var navigator = new ScreenNavigator(ScreenCatalog.Build(builder => builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, pool.CreateAsync)));

            Run(navigator.PushAsync(new RouteA()));
            _log.Clear();
            Run(navigator.ReloadAsync());

            AssertEvents("A.Deactivate", "A.Terminate", "A.Initialize", "A.Prepare", "A.Activate");
            Assert.AreEqual(2, pool.Created.Count);
            Assert.AreEqual(1, pool.Created[0].TerminateCount);
            Assert.AreEqual(ScreenPreparationReason.Reload, pool.Created[1].Preparations[0].Reason);
            Assert.IsNull(pool.Created[1].Preparations[0].SavedState);
            Assert.AreEqual(1, navigator.Depth);
        }

        [Test]
        public void Back_SingleEntry_TryBackReturnsFalseAndBackThrows()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var navigator = new ScreenNavigator(ScreenCatalog.Build(builder => builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA))));

            Run(navigator.PushAsync(new RouteA()));

            Assert.IsFalse(Run(navigator.TryBackAsync()));
            Assert.Throws<InvalidOperationException>(() => Run(navigator.BackAsync()));
            Assert.AreEqual(1, navigator.Depth);
        }

        [Test]
        public void NavigationFromLifecycleCallback_Throws()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var handlerC = new FakeScreenHandler<RouteC>("C", _log);
            Exception? caught = null;
            handlerB.OnActivate = context =>
            {
                try
                {
                    context.Navigation.PushAsync(new RouteC()).GetAwaiter().GetResult();
                }
                catch (Exception exception)
                {
                    caught = exception;
                }

                return UniTask.CompletedTask;
            };
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA));
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerB));
                    builder.Register<RouteC>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerC));
                })
            );

            Run(navigator.PushAsync(new RouteA()));
            Run(navigator.PushAsync(new RouteB()));

            Assert.IsInstanceOf<InvalidOperationException>(caught);
            Assert.AreEqual(2, navigator.Depth);
            Assert.AreEqual(0, handlerC.Activations.Count);
        }

        [Test]
        public void PostPush_FromLifecycleCallback_RunsAfterCurrentTransition()
        {
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var handlerC = new FakeScreenHandler<RouteC>("C", _log);
            var routeC = new RouteC();
            handlerB.OnActivate = context =>
            {
                context.Navigation.PostPush(routeC);
                return UniTask.CompletedTask;
            };
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerB));
                    builder.Register<RouteC>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerC));
                })
            );

            Run(navigator.PushAsync(new RouteB()));

            AssertEvents("B.Initialize", "B.Prepare", "B.Activate", "B.Deactivate", "B.Capture", "C.Initialize", "C.Prepare", "C.Activate");
            Assert.AreEqual(2, navigator.Depth);
            Assert.AreSame(routeC, navigator.Current);
        }

        [Test]
        public void PostReplace_FromLifecycleCallback_RunsAfterCurrentTransition()
        {
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var handlerC = new FakeScreenHandler<RouteC>("C", _log);
            var routeC = new RouteC();
            handlerB.OnActivate = context =>
            {
                context.Navigation.PostReplace(routeC);
                return UniTask.CompletedTask;
            };
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerB));
                    builder.Register<RouteC>(RouteEntryOperations.Replace, LowerPresentationPolicy.Preserve, Factory(handlerC));
                })
            );

            Run(navigator.PushAsync(new RouteB()));

            AssertEvents("B.Initialize", "B.Prepare", "B.Activate", "B.Deactivate", "B.Capture", "B.Terminate", "C.Initialize", "C.Prepare", "C.Activate");
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(routeC, navigator.Current);
        }

        [Test]
        public void PostReset_FromLifecycleCallback_RunsAfterCurrentTransition()
        {
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var handlerC = new FakeScreenHandler<RouteC>("C", _log);
            var routeC = new RouteC();
            handlerB.OnActivate = context =>
            {
                context.Navigation.PostReset(routeC);
                return UniTask.CompletedTask;
            };
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerB));
                    builder.Register<RouteC>(RouteEntryOperations.Reset, LowerPresentationPolicy.Preserve, Factory(handlerC));
                })
            );

            Run(navigator.PushAsync(new RouteB()));

            AssertEvents("B.Initialize", "B.Prepare", "B.Activate", "B.Deactivate", "B.Capture", "B.Terminate", "C.Initialize", "C.Prepare", "C.Activate");
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(routeC, navigator.Current);
        }

        [Test]
        public void PostBack_FromLifecycleCallback_RunsAfterCurrentTransition()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var routeA = new RouteA();
            handlerB.OnActivate = context =>
            {
                context.Navigation.PostBack();
                return UniTask.CompletedTask;
            };
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA));
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerB));
                })
            );

            Run(navigator.PushAsync(routeA));
            _log.Clear();
            Run(navigator.PushAsync(new RouteB()));

            AssertEvents("A.Deactivate", "A.Capture", "B.Initialize", "B.Prepare", "B.Activate", "B.Deactivate", "B.Capture", "B.Terminate", "A.Activate");
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(routeA, navigator.Current);
            Assert.AreEqual(2, handlerA.Activations.Count);
        }

        [Test]
        public void Push_WhenLifecycleCallbackThrows_AppliedStateRemains()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var routeB = new RouteB();
            handlerB.OnActivate = context => throw new InvalidOperationException("activate failed (injected)");
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA));
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerB));
                })
            );

            Run(navigator.PushAsync(new RouteA()));

            var exception = Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(routeB)));

            Assert.AreEqual("activate failed (injected)", exception.Message);
            Assert.AreEqual(2, navigator.Depth);
            Assert.AreSame(routeB, navigator.Current);
            Assert.AreEqual(1, handlerB.Activations.Count);
            Assert.IsFalse(navigator.IsTransitioning);
        }

        [Test]
        public void Push_Modal_AlwaysKeepsBoundaryOnLowerScreen()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var presentationB = new FakePresentation("B", _log);
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA, presentationA));
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.Modal, Factory(handlerB, presentationB));
                })
            );

            Run(navigator.PushAsync(new RouteA()));
            _log.Clear();
            Run(navigator.PushAsync(new RouteB()));

            AssertEvents("A.Deactivate", "A.Capture", "A.Boundary(True)", "B.Initialize", "B.Prepare", "B.Show", "B.Activate");
            Assert.IsTrue(presentationA.Shown);
            Assert.IsTrue(presentationA.Boundary);
            Assert.AreEqual(0, handlerA.TerminateCount);
            Assert.AreEqual(2, navigator.Depth);

            _log.Clear();
            Run(navigator.BackAsync());

            AssertEvents("B.Deactivate", "B.Capture", "B.Hide", "B.Terminate", "A.Boundary(False)", "A.Activate");
            Assert.IsTrue(presentationA.Shown);
            Assert.IsFalse(presentationA.Boundary);
            Assert.AreEqual(1, handlerA.InitializeCount);
            Assert.AreEqual(1, navigator.Depth);
        }

        [Test]
        public void CreationAndInitialization_ReceiveSameLifetime()
        {
            var handler = new LifetimeRecordingHandler();
            ScreenLifetime? creationLifetime = null;
            var navigator = new ScreenNavigator(ScreenCatalog.Build(builder => builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (context, cancellationToken) =>
                    {
                        creationLifetime = context.Lifetime;
                        return UniTask.FromResult(CreatedScreen.Create(handler));
                    })));

            Run(navigator.PushAsync(new RouteA()));

            Assert.NotNull(creationLifetime);
            Assert.AreSame(creationLifetime, handler.InitializationLifetime);
        }

        [Test]
        public void Reload_PrepareReceivesNullSavedState()
        {
            var pool = new HandlerPool<RouteA>("A", _log);
            var navigator = new ScreenNavigator(ScreenCatalog.Build(builder => builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, pool.CreateAsync)));

            Run(navigator.PushAsync(new RouteA()));
            pool.Created[0].StateToCapture = "stateA";
            _log.Clear();
            Run(navigator.ReloadAsync());

            AssertEvents("A.Deactivate", "A.Terminate", "A.Initialize", "A.Prepare", "A.Activate");
            Assert.AreEqual(2, pool.Created.Count);
            Assert.AreEqual(ScreenPreparationReason.Reload, pool.Created[1].Preparations[0].Reason);
            Assert.IsNull(pool.Created[1].Preparations[0].SavedState);
        }

        [Test]
        public void Dispose_RunsLifetimeDisposalAfterTerminationCallback()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var navigator = new ScreenNavigator(ScreenCatalog.Build(builder => builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (context, cancellationToken) =>
                    {
                        context.Lifetime.Register(new LoggingDisposable("Owned", _log));
                        return UniTask.FromResult(CreatedScreen.Create(handlerA));
                    })));

            Run(navigator.PushAsync(new RouteA()));
            _log.Clear();
            Run(navigator.ShutdownAsync());

            AssertEvents("A.Deactivate", "A.Capture", "A.Terminate", "Owned.Dispose");
        }

        [Test]
        public void Shutdown_TerminatesEverythingTopDown()
        {
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var presentationA = new FakePresentation("A", _log);
            var handlerB = new FakeScreenHandler<RouteB>("B", _log);
            var presentationB = new FakePresentation("B", _log);
            var navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA, presentationA));
                    builder.Register<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.HideAndRetain, Factory(handlerB, presentationB));
                })
            );

            Run(navigator.PushAsync(new RouteA()));
            Run(navigator.PushAsync(new RouteB()));
            _log.Clear();
            Run(navigator.ShutdownAsync());

            AssertEvents("B.Deactivate", "B.Capture", "B.Hide", "B.Terminate", "A.Terminate");
            Assert.AreEqual(0, navigator.Depth);
            Assert.Throws<ObjectDisposedException>(() => Run(navigator.PushAsync(new RouteA())));
        }

        [Test]
        public void Logger_ReceivesTransitionRecord()
        {
            var logger = new ListLogger<ScreenNavigator>();
            var handlerA = new FakeScreenHandler<RouteA>("A", _log);
            var navigator = new ScreenNavigator(ScreenCatalog.Build(builder => builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, Factory(handlerA))), logger);

            Run(navigator.PushAsync(new RouteA()));

            Assert.IsTrue(logger.Messages.Exists(message => message.Contains("Push")));
        }

        private sealed class LifetimeRecordingHandler : IScreenLifecycleHandler<RouteA>
        {
            public ScreenLifetime? InitializationLifetime { get; private set; }

            public UniTask InitializeAsync(ScreenInitializationContext context, CancellationToken cancellationToken)
            {
                InitializationLifetime = context.Lifetime;
                return UniTask.CompletedTask;
            }

            public UniTask TerminateAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask PrepareAsync(RouteA route, ScreenPreparationContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask ActivateAsync(RouteA route, ScreenActivityContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public UniTask DeactivateAsync(CancellationToken cancellationToken) => UniTask.CompletedTask;
        }

        private sealed class LoggingDisposable : IDisposable
        {
            private readonly string _name;
            private readonly EventLog _log;

            public LoggingDisposable(string name, EventLog log)
            {
                _name = name;
                _log = log;
            }

            public void Dispose() => _log.Add($"{_name}.Dispose");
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
