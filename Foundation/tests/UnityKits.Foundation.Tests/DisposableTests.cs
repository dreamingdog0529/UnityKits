using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Foundation.Disposables;

namespace UnityKits.Foundation.Tests
{
    [TestFixture]
    public sealed class DisposableTests
    {
        private static readonly int[] _expectedLifo3 = { 3, 2, 1 };
        private static readonly int[] _expectedLifo2 = { 2, 1 };

        [Test]
        public void EmptyIsSingletonAndIdempotent()
        {
            var first = DisposableScope.Empty;
            var second = DisposableScope.Empty;

            Assert.That(first, Is.SameAs(second));
            Assert.DoesNotThrow(() =>
            {
                first.Dispose();
                first.Dispose();
            });
        }

        [Test]
        public void CreateRunsActionExactlyOnce()
        {
            var count = 0;
            var disposable = DisposableScope.Create(() => count++);

            disposable.Dispose();
            disposable.Dispose();

            Assert.That(count, Is.EqualTo(1));
        }

        [Test]
        public void CreateNullActionThrows()
        {
            Assert.Throws<ArgumentNullException>(() => DisposableScope.Create(null!));
        }

        [Test]
        public void CreateWithStatePassesStateAndRunsOnce()
        {
            var received = 0;
            var calls = 0;
            var disposable = DisposableScope.Create(42, state =>
            {
                received = state;
                calls++;
            });

            disposable.Dispose();
            disposable.Dispose();

            Assert.That(received, Is.EqualTo(42));
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void CreateWithStateNullActionThrows()
        {
            Assert.Throws<ArgumentNullException>(() => DisposableScope.Create(1, null!));
        }

        [Test]
        public void CreateWithStateReleasesStateAfterDispose()
        {
            WeakReference CreateAndDispose()
            {
                var sentinel = new object();
                var d = DisposableScope.Create(sentinel, static _ => { });
                d.Dispose();
                return new WeakReference(sentinel);
            }

            var weak = CreateAndDispose();
            for (var i = 0; i < 5 && weak.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            Assert.That(weak.IsAlive, Is.False);
        }

        [Test]
        public void CombineNullArrayThrows()
        {
            Assert.Throws<ArgumentNullException>(() => DisposableScope.Combine(null!));
        }

        [Test]
        public void CombineEmptyOrAllNullReturnsEmpty()
        {
            Assert.That(DisposableScope.Combine(), Is.SameAs(DisposableScope.Empty));
            Assert.That(DisposableScope.Combine(null, null), Is.SameAs(DisposableScope.Empty));
        }

        [Test]
        public void CombineDisposesInLifoOrderAndIsIdempotent()
        {
            var order = new List<int>();
            var combined = DisposableScope.Combine(
                DisposableScope.Create(() => order.Add(1)),
                null,
                DisposableScope.Create(() => order.Add(2)),
                DisposableScope.Create(() => order.Add(3))
            );

            combined.Dispose();
            combined.Dispose();

            Assert.That(order, Is.EqualTo(_expectedLifo3));
        }

        [Test]
        public void CombineAggregatesMultipleExceptionsAndDisposesAll()
        {
            var disposedFirst = false;
            var combined = DisposableScope.Combine(
                DisposableScope.Create(() => disposedFirst = true),
                DisposableScope.Create(() => throw new InvalidOperationException("first")),
                DisposableScope.Create(() => throw new InvalidOperationException("second"))
            );

            var ex = Assert.Throws<AggregateException>(() => combined.Dispose());
            Assert.That(ex!.InnerExceptions.Count, Is.EqualTo(2));
            Assert.That(disposedFirst, Is.True);
        }

        [Test]
        public void ScopeFluentAddAndLifoDispose()
        {
            var order = new List<int>();
            var scope = new DisposableScope();

            var returned = scope
                .Add(() => order.Add(1))
                .Add(2, state => order.Add(state))
                .Add(DisposableScope.Create(() => order.Add(3)));

            Assert.That(returned, Is.SameAs(scope));
            Assert.That(scope.Count, Is.EqualTo(3));
            Assert.That(scope.IsDisposed, Is.False);

            scope.Dispose();

            Assert.That(scope.IsDisposed, Is.True);
            Assert.That(scope.Count, Is.EqualTo(0));
            Assert.That(order, Is.EqualTo(_expectedLifo3));
        }

        [Test]
        public void ScopeClearDisposesItemsWithoutDisposingScope()
        {
            var order = new List<int>();
            using var scope = new DisposableScope();

            scope.Add(() => order.Add(1)).Add(() => order.Add(2));
            var returned = scope.Clear();

            Assert.That(returned, Is.SameAs(scope));
            Assert.That(scope.IsDisposed, Is.False);
            Assert.That(scope.Count, Is.EqualTo(0));
            Assert.That(order, Is.EqualTo(_expectedLifo2));

            scope.Add(() => order.Add(3));
            Assert.That(scope.Count, Is.EqualTo(1));
        }

        [Test]
        public void AddingToDisposedScopeDisposesImmediately()
        {
            var disposed = false;
            var scope = new DisposableScope();
            scope.Dispose();

            scope.Add(() => disposed = true);

            Assert.That(disposed, Is.True);
            Assert.That(scope.Count, Is.EqualTo(0));
        }

        [Test]
        public void AddToRegistersAndReturnsOriginalDisposable()
        {
            var disposed = false;
            using var scope = new DisposableScope();
            var item = DisposableScope.Create(() => disposed = true);

            var returned = item.AddTo(scope);

            Assert.That(returned, Is.SameAs(item));
            Assert.That(scope.Count, Is.EqualTo(1));

            scope.Dispose();
            Assert.That(disposed, Is.True);
        }

        [Test]
        public void ScopeNullArgumentsThrow()
        {
            using var scope = new DisposableScope();

            Assert.Throws<ArgumentNullException>(() => scope.Add((IDisposable)null!));
            Assert.Throws<ArgumentNullException>(() => scope.Add((Action)null!));
            Assert.Throws<ArgumentNullException>(() => scope.Add(1, null!));
            Assert.Throws<ArgumentNullException>(() => DisposableScope.Empty.AddTo(null!));
            Assert.Throws<ArgumentNullException>(() => ((IDisposable)null!).AddTo(scope));
        }

        [Test]
        public void ScopeSingleExceptionIsRethrownDirectly()
        {
            var disposedOther = false;
            var scope = new DisposableScope();
            scope.Add(() => disposedOther = true).Add(() => throw new InvalidOperationException("boom"));

            var ex = Assert.Throws<InvalidOperationException>(() => scope.Dispose());

            Assert.That(ex!.Message, Is.EqualTo("boom"));
            Assert.That(disposedOther, Is.True);
        }

        [Test]
        public void ScopeConcurrentAddAndDisposeDisposesEveryItemOnce()
        {
            const int total = 200;
            var disposedCount = 0;
            var scope = new DisposableScope();

            var addTask = Task.Run(() =>
            {
                Parallel.For(0, total, _ => scope.Add(() => Interlocked.Increment(ref disposedCount)));
            });

            var disposeTask = Task.Run(() =>
            {
                Thread.Sleep(1);
                scope.Dispose();
            });

            Task.WaitAll(addTask, disposeTask);
            scope.Dispose();

            Assert.That(disposedCount, Is.EqualTo(total));
        }
    }
}
