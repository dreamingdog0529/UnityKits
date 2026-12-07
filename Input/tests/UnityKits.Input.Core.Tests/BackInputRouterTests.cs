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
    }
}
