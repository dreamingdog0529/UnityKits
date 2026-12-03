using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace UnityKits.SceneScope.Navigation.Tests.EditMode
{
    public class ScreenNavigatorCallTests
    {
        private EventLog _log = null!;
        private FakeScreenHandler<RouteA> _handlerA = null!;
        private FakePresentation _presentationA = null!;
        private FakeResultHandler<ConfirmRoute, bool> _confirmHandler = null!;
        private FakePresentation _confirmPresentation = null!;
        private ScreenNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _handlerA = new FakeScreenHandler<RouteA>("A", _log);
            _presentationA = new FakePresentation("A", _log);
            _confirmHandler = new FakeResultHandler<ConfirmRoute, bool>("Confirm", _log);
            _confirmPresentation = new FakePresentation("Confirm", _log);
            _navigator = new ScreenNavigator(new[] { FakeScreenDefinition.Create<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_handlerA, _presentationA))), FakeScreenDefinition.Create<ConfirmRoute>(RouteEntryOperations.Invoke, LowerPresentationPolicy.Preserve, (cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_confirmHandler, _confirmPresentation))), FakeScreenDefinition.Create<RouteB>(RouteEntryOperations.Invoke, LowerPresentationPolicy.Preserve, (cancellationToken) => UniTask.FromResult(CreatedScreen.Create(new FakeScreenHandler<RouteB>("B", _log)))) }, NullLogger<ScreenNavigator>.Instance);

            Run(_navigator.PushAsync(new RouteA()));
            _log.Clear();
        }

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        private void AssertEvents(params string[] expected) => Assert.AreEqual(expected, _log.Events.ToArray());

        [Test]
        public void InvokeAndResumeAfterReactivation_Complete_ReturnsResultAfterCallerReactivated()
        {
            var task = _navigator.InvokeAndResumeAfterReactivationAsync(new ConfirmRoute());

            Assert.AreEqual(UniTaskStatus.Pending, task.Status);
            Assert.AreEqual(1, _handlerA.DeactivateCount);
            Assert.IsNotNull(_confirmHandler.LastCall);

            _log.Clear();
            _confirmHandler.LastCall!.Complete(true);

            AssertEvents("Confirm.Deactivate", "Confirm.Capture", "Confirm.Hide", "Confirm.Terminate", "A.Boundary(False)", "A.Activate");
            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            var outcome = Run(task);
            Assert.IsTrue(outcome.HasResult);
            Assert.IsTrue(outcome.Result);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void InvokeAndResumeAfterReactivation_DismissWithoutResult_DeliversNoResult()
        {
            var task = _navigator.InvokeAndResumeAfterReactivationAsync(new ConfirmRoute());

            _confirmHandler.LastCall!.DismissWithoutResult();

            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            var outcome = Run(task);
            Assert.IsFalse(outcome.HasResult);
            Assert.Catch<InvalidOperationException>(() =>
            {
                var _ = outcome.Result;
            });
            Assert.AreEqual(2, _handlerA.Activations.Count);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void InvokeAndResumeAfterReactivation_BackOverPopup_DeliversNoResult()
        {
            var task = _navigator.InvokeAndResumeAfterReactivationAsync(new ConfirmRoute());

            Run(_navigator.PopAsync());

            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            Assert.IsFalse(Run(task).HasResult);
            Assert.AreEqual(1, _confirmHandler.TerminateCount);
            Assert.AreEqual(2, _handlerA.Activations.Count);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void InvokeAndResumeAfterReactivation_CallerCancellation_ClosesPopup()
        {
            using var cts = new CancellationTokenSource();
            var task = _navigator.InvokeAndResumeAfterReactivationAsync(new ConfirmRoute(), cts.Token);

            cts.Cancel();

            Assert.Catch<OperationCanceledException>(() => Run(task));
            Assert.AreEqual(1, _confirmHandler.TerminateCount);
            Assert.AreEqual(2, _handlerA.Activations.Count);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void InvokeAndResumeAfterReactivation_NoResult_WaitsForClosure()
        {
            var task = _navigator.InvokeAndResumeAfterReactivationAsync(new RouteB());

            Assert.AreEqual(UniTaskStatus.Pending, task.Status);

            Run(_navigator.PopAsync());

            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            Run(task);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void Shutdown_DeliversNoResultToPendingCall()
        {
            var task = _navigator.InvokeAndResumeAfterReactivationAsync(new ConfirmRoute());

            Run(_navigator.ShutdownAsync());

            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            Assert.IsFalse(Run(task).HasResult);
            Assert.AreEqual(0, _navigator.Depth);
        }
    }
}
