using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.ObjectPool;
using NUnit.Framework;
using UnityKits.Foundation.Pooling;

namespace UnityKits.Foundation.Tests
{
    [TestFixture]
    public class ObjectPoolTests
    {
        private sealed class Widget
        {
            private int _inUse;

            public bool WasReturnedToPolicy { get; set; }

            public bool TryMarkInUse()
            {
                return Interlocked.CompareExchange(ref _inUse, 1, 0) == 0;
            }

            public void MarkReturned()
            {
                Interlocked.Exchange(ref _inUse, 0);
            }
        }

        private sealed class CountingPolicy : PooledObjectPolicy<Widget>
        {
            private int _createdCount;
            private int _returnedCount;

            public int CreatedCount => _createdCount;

            public int ReturnedCount => _returnedCount;

            public bool AcceptReturns { get; set; } = true;

            public override Widget Create()
            {
                Interlocked.Increment(ref _createdCount);
                return new Widget();
            }

            public override bool Return(Widget obj)
            {
                Interlocked.Increment(ref _returnedCount);
                obj.WasReturnedToPolicy = true;
                return AcceptReturns;
            }
        }

        [Test]
        public void NullPolicyThrows()
        {
            Assert.Catch<Exception>(() => new DefaultObjectPool<Widget>(null!));
        }

        [Test]
        public void NonPositiveMaximumRetainedRetainsNothing()
        {
            var policy = new CountingPolicy();
            var pool = new DefaultObjectPool<Widget>(policy, 0);
            Widget first = pool.Get();
            Widget second = pool.Get();

            pool.Return(first);
            pool.Return(second);

            Assert.That(pool.Get(), Is.AnyOf(first, second));
            Assert.That(pool.Get(), Is.Not.SameAs(first).Or.Not.SameAs(second));
            Assert.That(policy.CreatedCount, Is.EqualTo(3));
        }

        [Test]
        public void GetCreatesWhenPoolIsEmpty()
        {
            var policy = new CountingPolicy();
            var pool = new DefaultObjectPool<Widget>(policy, 2);

            Widget widget = pool.Get();

            Assert.That(widget, Is.Not.Null);
            Assert.That(policy.CreatedCount, Is.EqualTo(1));
        }

        [Test]
        public void ReturnedObjectIsReused()
        {
            var policy = new CountingPolicy();
            var pool = new DefaultObjectPool<Widget>(policy, 2);
            Widget first = pool.Get();

            pool.Return(first);
            Widget second = pool.Get();

            Assert.That(second, Is.SameAs(first));
            Assert.That(policy.CreatedCount, Is.EqualTo(1));
        }

        [Test]
        public void ReturnRunsThePolicyReset()
        {
            var policy = new CountingPolicy();
            var pool = new DefaultObjectPool<Widget>(policy, 2);
            Widget widget = pool.Get();

            pool.Return(widget);

            Assert.That(widget.WasReturnedToPolicy, Is.True);
            Assert.That(policy.ReturnedCount, Is.EqualTo(1));
        }

        [Test]
        public void ObjectRejectedByPolicyIsNotRetained()
        {
            var policy = new CountingPolicy { AcceptReturns = false };
            var pool = new DefaultObjectPool<Widget>(policy, 2);
            Widget first = pool.Get();

            pool.Return(first);
            Widget second = pool.Get();

            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(policy.CreatedCount, Is.EqualTo(2));
        }

        [Test]
        public void RetentionIsBoundedByMaximumRetained()
        {
            var policy = new CountingPolicy();
            var pool = new DefaultObjectPool<Widget>(policy, 2);
            var widgets = new List<Widget>();
            for (int i = 0; i < 3; i++)
            {
                widgets.Add(pool.Get());
            }

            foreach (Widget widget in widgets)
            {
                pool.Return(widget);
            }

            Widget a = pool.Get();
            Widget b = pool.Get();
            Widget c = pool.Get();

            Assert.That(widgets, Does.Contain(a));
            Assert.That(widgets, Does.Contain(b));
            Assert.That(widgets, Does.Not.Contain(c));
            Assert.That(policy.CreatedCount, Is.EqualTo(4));
        }

        [Test]
        public void ReturnNullIsHandledByThePolicy()
        {
            var pool = new DefaultObjectPool<Widget>(new CountingPolicy(), 2);

            Assert.Throws<NullReferenceException>(() => pool.Return(null!));
        }

        [Test]
        public void LeaseReturnsTheObjectOnDispose()
        {
            var policy = new CountingPolicy();
            var pool = new DefaultObjectPool<Widget>(policy, 2);
            Widget leased;

            using (PooledObjectLease<Widget> lease = pool.Lease())
            {
                leased = lease.Value;
            }

            Assert.That(policy.ReturnedCount, Is.EqualTo(1));
            Assert.That(pool.Get(), Is.SameAs(leased));
            Assert.That(policy.CreatedCount, Is.EqualTo(1));
        }

        [Test]
        public void LeaseDoubleDisposeReturnsOnlyOnce()
        {
            var policy = new CountingPolicy();
            var pool = new DefaultObjectPool<Widget>(policy, 2);
            PooledObjectLease<Widget> lease = pool.Lease();
            Widget value = lease.Value;

            lease.Dispose();
            lease.Dispose();

            Assert.That(policy.ReturnedCount, Is.EqualTo(1));
            Assert.That(pool.Get(), Is.SameAs(value));
            Assert.That(policy.CreatedCount, Is.EqualTo(1));
            Assert.That(pool.Get(), Is.Not.SameAs(value));
            Assert.That(policy.CreatedCount, Is.EqualTo(2));
        }

        [Test]
        public void DefaultMaximumRetainedFollowsProcessorCount()
        {
            var policy = new CountingPolicy();
            var pool = new DefaultObjectPool<Widget>(policy);
            int expectedRetained = Environment.ProcessorCount * 2;
            var widgets = new List<Widget>();
            for (int i = 0; i < expectedRetained + 1; i++)
            {
                widgets.Add(pool.Get());
            }

            foreach (Widget widget in widgets)
            {
                pool.Return(widget);
            }

            int createdBefore = policy.CreatedCount;
            var reused = new HashSet<Widget>();
            for (int i = 0; i < expectedRetained; i++)
            {
                reused.Add(pool.Get());
            }

            Assert.That(reused.Count, Is.EqualTo(expectedRetained));
            Assert.That(policy.CreatedCount, Is.EqualTo(createdBefore));
            Assert.That(pool.Get(), Is.Not.Null);
            Assert.That(policy.CreatedCount, Is.EqualTo(createdBefore + 1));
        }

        [Test]
        public void ConcurrentGetAndReturnKeepsThePoolConsistent()
        {
            var policy = new CountingPolicy();
            var pool = new DefaultObjectPool<Widget>(policy, 8);
            int duplicateCheckouts = 0;

            Parallel.For(0, 200, _ =>
            {
                Widget widget = pool.Get();
                if (!widget.TryMarkInUse())
                {
                    Interlocked.Increment(ref duplicateCheckouts);
                }

                widget.MarkReturned();
                pool.Return(widget);
            });

            Assert.That(duplicateCheckouts, Is.EqualTo(0));

            var retained = new HashSet<Widget>();
            for (int i = 0; i < 8; i++)
            {
                retained.Add(pool.Get());
            }

            Assert.That(retained.Count, Is.EqualTo(8));
            Assert.That(policy.CreatedCount, Is.LessThanOrEqualTo(200));
        }
    }
}
