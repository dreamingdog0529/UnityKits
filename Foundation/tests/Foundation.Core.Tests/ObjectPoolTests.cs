using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Foundation.Pooling;
using NUnit.Framework;

namespace Foundation.Tests
{
    [TestFixture]
    public class ObjectPoolTests
    {
        private sealed class Widget
        {
            public bool WasReturnedToPolicy { get; set; }
        }

        private sealed class CountingPolicy : PooledObjectPolicy<Widget>
        {
            public int CreatedCount { get; private set; }

            public int ReturnedCount { get; private set; }

            public bool AcceptReturns { get; set; } = true;

            public override Widget Create()
            {
                CreatedCount++;
                return new Widget();
            }

            public override bool Return(Widget obj)
            {
                ReturnedCount++;
                obj.WasReturnedToPolicy = true;
                return AcceptReturns;
            }
        }

        [Test]
        public void NullPolicyThrows()
        {
            Assert.Throws<ArgumentNullException>(() => new ObjectPool<Widget>(null!));
        }

        [Test]
        public void NonPositiveMaximumRetainedThrows()
        {
            var policy = new CountingPolicy();
            Assert.Throws<ArgumentOutOfRangeException>(() => new ObjectPool<Widget>(policy, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new ObjectPool<Widget>(policy, -2));
        }

        [Test]
        public void GetCreatesWhenPoolIsEmpty()
        {
            var policy = new CountingPolicy();
            var pool = new ObjectPool<Widget>(policy, 2);

            Widget widget = pool.Get();

            Assert.That(widget, Is.Not.Null);
            Assert.That(policy.CreatedCount, Is.EqualTo(1));
        }

        [Test]
        public void ReturnedObjectIsReused()
        {
            var policy = new CountingPolicy();
            var pool = new ObjectPool<Widget>(policy, 2);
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
            var pool = new ObjectPool<Widget>(policy, 2);
            Widget widget = pool.Get();

            pool.Return(widget);

            Assert.That(widget.WasReturnedToPolicy, Is.True);
            Assert.That(policy.ReturnedCount, Is.EqualTo(1));
        }

        [Test]
        public void ObjectRejectedByPolicyIsNotRetained()
        {
            var policy = new CountingPolicy { AcceptReturns = false };
            var pool = new ObjectPool<Widget>(policy, 2);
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
            var pool = new ObjectPool<Widget>(policy, 2);
            var widgets = new List<Widget>();
            for (int i = 0; i < 3; i++)
            {
                widgets.Add(pool.Get());
            }

            foreach (Widget widget in widgets)
            {
                pool.Return(widget);
            }

            Assert.That(pool.MaximumRetained, Is.EqualTo(2));
            Widget a = pool.Get();
            Widget b = pool.Get();
            Widget c = pool.Get();

            Assert.That(widgets, Does.Contain(a));
            Assert.That(widgets, Does.Contain(b));
            Assert.That(widgets, Does.Not.Contain(c));
            Assert.That(policy.CreatedCount, Is.EqualTo(4));
        }

        [Test]
        public void ReturnNullThrows()
        {
            var pool = new ObjectPool<Widget>(new CountingPolicy(), 2);

            Assert.Throws<ArgumentNullException>(() => pool.Return(null!));
        }

        [Test]
        public void LeaseReturnsTheObjectOnDispose()
        {
            var policy = new CountingPolicy();
            var pool = new ObjectPool<Widget>(policy, 2);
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
            var pool = new ObjectPool<Widget>(policy, 2);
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
            var pool = new ObjectPool<Widget>(new CountingPolicy());

            Assert.That(pool.MaximumRetained, Is.EqualTo(Environment.ProcessorCount * 2 - 1));
        }

        [Test]
        public void ConcurrentGetAndReturnKeepsThePoolConsistent()
        {
            var policy = new CountingPolicy();
            var pool = new ObjectPool<Widget>(policy, 8);

            Parallel.For(0, 200, _ =>
            {
                Widget widget = pool.Get();
                pool.Return(widget);
            });

            var retained = new HashSet<Widget>();
            for (int i = 0; i < pool.MaximumRetained; i++)
            {
                retained.Add(pool.Get());
            }

            Assert.That(retained.Count, Is.EqualTo(pool.MaximumRetained));
            Assert.That(policy.CreatedCount, Is.LessThanOrEqualTo(200));
        }
    }
}
