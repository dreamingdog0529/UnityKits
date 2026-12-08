using System;
using NUnit.Framework;

namespace UnityKits.Tween.Tests
{
    [TestFixture]
    public sealed class TweenAllocationTests
    {
        private sealed class TargetState
        {
            public float Value;
        }

        [Test]
        public void SteadyState_StartTickComplete_AllocatesZeroBytes()
        {
            using var runner = new TweenRunner();
            var state = new TargetState();
            Action<TargetState, float> setter = static (s, v) => s.Value = v;

            // Warmup to populate arrays, caches, and JIT
            for (var i = 0; i < 32; i++)
            {
                runner
                    .To(0f, 10f, 0.2f, state, setter)
                    .SetEase(Ease.OutCubic)
                    .SetLink(state)
                    .SetProperty(TweenProperty.LocalScale)
                    .ReplacePrevious();
                runner.Tick(0.1f);
                runner.Tick(0.1f);
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++)
            {
                var h = runner
                    .To(0f, 10f, 0.2f, state, setter)
                    .SetEase(Ease.OutCubic)
                    .SetLink(state)
                    .SetProperty(TweenProperty.LocalScale)
                    .ReplacePrevious();
                runner.Tick(0.1f);
                runner.Tick(0.1f);
                _ = h.IsActive;
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.EqualTo(0), $"Expected 0 bytes allocated, got {allocated} bytes.");
        }

        [Test]
        public void SteadyState_ValueTaskAwait_AllocatesZeroBytes()
        {
            using var runner = new TweenRunner();
            var state = new TargetState();
            Action<TargetState, float> setter = static (s, v) => s.Value = v;

#pragma warning disable CA2012
            // Warmup pool
            for (var i = 0; i < 8; i++)
            {
                var h = runner.To(0f, 1f, 0.1f, state, setter);
                var vt = h.ToValueTask();
                runner.Tick(0.1f);
                if (!vt.IsCompleted)
                {
                    Assert.Fail("ValueTask should be completed.");
                }

                vt.GetAwaiter().GetResult();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 50; i++)
            {
                var h = runner.To(0f, 1f, 0.1f, state, setter);
                var vt = h.ToValueTask();
                runner.Tick(0.1f);
                if (!vt.IsCompleted)
                {
                    Assert.Fail("ValueTask should be completed.");
                }

                vt.GetAwaiter().GetResult();
            }
#pragma warning restore CA2012

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.EqualTo(0), $"Expected 0 bytes allocated, got {allocated} bytes.");
        }

        [Test]
        public void SteadyState_ReplacePrevious_ActualCollision_AllocatesZeroBytes()
        {
            using var runner = new TweenRunner();
            var state = new TargetState();
            Action<TargetState, float> setter = static (s, v) => s.Value = v;

            // Warmup actual collision path
            for (var i = 0; i < 16; i++)
            {
                runner
                    .To(0f, 10f, 1f, state, setter)
                    .SetLink(state)
                    .SetProperty(TweenProperty.LocalScale)
                    .ReplacePrevious();
                runner.Tick(0.1f);
            }

            runner.CancelAll();

            // Seed one active tween before measuring
            runner
                .To(0f, 10f, 1f, state, setter)
                .SetLink(state)
                .SetProperty(TweenProperty.LocalScale)
                .ReplacePrevious();

            var beforeReplaced = runner.TotalReplacedCount;
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 50; i++)
            {
                runner
                    .To(0f, 10f, 1f, state, setter)
                    .SetLink(state)
                    .SetProperty(TweenProperty.LocalScale)
                    .ReplacePrevious();
                runner.Tick(0.05f);
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(runner.TotalReplacedCount - beforeReplaced, Is.EqualTo(50));
            Assert.That(allocated, Is.EqualTo(0), $"Expected 0 bytes allocated, got {allocated} bytes.");
        }

        [Test]
        public void SteadyState_CancelAllAndForTargetCancelAll_AllocateZeroBytes()
        {
            using var runner = new TweenRunner();
            var state = new TargetState();
            Action<TargetState, float> setter = static (s, v) => s.Value = v;

            // Warmup
            for (var i = 0; i < 8; i++)
            {
                runner.To(0f, 1f, 1f, state, setter).SetLink(state).SetProperty(TweenProperty.Position);
                runner.To(0f, 1f, 1f, state, setter).SetLink(state).SetProperty(TweenProperty.LocalScale);
                runner.ForTarget(state).CancelAll();
                runner.To(0f, 1f, 1f, state, setter).SetLink(state);
                runner.CancelAll();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 50; i++)
            {
                runner.To(0f, 1f, 1f, state, setter).SetLink(state).SetProperty(TweenProperty.Position);
                runner.To(0f, 1f, 1f, state, setter).SetLink(state).SetProperty(TweenProperty.LocalScale);
                runner.ForTarget(state).CancelAll();
                runner.To(0f, 1f, 1f, state, setter).SetLink(state);
                runner.CancelAll();
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.EqualTo(0), $"Expected 0 bytes allocated, got {allocated} bytes.");
        }
    }
}
