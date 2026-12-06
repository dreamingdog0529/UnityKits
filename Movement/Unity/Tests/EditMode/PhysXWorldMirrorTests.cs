using System;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Profiling;
using UnityKits.Movement.PhysXBridge;

namespace UnityKits.Movement.Tests
{
    public sealed class PhysXWorldMirrorTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null)
                {
                    UnityEngine.Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
            PhysXWorldMirrorService.Reset();
        }

        [Test]
        public void EnsureSynced_SteadyState_200Colliders_Benchmark()
        {
            for (var i = 0; i < 200; i++)
            {
                var go = new GameObject($"BenchCol_{i}");
                _created.Add(go);
                go.transform.position = new Vector3((i % 20) * 2f, 0f, (i / 20) * 2f);
                go.AddComponent<BoxCollider>();
            }

            var service = PhysXWorldMirrorService.Instance;
            // Warmup initial build
            service.EnsureSynced(0.02f);

            const int iterations = 200;
            GC.Collect();
            var monoBefore = Profiler.GetMonoUsedSizeLong();
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < iterations; i++)
            {
                service.SyncTrackedEntries(0.02f);
            }
            sw.Stop();
            var monoAfter = Profiler.GetMonoUsedSizeLong();
            var allocPerFrame = (monoAfter - monoBefore) / (double)iterations;
            Assert.That(allocPerFrame, Is.LessThan(1.0), $"Steady-state sync should not allocate: {allocPerFrame:F2} B/frame");
        }

        [Test]
        public void RegisterAndUnregisterCollider_TracksWithoutFullScan()
        {
            var service = PhysXWorldMirrorService.Instance;
            service.EnsureSynced(0.02f);

            var go = new GameObject("DynamicCol");
            _created.Add(go);
            var box = go.AddComponent<BoxCollider>();

            PhysXWorldMirror.RegisterCollider(box);
            Assert.That(service.TryGetEntity(box, out var entity), Is.True);
            Assert.That(service.TryGetCollider(entity, out var resolved), Is.True);
            Assert.That(resolved, Is.SameAs(box));

            PhysXWorldMirror.UnregisterCollider(box);
            Assert.That(service.TryGetEntity(box, out _), Is.False);
        }
    }
}
