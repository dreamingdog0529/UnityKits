using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.SceneScope.Tests.EditMode
{
    public class ScreenNavigatorBackInputTests
    {
        private EventLog _log = null!;
        private FakeBackInputScreen<RouteA> _screenA = null!;
        private FakeBackInputScreen<RouteB> _screenB = null!;
        private FakeScreen<RouteC> _screenC = null!;
        private FakeResultScreen<ConfirmRoute, bool> _confirmScreen = null!;
        private ScreenNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _screenA = new FakeBackInputScreen<RouteA>("A", _log);
            _screenB = new FakeBackInputScreen<RouteB>("B", _log);
            _screenC = new FakeScreen<RouteC>("C", _log);
            _confirmScreen = new FakeResultScreen<ConfirmRoute, bool>("Confirm", _log);
            _navigator = new ScreenNavigator(new[] { ScreenRegistration.FromFactory<RouteA>(_ => UniTask.FromResult<Screen<RouteA>>(_screenA)), ScreenRegistration.FromFactory<RouteB>(_ => UniTask.FromResult<Screen<RouteB>>(_screenB)), ScreenRegistration.FromFactory<RouteC>(_ => UniTask.FromResult<Screen<RouteC>>(_screenC)), ScreenRegistration.FromFactory<ConfirmRoute>(_ => UniTask.FromResult<Screen<ConfirmRoute>>(_confirmScreen)) });
        }

        [TearDown]
        public void TearDown() => Run(_navigator.DisposeAsync());

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static bool RunBool(UniTask<bool> task) => task.GetAwaiter().GetResult();

        [Test]
        public void Consumed_LeavesStackUntouched()
        {
            Run(_navigator.PushAsync(new RouteA()));
            Run(_navigator.PushAsync(new RouteB()));
            _screenB.BackInputToReturn = BackInputResult.Consumed;

            Assert.IsTrue(RunBool(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, _screenB.BackInputCallCount);
            Assert.AreEqual(2, _navigator.Depth);
            Assert.IsInstanceOf<RouteB>(_navigator.Current);
            Assert.AreEqual(0, _screenB.DeactivateCount);
            Assert.AreEqual(0, _screenB.ExitCount);
        }

        [Test]
        public void GoBack_PopsTopScreen()
        {
            Run(_navigator.PushAsync(new RouteA()));
            Run(_navigator.PushAsync(new RouteB()));
            _screenB.BackInputToReturn = BackInputResult.GoBack;

            Assert.IsTrue(RunBool(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, _screenB.BackInputCallCount);
            Assert.AreEqual(1, _navigator.Depth);
            Assert.IsInstanceOf<RouteA>(_navigator.Current);
        }

        [Test]
        public void NoOverride_PopsTopScreenWithoutAskingBelow()
        {
            Run(_navigator.PushAsync(new RouteA()));
            Run(_navigator.PushAsync(new RouteC()));

            Assert.IsTrue(RunBool(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, _navigator.Depth);
            Assert.IsInstanceOf<RouteA>(_navigator.Current);
            Assert.AreEqual(0, _screenA.BackInputCallCount);
        }

        [Test]
        public void SinglePlainScreen_ReturnsFalse()
        {
            Run(_navigator.PushAsync(new RouteC()));

            Assert.IsFalse(RunBool(_navigator.HandleBackInputAsync()));
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void SingleScreen_GoBackAnswer_ReturnsFalse()
        {
            Run(_navigator.PushAsync(new RouteA()));
            _screenA.BackInputToReturn = BackInputResult.GoBack;

            Assert.IsFalse(RunBool(_navigator.HandleBackInputAsync()));
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void CalledScreen_AsOnlyEntry_BackDismisses()
        {
            var task = _navigator.CallAsync(new ConfirmRoute());
            Assert.AreEqual(UniTaskStatus.Pending, task.Status);
            Assert.AreEqual(1, _navigator.Depth);

            Assert.IsTrue(RunBool(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(0, _navigator.Depth);
            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            Assert.IsFalse(task.GetAwaiter().GetResult().HasValue);
        }

        [Test]
        public void Empty_ReturnsFalse()
        {
            Assert.IsFalse(RunBool(_navigator.HandleBackInputAsync()));
        }
    }
}
