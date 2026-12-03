using System;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace UnityKits.SceneScope.Navigation.Tests.EditMode
{
    public class ScreenNavigatorBackInputTests
    {
        private EventLog _log = null!;
        private FakeBackInputScreenHandler<RouteA> _handlerA = null!;
        private FakeBackInputScreenHandler<RouteB> _handlerB = null!;
        private FakeScreenHandler<RouteC> _handlerC = null!;
        private FakeResultHandler<ConfirmRoute, bool> _confirmHandler = null!;
        private ScreenNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _handlerA = new FakeBackInputScreenHandler<RouteA>("A", _log);
            _handlerB = new FakeBackInputScreenHandler<RouteB>("B", _log);
            _handlerC = new FakeScreenHandler<RouteC>("C", _log);
            _confirmHandler = new FakeResultHandler<ConfirmRoute, bool>("Confirm", _log);
            _navigator = new ScreenNavigator(new[] { FakeScreenDefinition.Create<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_handlerA))), FakeScreenDefinition.Create<RouteB>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_handlerB))), FakeScreenDefinition.Create<RouteC>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_handlerC))), FakeScreenDefinition.Create<ConfirmRoute>(RouteEntryOperations.Invoke, LowerPresentationPolicy.Preserve, (cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_confirmHandler))) }, NullLogger<ScreenNavigator>.Instance);
        }

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static bool RunBool(UniTask<bool> task) => task.GetAwaiter().GetResult();

        [Test]
        public void Consumed_LeavesStackUntouched()
        {
            Run(_navigator.PushAsync(new RouteA()));
            Run(_navigator.PushAsync(new RouteB()));
            _handlerB.BackInputToReturn = BackInputResult.Consumed;

            Assert.IsTrue(RunBool(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, _handlerB.BackInputCallCount);
            Assert.AreEqual(2, _navigator.Depth);
            Assert.IsInstanceOf<RouteB>(_navigator.Current);
            Assert.AreEqual(0, _handlerB.DeactivateCount);
            Assert.AreEqual(0, _handlerB.TerminateCount);
        }

        [Test]
        public void GoBack_PopsTopScreen()
        {
            Run(_navigator.PushAsync(new RouteA()));
            Run(_navigator.PushAsync(new RouteB()));
            _handlerB.BackInputToReturn = BackInputResult.GoBack;

            Assert.IsTrue(RunBool(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(1, _handlerB.BackInputCallCount);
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
            Assert.AreEqual(0, _handlerA.BackInputCallCount);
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
            _handlerA.BackInputToReturn = BackInputResult.GoBack;

            Assert.IsFalse(RunBool(_navigator.HandleBackInputAsync()));
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void InvokedScreen_AsOnlyEntry_BackDismisses()
        {
            var task = _navigator.InvokeAndResumeAfterReactivationAsync(new ConfirmRoute());
            Assert.AreEqual(UniTaskStatus.Pending, task.Status);
            Assert.AreEqual(1, _navigator.Depth);

            Assert.IsTrue(RunBool(_navigator.HandleBackInputAsync()));

            Assert.AreEqual(0, _navigator.Depth);
            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            Assert.IsFalse(task.GetAwaiter().GetResult().HasResult);
        }

        [Test]
        public void Empty_ReturnsFalse()
        {
            Assert.IsFalse(RunBool(_navigator.HandleBackInputAsync()));
        }
    }
}
