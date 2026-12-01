using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Navigation.Tests.EditMode
{
    public class ScreenNavigatorSheetTests
    {
        private EventLog _log = null!;
        private FakeScreenHandler<RouteA> _handlerA = null!;
        private FakePresentation _presentationA = null!;
        private FakeScreenHandler<RouteB> _handlerB = null!;
        private FakePresentation _presentationB = null!;
        private FakeScreenHandler<RouteC> _handlerC = null!;
        private int _factoryCountA;
        private ScreenNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _handlerA = new FakeScreenHandler<RouteA>("A", _log);
            _presentationA = new FakePresentation("A", _log);
            _handlerB = new FakeScreenHandler<RouteB>("B", _log);
            _presentationB = new FakePresentation("B", _log);
            _handlerC = new FakeScreenHandler<RouteC>("C", _log);
            _factoryCountA = 0;
            _navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Sheet, LowerPresentationPolicy.Preserve, (context, cancellationToken) =>
                    {
                        _factoryCountA++;
                        return UniTask.FromResult(CreatedScreen.Create(_handlerA, _presentationA));
                    });
                    builder.Register<RouteB>(RouteEntryOperations.Sheet, LowerPresentationPolicy.Preserve, (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_handlerB, _presentationB)));
                    builder.Register<RouteC>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_handlerC)));
                    builder.Register<RouteD>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(new FakeScreenHandler<RouteD>("D", _log))));
                })
            );
        }

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static bool RunBool(UniTask<bool> task) => task.GetAwaiter().GetResult();

        private void AssertEvents(params string[] expected) => Assert.AreEqual(expected, _log.Events.ToArray());

        [Test]
        public void Register_CreatesInstanceOnce_AndStaysHidden()
        {
            var route = new RouteA();
            Run(_navigator.RegisterSheetAsync(route));

            Assert.AreEqual(1, _factoryCountA);
            Assert.AreEqual(1, _handlerA.InitializeCount);
            Assert.AreEqual(1, _handlerA.Preparations.Count);
            Assert.AreEqual(ScreenPreparationReason.NewEntry, _handlerA.Preparations[0].Reason);
            Assert.AreEqual(0, _handlerA.Activations.Count);
            Assert.IsNull(_navigator.ActiveSheet);
            Assert.AreEqual(new Route[] { route }, _navigator.Sheets.ToArray());
            AssertEvents("A.Initialize", "A.Prepare");
        }

        [Test]
        public void Show_FirstSheet_ShowsAndActivates()
        {
            var route = new RouteA();
            Run(_navigator.RegisterSheetAsync(route));
            _log.Clear();

            Run(_navigator.ShowSheetAsync(route));

            AssertEvents("A.Show", "A.Activate");
            Assert.AreSame(route, _navigator.ActiveSheet);
        }

        [Test]
        public void Switch_DeactivatesAndHidesPrevious_WithoutRecreating()
        {
            var routeA = new RouteA();
            var routeB = new RouteB();
            Run(_navigator.RegisterSheetAsync(routeA));
            Run(_navigator.RegisterSheetAsync(routeB));
            Run(_navigator.ShowSheetAsync(routeA));
            _log.Clear();

            Run(_navigator.ShowSheetAsync(routeB));

            AssertEvents("A.Deactivate", "A.Hide", "B.Show", "B.Activate");
            Assert.AreEqual(0, _handlerA.TerminateCount);
            Assert.AreEqual(1, _handlerB.InitializeCount);
            Assert.AreEqual(1, _handlerB.Preparations.Count);
            Assert.AreSame(routeB, _navigator.ActiveSheet);
        }

        [Test]
        public void Show_AlreadyActive_DoesNothing()
        {
            var route = new RouteA();
            Run(_navigator.RegisterSheetAsync(route));
            Run(_navigator.ShowSheetAsync(route));
            _log.Clear();

            Run(_navigator.ShowSheetAsync(route));

            AssertEvents();
            Assert.AreEqual(1, _handlerA.Activations.Count);
        }

        [Test]
        public void Hide_DeactivatesAndHides_ThenShowReactivatesSameInstance()
        {
            var route = new RouteA();
            Run(_navigator.RegisterSheetAsync(route));
            Run(_navigator.ShowSheetAsync(route));
            _log.Clear();

            Run(_navigator.HideSheetAsync());

            AssertEvents("A.Deactivate", "A.Hide");
            Assert.IsNull(_navigator.ActiveSheet);

            _log.Clear();
            Run(_navigator.ShowSheetAsync(route));

            AssertEvents("A.Show", "A.Activate");
            Assert.AreEqual(1, _factoryCountA, "The sheet instance is created once and reused.");
            Assert.AreEqual(1, _handlerA.InitializeCount);
            Assert.AreEqual(1, _handlerA.Preparations.Count);
            Assert.AreEqual(2, _handlerA.Activations.Count);
        }

        [Test]
        public void Show_Unregistered_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => Run(_navigator.ShowSheetAsync(new RouteA())));
        }

        [Test]
        public void Register_Twice_Throws()
        {
            Run(_navigator.RegisterSheetAsync(new RouteA()));

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.RegisterSheetAsync(new RouteA())));
        }

        [Test]
        public void Register_PushOnlyRoute_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => Run(_navigator.RegisterSheetAsync(new RouteC())));
        }

        [Test]
        public void Push_SheetOnlyRoute_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PushAsync(new RouteA())));
        }

        [Test]
        public void Back_DoesNotTraverseSheets()
        {
            var route = new RouteA();
            Run(_navigator.RegisterSheetAsync(route));
            Run(_navigator.ShowSheetAsync(route));
            Run(_navigator.PushAsync(new RouteC()));
            _log.Clear();

            Assert.IsFalse(RunBool(_navigator.TryHandleBackInputAsync()));
            Assert.IsFalse(RunBool(_navigator.TryBackAsync()));

            Assert.AreSame(route, _navigator.ActiveSheet);
            AssertEvents();
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void Back_PopsHistory_AndLeavesSheetAlone()
        {
            var route = new RouteA();
            Run(_navigator.RegisterSheetAsync(route));
            Run(_navigator.ShowSheetAsync(route));
            Run(_navigator.PushAsync(new RouteC()));
            Run(_navigator.PushAsync(new RouteD()));
            _log.Clear();

            Assert.IsTrue(RunBool(_navigator.TryHandleBackInputAsync()));

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(route, _navigator.ActiveSheet);
            Assert.AreEqual(0, _handlerA.DeactivateCount);
        }

        [Test]
        public void Unregister_ActiveSheet_HidesAndTerminates()
        {
            var route = new RouteA();
            Run(_navigator.RegisterSheetAsync(route));
            Run(_navigator.ShowSheetAsync(route));
            _log.Clear();

            Run(_navigator.UnregisterSheetAsync(route));

            AssertEvents("A.Deactivate", "A.Hide", "A.Terminate");
            Assert.IsEmpty(_navigator.Sheets);
            Assert.IsNull(_navigator.ActiveSheet);
            Assert.Throws<InvalidOperationException>(() => Run(_navigator.ShowSheetAsync(route)));
        }

        [Test]
        public void Unregister_InactiveSheet_TerminatesWithoutHide()
        {
            var route = new RouteA();
            Run(_navigator.RegisterSheetAsync(route));
            _log.Clear();

            Run(_navigator.UnregisterSheetAsync(route));

            AssertEvents("A.Terminate");
            Assert.IsEmpty(_navigator.Sheets);
        }

        [Test]
        public void Shutdown_TerminatesAllSheets()
        {
            Run(_navigator.RegisterSheetAsync(new RouteA()));
            Run(_navigator.RegisterSheetAsync(new RouteB()));
            Run(_navigator.ShowSheetAsync(new RouteA()));

            Run(_navigator.ShutdownAsync());

            Assert.AreEqual(1, _handlerA.TerminateCount);
            Assert.AreEqual(1, _handlerB.TerminateCount);
            Assert.IsEmpty(_navigator.Sheets);
            Assert.IsNull(_navigator.ActiveSheet);
        }

        [Test]
        public void Sheets_DoNotEnterHistory()
        {
            Run(_navigator.RegisterSheetAsync(new RouteA()));
            Run(_navigator.ShowSheetAsync(new RouteA()));

            Assert.AreEqual(0, _navigator.Depth);
            Assert.IsNull(_navigator.Current);
            Assert.IsEmpty(_navigator.History);
        }
    }
}
