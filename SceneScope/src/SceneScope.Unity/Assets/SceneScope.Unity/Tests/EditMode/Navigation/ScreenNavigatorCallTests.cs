using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace SceneScope.Navigation.Tests.EditMode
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
            _navigator = new ScreenNavigator(
                ScreenCatalog.Build(builder =>
                {
                    builder.Register<RouteA>(RouteEntryOperations.Push, LowerPresentationPolicy.Preserve, (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_handlerA, _presentationA)));
                    builder.Register<ConfirmRoute>(RouteEntryOperations.Invoke, LowerPresentationPolicy.Preserve, (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(_confirmHandler, _confirmPresentation)));
                    builder.Register<RouteB>(RouteEntryOperations.Invoke, LowerPresentationPolicy.Preserve, (context, cancellationToken) => UniTask.FromResult(CreatedScreen.Create(new FakeScreenHandler<RouteB>("B", _log))));
                }),
                NullLogger<ScreenNavigator>.Instance
            );

            Run(_navigator.PushAsync(new RouteA()));
            _log.Clear();
        }

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        private void AssertEvents(params string[] expected) => Assert.AreEqual(expected, _log.Events.ToArray());

        [Test]
        public void Invoke_Complete_ReturnsResultAfterCallerReactivated()
        {
            var task = _navigator.InvokeAsync(new ConfirmRoute());

            Assert.AreEqual(UniTaskStatus.Pending, task.Status);
            Assert.AreEqual(1, _handlerA.DeactivateCount);
            Assert.IsNotNull(_confirmHandler.LastCall);

            _log.Clear();
            _confirmHandler.LastCall!.Complete(true);

            AssertEvents("Confirm.Deactivate", "Confirm.Capture", "Confirm.Hide", "Confirm.Terminate", "A.Boundary(False)", "A.Activate");
            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            Assert.IsTrue(Run(task));
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void Invoke_Dismiss_CancelsWait()
        {
            var task = _navigator.InvokeAsync(new ConfirmRoute());

            _confirmHandler.LastCall!.Dismiss();

            Assert.Catch<OperationCanceledException>(() => Run(task));
            Assert.AreEqual(2, _handlerA.Activations.Count);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void Invoke_BackOverPopup_CancelsWait()
        {
            var task = _navigator.InvokeAsync(new ConfirmRoute());

            Run(_navigator.PopAsync());

            Assert.Catch<OperationCanceledException>(() => Run(task));
            Assert.AreEqual(1, _confirmHandler.TerminateCount);
            Assert.AreEqual(2, _handlerA.Activations.Count);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void Invoke_CallerCancellation_ClosesPopup()
        {
            using var cts = new CancellationTokenSource();
            var task = _navigator.InvokeAsync(new ConfirmRoute(), cts.Token);

            cts.Cancel();

            Assert.Catch<OperationCanceledException>(() => Run(task));
            Assert.AreEqual(1, _confirmHandler.TerminateCount);
            Assert.AreEqual(2, _handlerA.Activations.Count);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void Invoke_NoResult_WaitsForClosure()
        {
            var task = _navigator.InvokeAsync(new RouteB());

            Assert.AreEqual(UniTaskStatus.Pending, task.Status);

            Run(_navigator.PopAsync());

            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            Run(task);
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void Shutdown_CancelsPendingCall()
        {
            var task = _navigator.InvokeAsync(new ConfirmRoute());

            Run(_navigator.ShutdownAsync());

            Assert.Catch<OperationCanceledException>(() => Run(task));
            Assert.AreEqual(0, _navigator.Depth);
        }
    }
}
