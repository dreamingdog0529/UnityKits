using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Input.Core.Tests
{
    public sealed class BackInputRouterTests
    {
        private static readonly string[] _screenOnly = { "screen" };
        private static readonly string[] _screenThenScene = { "screen", "scene" };
        private static readonly string[] _secondOnly = { "second" };
        private static readonly string[] _sceneOnly = { "scene" };
        private static readonly string[] _firstOnly = { "first" };
        private static readonly string[] _firstThenSecond = { "first", "second" };
        private static readonly string[] _customPriorityOrder = { "200", "50", "10" };
        private static readonly bool[] _falseThenTrue = { false, true };

        [Test]
        public async Task DispatchAsync_ScreenConsumesBeforeScene()
        {
            var router = new BackInputRouter();
            var log = new List<string>();

            using var sceneReg = router.RegisterScene(() =>
            {
                log.Add("scene");
                return true;
            });
            using var screenReg = router.RegisterScreen(() =>
            {
                log.Add("screen");
                return true;
            });

            var handled = await router.DispatchAsync();

            Assert.That(handled, Is.True);
            Assert.That(log, Is.EqualTo(_screenOnly));
        }

        [Test]
        public async Task DispatchAsync_WhenScreenDoesNotConsume_FallsThroughToScene()
        {
            var router = new BackInputRouter();
            var log = new List<string>();

            using var sceneReg = router.RegisterScene(() =>
            {
                log.Add("scene");
                return true;
            });
            using var screenReg = router.RegisterScreen(() =>
            {
                log.Add("screen");
                return false;
            });

            var handled = await router.DispatchAsync();

            Assert.That(handled, Is.True);
            Assert.That(log, Is.EqualTo(_screenThenScene));
        }

        [Test]
        public async Task DispatchAsync_SamePriority_RunsLifo()
        {
            var router = new BackInputRouter();
            var log = new List<string>();

            using var first = router.RegisterScreen(() =>
            {
                log.Add("first");
                return false;
            });
            using var second = router.RegisterScreen(() =>
            {
                log.Add("second");
                return true;
            });

            var handled = await router.DispatchAsync();

            Assert.That(handled, Is.True);
            Assert.That(log, Is.EqualTo(_secondOnly));
        }

        [Test]
        public async Task DispatchAsync_DisposedHandler_IsSkipped()
        {
            var router = new BackInputRouter();
            var log = new List<string>();

            using var sceneReg = router.RegisterScene(() =>
            {
                log.Add("scene");
                return true;
            });
            var screenReg = router.RegisterScreen(() =>
            {
                log.Add("screen");
                return true;
            });
            screenReg.Dispose();
            screenReg.Dispose();

            Assert.That(router.HandlerCount, Is.EqualTo(1));

            var handled = await router.DispatchAsync();

            Assert.That(handled, Is.True);
            Assert.That(log, Is.EqualTo(_sceneOnly));
        }

        [Test]
        public async Task DispatchAsync_WhileDispatching_IgnoresReentrantCall()
        {
            var router = new BackInputRouter();
            var tcs = new TaskCompletionSource<bool>();
            var callCount = 0;

            using var reg = router.RegisterScreen(async _ =>
            {
                callCount++;
                return await tcs.Task;
            });

            var firstTask = router.DispatchAsync();
            Assert.That(router.IsDispatching, Is.True);

            var secondHandled = await router.DispatchAsync();
            Assert.That(secondHandled, Is.False);
            Assert.That(callCount, Is.EqualTo(1));

            tcs.SetResult(true);
            var firstHandled = await firstTask;

            Assert.That(firstHandled, Is.True);
            Assert.That(router.IsDispatching, Is.False);
        }

        [Test]
        public async Task DispatchAsync_FiresDispatchedEvent()
        {
            var router = new BackInputRouter();
            var results = new List<bool>();
            router.Dispatched += handled => results.Add(handled);

            var first = await router.DispatchAsync();
            using var reg = router.RegisterScene(() => true);
            var second = await router.DispatchAsync();

            Assert.That(first, Is.False);
            Assert.That(second, Is.True);
            Assert.That(results, Is.EqualTo(_falseThenTrue));
        }

        [Test]
        public void DispatchAsync_WhenAlreadyCanceled_ThrowsOperationCanceledException()
        {
            var router = new BackInputRouter();
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.ThrowsAsync<OperationCanceledException>(async () => await router.DispatchAsync(cts.Token));
            Assert.That(router.IsDispatching, Is.False);
        }

        [Test]
        public async Task DispatchAsync_CustomPriorities_RunsFromHighestToLowest()
        {
            var router = new BackInputRouter();
            var log = new List<string>();

            using var low = router.Register(10, () =>
            {
                log.Add("10");
                return false;
            });
            using var high = router.Register(200, () =>
            {
                log.Add("200");
                return false;
            });
            using var mid = router.Register(50, () =>
            {
                log.Add("50");
                return false;
            });

            var handled = await router.DispatchAsync();

            Assert.That(handled, Is.False);
            Assert.That(log, Is.EqualTo(_customPriorityOrder));
        }

        [Test]
        public void Register_NullHandler_ThrowsArgumentNullException()
        {
            var router = new BackInputRouter();

            Assert.Throws<ArgumentNullException>(() => router.Register(0, (Func<bool>)null!));
            Assert.Throws<ArgumentNullException>(() =>
                router.Register(0, (Func<CancellationToken, ValueTask<bool>>)null!)
            );
        }

        [Test]
        public void DispatchAsync_WhenHandlerThrows_ResetsIsDispatchingAndDoesNotFireDispatched()
        {
            var router = new BackInputRouter();
            var dispatchedFired = false;
            router.Dispatched += _ => dispatchedFired = true;

            using var reg = router.RegisterScreen(() => throw new InvalidOperationException("boom"));

            Assert.ThrowsAsync<InvalidOperationException>(async () => await router.DispatchAsync());
            Assert.That(router.IsDispatching, Is.False);
            Assert.That(dispatchedFired, Is.False);
        }

        [Test]
        public async Task DispatchAsync_WhenSubsequentHandlerDisposedDuringDispatch_SkipsIt()
        {
            var router = new BackInputRouter();
            var log = new List<string>();

            var secondReg = router.RegisterScene(() =>
            {
                log.Add("second");
                return true;
            });
            using var firstReg = router.RegisterScreen(() =>
            {
                log.Add("first");
                secondReg.Dispose();
                return false;
            });

            var handled = await router.DispatchAsync();

            Assert.That(handled, Is.False);
            Assert.That(log, Is.EqualTo(_firstOnly));
        }

        [Test]
        public async Task DispatchAsync_WhenHandlerRegisteredDuringDispatch_DoesNotRunInSameDispatch()
        {
            var router = new BackInputRouter();
            var log = new List<string>();
            IDisposable? addedReg = null;

            using var initialReg = router.RegisterScene(() =>
            {
                log.Add("first");
                addedReg ??= router.RegisterScreen(() =>
                {
                    log.Add("second");
                    return true;
                });
                return false;
            });

            var firstHandled = await router.DispatchAsync();
            Assert.That(firstHandled, Is.False);
            Assert.That(log, Is.EqualTo(_firstOnly));

            var secondHandled = await router.DispatchAsync();
            Assert.That(secondHandled, Is.True);
            Assert.That(log, Is.EqualTo(_firstThenSecond));

            addedReg?.Dispose();
        }

        [Test]
        public void DispatchAsync_WhenCanceledDuringAsyncHandler_ThrowsOperationCanceledException()
        {
            var router = new BackInputRouter();
            var log = new List<string>();
            var tcs = new TaskCompletionSource<bool>();
            using var cts = new CancellationTokenSource();

            using var firstReg = router.RegisterScreen(async _ =>
            {
                log.Add("first");
                return await tcs.Task;
            });
            using var secondReg = router.RegisterScene(() =>
            {
                log.Add("second");
                return true;
            });

            var dispatchTask = router.DispatchAsync(cts.Token).AsTask();
            cts.Cancel();
            tcs.SetResult(false);

            Assert.ThrowsAsync<OperationCanceledException>(async () => await dispatchTask);
            Assert.That(log, Is.EqualTo(_firstOnly));
            Assert.That(router.IsDispatching, Is.False);
        }
    }
}
