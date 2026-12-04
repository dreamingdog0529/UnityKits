using System;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.SceneScope.Tests.EditMode
{
    public class ScreenRegistrationTests
    {
        private EventLog _log = null!;
        private FakeScreen<RouteA> _screenA = null!;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _screenA = new FakeScreen<RouteA>("A", _log);
        }

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private ScreenRegistration RegistrationA() => ScreenRegistration.FromFactory<RouteA>(_ => UniTask.FromResult<Screen<RouteA>>(_screenA));

        [Test]
        public void Constructor_DuplicateRoute_ThrowsInvalidOperationException()
        {
            Assert.Throws<InvalidOperationException>(() => new ScreenNavigator(new[] { RegistrationA(), RegistrationA() }));
        }

        [Test]
        public void ScreenDefaults_KeepVisibleLowerPolicy()
        {
            var screen = new MinimalScreen();

            Assert.AreEqual(LowerScreenPolicy.KeepVisible, screen.LowerScreenPolicy);
            Assert.AreEqual(BackInputResult.GoBack, screen.HandleBackInputAsync(default).GetAwaiter().GetResult());
            Assert.IsNull(screen.CaptureState());
        }

        [Test]
        public void FromFactory_SetsRouteType()
        {
            var registration = RegistrationA();

            Assert.AreEqual(typeof(RouteA), registration.RouteType);
        }

        [Test]
        public void FromFactory_NullFactory_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => ScreenRegistration.FromFactory<RouteA>(null!));
        }

        [Test]
        public void FromScope_NullTemplate_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => ScreenRegistration.FromScope(null!));
        }

        [Test]
        public void Push_UnregisteredRoute_ThrowsInvalidOperationException()
        {
            var navigator = new ScreenNavigator(Array.Empty<ScreenRegistration>());
            try
            {
                Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(new RouteA())));
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        [Test]
        public void PushReplaceReset_ResultRoute_ThrowsArgumentException()
        {
            var confirmScreen = new FakeResultScreen<ConfirmRoute, bool>("Confirm", _log);
            var navigator = new ScreenNavigator(new[] { ScreenRegistration.FromFactory<ConfirmRoute>(_ => UniTask.FromResult<Screen<ConfirmRoute>>(confirmScreen)) });
            try
            {
                Assert.Throws<ArgumentException>(() => Run(navigator.PushAsync(new ConfirmRoute())));
                Assert.Throws<ArgumentException>(() => Run(navigator.ReplaceAsync(new ConfirmRoute())));
                Assert.Throws<ArgumentException>(() => Run(navigator.ResetToAsync(new ConfirmRoute())));
            }
            finally
            {
                Run(navigator.DisposeAsync());
            }
        }

        private sealed class MinimalScreen : Screen<RouteA> { }
    }
}
