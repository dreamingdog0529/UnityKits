using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (IDisposable Disposable, WeakReference Weak) CreateWithStateAndDispose()
        {
            var sentinel = new object();
            var disposable = DisposableScope.Create(sentinel, static _ => { });
            disposable.Dispose();
            return (disposable, new WeakReference(sentinel));
        }

        [Test]
        public void CreateWithStateReleasesStateAfterDispose()
        {
            var (disposable, weak) = CreateWithStateAndDispose();
            for (var i = 0; i < 5 && weak.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            Assert.That(weak.IsAlive, Is.False);
            GC.KeepAlive(disposable);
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
            scope.Clear();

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
            const int iterations = 16;
            const int workerCount = 4;
            const int itemsPerWorker = 64;
            const int total = workerCount * itemsPerWorker;

            for (var iter = 0; iter < iterations; iter++)
            {
                var disposedCount = 0;
                var scope = new DisposableScope();
                using var startGate = new Barrier(workerCount + 1);
                var tasks = new Task[workerCount + 1];

                for (var w = 0; w < workerCount; w++)
                {
                    tasks[w] = Task.Run(() =>
                    {
                        startGate.SignalAndWait();
                        for (var i = 0; i < itemsPerWorker; i++)
                        {
                            scope.Add(() => Interlocked.Increment(ref disposedCount));
                        }
                    });
                }

                var disposeDelaySpins = iter % 8;
                tasks[workerCount] = Task.Run(() =>
                {
                    startGate.SignalAndWait();
                    if (disposeDelaySpins > 0)
                    {
                        Thread.SpinWait(disposeDelaySpins * 20);
                    }

                    scope.Dispose();
                });

                Task.WaitAll(tasks);
                scope.Dispose();

                Assert.That(disposedCount, Is.EqualTo(total));
                Assert.That(scope.IsDisposed, Is.True);
                Assert.That(scope.Count, Is.EqualTo(0));
            }
        }

        [Test]
        public void ScopeSelfRegistrationThrowsArgumentException()
        {
            using var scope = new DisposableScope();

            Assert.Throws<ArgumentException>(() => scope.Add(scope));
            Assert.Throws<ArgumentException>(() => scope.AddTo(scope));
            Assert.That(scope.Count, Is.EqualTo(0));
        }

        [Test]
        public void CombineTwoHandlesNullArguments()
        {
            var single = DisposableScope.Create(() => { });

            Assert.That(
                DisposableScope.Combine((IDisposable?)null, (IDisposable?)null),
                Is.SameAs(DisposableScope.Empty)
            );
            Assert.That(DisposableScope.Combine(single, null), Is.SameAs(single));
            Assert.That(DisposableScope.Combine(null, single), Is.SameAs(single));
        }

        [Test]
        public void CombineTwoDisposesInLifoOrderAndIsIdempotent()
        {
            var order = new List<int>();
            var combined = DisposableScope.Combine(
                DisposableScope.Create(() => order.Add(1)),
                DisposableScope.Create(() => order.Add(2))
            );

            combined.Dispose();
            combined.Dispose();

            Assert.That(order, Is.EqualTo(_expectedLifo2));
        }

        [Test]
        public void CombineTwoSingleExceptionIsRethrownDirectlyAndDisposesOther()
        {
            var firstDisposed = false;
            var secondThrows = DisposableScope.Combine(
                DisposableScope.Create(() => firstDisposed = true),
                DisposableScope.Create(() => throw new InvalidOperationException("second"))
            );

            var secondEx = Assert.Throws<InvalidOperationException>(() => secondThrows.Dispose());
            Assert.That(secondEx!.Message, Is.EqualTo("second"));
            Assert.That(firstDisposed, Is.True);
            Assert.DoesNotThrow(() => secondThrows.Dispose());

            var secondDisposed = false;
            var firstThrows = DisposableScope.Combine(
                DisposableScope.Create(() => throw new InvalidOperationException("first")),
                DisposableScope.Create(() => secondDisposed = true)
            );

            var firstEx = Assert.Throws<InvalidOperationException>(() => firstThrows.Dispose());
            Assert.That(firstEx!.Message, Is.EqualTo("first"));
            Assert.That(secondDisposed, Is.True);
            Assert.DoesNotThrow(() => firstThrows.Dispose());
        }

        [Test]
        public void CombineTwoBothThrowAggregatesExceptionsAndIsIdempotent()
        {
            var combined = DisposableScope.Combine(
                DisposableScope.Create(() => throw new InvalidOperationException("first")),
                DisposableScope.Create(() => throw new InvalidOperationException("second"))
            );

            var ex = Assert.Throws<AggregateException>(() => combined.Dispose());
            Assert.That(ex!.InnerExceptions.Count, Is.EqualTo(2));
            Assert.DoesNotThrow(() => combined.Dispose());
        }

        [Test]
        public void CombineParamsSingleNonNullReturnsItemDirectly()
        {
            var item = DisposableScope.Create(() => { });

            Assert.That(DisposableScope.Combine(new IDisposable?[] { item }), Is.SameAs(item));
            Assert.That(DisposableScope.Combine(null, item, null), Is.SameAs(item));
        }

        [Test]
        public void CombineParamsCopiesSourceArrayDefensively()
        {
            var order = new List<int>();
            var thirdDisposed = false;
            var items = new IDisposable?[]
            {
                DisposableScope.Create(() => order.Add(1)),
                DisposableScope.Create(() => order.Add(2)),
            };

            var combined = DisposableScope.Combine(items);
            items[0] = DisposableScope.Create(() => thirdDisposed = true);
            items[1] = null;

            combined.Dispose();

            Assert.That(order, Is.EqualTo(_expectedLifo2));
            Assert.That(thirdDisposed, Is.False);
        }

        [Test]
        public void ScopeReentrantAddDuringDisposeDisposesAddedItemImmediately()
        {
            var reentrantDisposed = false;
            var scope = new DisposableScope();
            scope.Add(() => scope.Add(() => reentrantDisposed = true));

            scope.Dispose();

            Assert.That(reentrantDisposed, Is.True);
            Assert.That(scope.IsDisposed, Is.True);
            Assert.That(scope.Count, Is.EqualTo(0));
        }

        [Test]
        public void ScopeReentrantClearAndDisposeDuringDisposeAreSafe()
        {
            var firstCount = 0;
            var secondCount = 0;
            var scope = new DisposableScope();
            scope.Add(() => firstCount++);
            scope.Add(() =>
            {
                secondCount++;
                scope.Clear();
                scope.Dispose();
            });

            Assert.DoesNotThrow(() => scope.Dispose());

            Assert.That(firstCount, Is.EqualTo(1));
            Assert.That(secondCount, Is.EqualTo(1));
            Assert.That(scope.IsDisposed, Is.True);
            Assert.That(scope.Count, Is.EqualTo(0));
        }

        [Test]
        public void ScopeReentrantAddDuringClearRetainsNewlyAddedItem()
        {
            var addedDisposed = false;
            using var scope = new DisposableScope();
            scope.Add(() => scope.Add(() => addedDisposed = true));

            scope.Clear();

            Assert.That(scope.IsDisposed, Is.False);
            Assert.That(scope.Count, Is.EqualTo(1));
            Assert.That(addedDisposed, Is.False);

            scope.Dispose();

            Assert.That(addedDisposed, Is.True);
            Assert.That(scope.Count, Is.EqualTo(0));
        }

        [Test]
        public void ScopeDisposeExceptionsPreserveInvariantsAndIdempotency()
        {
            var singleScope = new DisposableScope();
            singleScope.Add(() => throw new InvalidOperationException("single"));

            Assert.Throws<InvalidOperationException>(() => singleScope.Dispose());
            Assert.That(singleScope.IsDisposed, Is.True);
            Assert.That(singleScope.Count, Is.EqualTo(0));
            Assert.DoesNotThrow(() => singleScope.Dispose());

            var multiScope = new DisposableScope();
            var survivorDisposed = false;
            multiScope
                .Add(() => survivorDisposed = true)
                .Add(() => throw new InvalidOperationException("first"))
                .Add(() => throw new InvalidOperationException("second"));

            var agg = Assert.Throws<AggregateException>(() => multiScope.Dispose());
            Assert.That(agg!.InnerExceptions.Count, Is.EqualTo(2));
            Assert.That(survivorDisposed, Is.True);
            Assert.That(multiScope.IsDisposed, Is.True);
            Assert.That(multiScope.Count, Is.EqualTo(0));
            Assert.DoesNotThrow(() => multiScope.Dispose());
        }

        [Test]
        public void ScopeClearExceptionAllowsSubsequentReuse()
        {
            var firstDisposed = false;
            var reusedDisposed = false;
            using var scope = new DisposableScope();
            scope.Add(() => firstDisposed = true).Add(() => throw new InvalidOperationException("clear failed"));

            Assert.Throws<InvalidOperationException>(() => scope.Clear());
            Assert.That(firstDisposed, Is.True);
            Assert.That(scope.IsDisposed, Is.False);
            Assert.That(scope.Count, Is.EqualTo(0));

            scope.Add(() => reusedDisposed = true);
            Assert.That(scope.Count, Is.EqualTo(1));

            scope.Dispose();
            Assert.That(reusedDisposed, Is.True);
            Assert.That(scope.IsDisposed, Is.True);
        }
    }
}
