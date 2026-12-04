using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class ScreenNavigatorCallTests
    {
        private EventLog _log = null!;
        private FakeScreen<RouteA> _screenA = null!;
        private FakePresentation _presentationA = null!;
        private FakeResultScreen<ConfirmRoute, bool> _confirmScreen = null!;
        private FakePresentation _confirmPresentation = null!;
        private ScreenNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _screenA = new FakeScreen<RouteA>("A", _log);
            _presentationA = new FakePresentation("A", _log);
            _confirmScreen = new FakeResultScreen<ConfirmRoute, bool>("Confirm", _log);
            _confirmPresentation = new FakePresentation("Confirm", _log);
            _navigator = new ScreenNavigator(new[] { ScreenRegistration.FromFactory<RouteA>(_ => UniTask.FromResult<Screen<RouteA>>(_screenA), _ => _presentationA), ScreenRegistration.FromFactory<ConfirmRoute>(_ => UniTask.FromResult<Screen<ConfirmRoute>>(_confirmScreen), _ => _confirmPresentation), ScreenRegistration.FromFactory<RouteB>(_ => UniTask.FromResult<Screen<RouteB>>(new FakeScreen<RouteB>("B", _log))) });

            Run(_navigator.PushAsync(new RouteA()));
            _log.Clear();
        }

        [TearDown]
        public void TearDown() => Run(_navigator.DisposeAsync());

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        private void AssertEvents(params string[] expected) => Assert.AreEqual(expected, _log.Events.ToArray());

        [Test]
        public void CallAsync_Complete_ReturnsResultAfterCallerReactivated()
        {
            var task = _navigator.CallAsync(new ConfirmRoute());

            Assert.AreEqual(UniTaskStatus.Pending, task.Status);
            Assert.AreEqual(1, _screenA.DeactivateCount);
            Assert.IsFalse(_confirmScreen.IsCallCompleted);

            _log.Clear();
            _confirmScreen.SubmitResult(true);

            AssertEvents("Confirm.Deactivate", "Confirm.Hide", "Confirm.Exit", "A.InputBlocked(False)", "A.Activate");
            Assert.IsTrue(_confirmScreen.IsCallCompleted);
            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            var result = Run(task);
            Assert.IsTrue(result.HasValue);
            Assert.IsTrue(result.Value);
            Assert.IsTrue(result.TryGetValue(out var value));
            Assert.IsTrue(value);
            Assert.IsTrue(result.GetValueOrDefault(false));
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void CallAsync_Dismiss_DeliversNoResult()
        {
            var task = _navigator.CallAsync(new ConfirmRoute());

            _confirmScreen.DismissCall();

            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            var result = Run(task);
            Assert.IsFalse(result.HasValue);
            Assert.IsFalse(result.TryGetValue(out _));
            Assert.IsFalse(result.GetValueOrDefault(false));
            Assert.IsTrue(result.GetValueOrDefault(true));
            Assert.Catch<InvalidOperationException>(() =>
            {
                var _ = result.Value;
            });
            Assert.AreEqual(2, _screenA.ActivateCount);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void CallAsync_PopOverPopup_DeliversNoResult()
        {
            var task = _navigator.CallAsync(new ConfirmRoute());

            Run(_navigator.PopAsync());

            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            Assert.IsFalse(Run(task).HasValue);
            Assert.AreEqual(1, _confirmScreen.ExitCount);
            Assert.AreEqual(2, _screenA.ActivateCount);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void CallAsync_CallerCancellation_ClosesPopupAndThrowsOperationCanceled()
        {
            using var cts = new CancellationTokenSource();
            var task = _navigator.CallAsync(new ConfirmRoute(), cts.Token);

            cts.Cancel();

            Assert.Catch<OperationCanceledException>(() => Run(task));
            Assert.AreEqual(1, _confirmScreen.ExitCount);
            Assert.AreEqual(2, _screenA.ActivateCount);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void CallAsync_NoResult_WaitsForClosure()
        {
            var task = _navigator.CallAsync(new RouteB());

            Assert.AreEqual(UniTaskStatus.Pending, task.Status);

            Run(_navigator.PopAsync());

            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            Run(task);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void CallAsync_CompleteInsideActivate_CompletesAndReactivatesCaller()
        {
            _confirmScreen.OnActivate = screen => screen.SubmitResult(true);

            var result = Run(_navigator.CallAsync(new ConfirmRoute()));

            Assert.IsTrue(result.HasValue);
            Assert.IsTrue(result.Value);
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreEqual(2, _screenA.ActivateCount);
        }

        [Test]
        public void DisposeAsync_DeliversNoResultToPendingCall()
        {
            var task = _navigator.CallAsync(new ConfirmRoute());

            Run(_navigator.DisposeAsync());

            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            Assert.IsFalse(Run(task).HasValue);
            Assert.AreEqual(0, _navigator.Depth);
        }
    }
}
