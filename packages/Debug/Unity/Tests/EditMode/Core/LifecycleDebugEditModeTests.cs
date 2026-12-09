using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.Lifecycle.Debug.Tests.EditMode
{
    [TestFixture]
    public sealed class LifecycleDebugEditModeTests
    {
        private sealed class ReadOnlyAppLifecycle : IAppLifecycle
        {
            public bool IsPaused { get; set; }

            public bool IsFocused { get; set; } = true;

            public bool IsQuitting { get; set; }

            public bool IsActive => !IsPaused && IsFocused && !IsQuitting;

            public CancellationToken QuittingToken => CancellationToken.None;

            public event Action<bool>? IsPausedChanged
            {
                add { }
                remove { }
            }

            public event Action<bool>? IsFocusedChanged
            {
                add { }
                remove { }
            }

            public event Action? LowMemory
            {
                add { }
                remove { }
            }

            public event Action? Quitting
            {
                add { }
                remove { }
            }

            public Task WaitForQuitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        }

        [Test]
        public void BindDebug_InvalidArguments_Throw()
        {
            using var lifecycle = new AppLifecycle();
            using var hub = SignalHost.Create().Build();

            Assert.Throws<ArgumentNullException>(() => _ = LifecycleDebugExtensions.BindDebug(null!, hub));
            Assert.Throws<ArgumentNullException>(() => _ = lifecycle.BindDebug(null!));
            Assert.Throws<ArgumentNullException>(() => _ = lifecycle.BindDebug(hub, sectionName: null!));
            Assert.Throws<ArgumentException>(() => _ = lifecycle.BindDebug(hub, sectionName: ""));
            Assert.Throws<ArgumentException>(() => _ = lifecycle.BindDebug(hub, sectionName: "   "));
            Assert.Throws<ArgumentNullException>(() => _ = lifecycle.BindDebug(hub, controlPrefix: null!));
            Assert.Throws<ArgumentException>(() => _ = lifecycle.BindDebug(hub, controlPrefix: ""));
            Assert.Throws<ArgumentException>(() => _ = lifecycle.BindDebug(hub, controlPrefix: "   "));
        }

        [Test]
        public void BindDebug_CustomNames_RegistersAndUnregistersOnDispose()
        {
            using var lifecycle = new AppLifecycle();
            using var hub = SignalHost.Create().Build();

            var binding = lifecycle.BindDebug(hub, sectionName: "custom.lifecycle", controlPrefix: "custom.lc");

            Assert.That(hub.TryGetSection("custom.lifecycle", out _), Is.True);
            Assert.That(hub.NodeCount, Is.EqualTo(4));
            Assert.That(hub.TryGetNode("custom.lc.paused", out _), Is.True);
            Assert.That(hub.TryGetNode("custom.lc.focused", out _), Is.True);
            Assert.That(hub.TryGetNode("custom.lc.lowMemory", out _), Is.True);
            Assert.That(hub.TryGetNode("custom.lc.quit", out _), Is.True);

            binding.Dispose();

            Assert.That(hub.TryGetSection("custom.lifecycle", out _), Is.False);
            Assert.That(hub.NodeCount, Is.EqualTo(0));
            Assert.That(hub.TryGetNode("custom.lc.paused", out _), Is.False);
            Assert.That(hub.TryGetNode("custom.lc.focused", out _), Is.False);
            Assert.That(hub.TryGetNode("custom.lc.lowMemory", out _), Is.False);
            Assert.That(hub.TryGetNode("custom.lc.quit", out _), Is.False);
        }

        [Test]
        public void BindDebug_ReadOnlyLifecycle_RegistersSectionOnlyWithoutControls()
        {
            var readOnly = new ReadOnlyAppLifecycle
            {
                IsPaused = true,
                IsFocused = true,
                IsQuitting = false,
            };
            using var hub = SignalHost.Create().Build();

            using var binding = readOnly.BindDebug(hub);

            hub.TryGetSection("lifecycle", out var snapshot);
            Assert.That(snapshot, Is.Not.Null);
            Assert.That(snapshot!.Data.HasValue, Is.True);
            var data = snapshot.Data!.Value;
            Assert.That(data.GetProperty("isPaused").GetBoolean(), Is.True);
            Assert.That(data.GetProperty("isFocused").GetBoolean(), Is.True);
            Assert.That(data.GetProperty("isQuitting").GetBoolean(), Is.False);
            Assert.That(data.GetProperty("isActive").GetBoolean(), Is.False);
            Assert.That(hub.NodeCount, Is.EqualTo(0));
        }

        [Test]
        public void CaptureSnapshot_ExposesAllFourFieldsAcrossStateTransitions()
        {
            using var lifecycle = new AppLifecycle();
            using var hub = SignalHost.Create().Build();
            using var binding = lifecycle.BindDebug(hub);

            Assert.That(hub.TryGetSection("lifecycle", out var initialSec), Is.True);
            var initial = initialSec!.Data!.Value;
            Assert.That(initial.GetProperty("isPaused").GetBoolean(), Is.False);
            Assert.That(initial.GetProperty("isFocused").GetBoolean(), Is.True);
            Assert.That(initial.GetProperty("isQuitting").GetBoolean(), Is.False);
            Assert.That(initial.GetProperty("isActive").GetBoolean(), Is.True);

            lifecycle.SetPaused(true);
            lifecycle.SetFocused(false);
            Assert.That(hub.TryGetSection("lifecycle", out var inactiveSec), Is.True);
            var inactive = inactiveSec!.Data!.Value;
            Assert.That(inactive.GetProperty("isPaused").GetBoolean(), Is.True);
            Assert.That(inactive.GetProperty("isFocused").GetBoolean(), Is.False);
            Assert.That(inactive.GetProperty("isQuitting").GetBoolean(), Is.False);
            Assert.That(inactive.GetProperty("isActive").GetBoolean(), Is.False);

            lifecycle.SetPaused(false);
            lifecycle.SetFocused(true);
            lifecycle.NotifyQuitting();
            Assert.That(hub.TryGetSection("lifecycle", out var quittingSec), Is.True);
            var quitting = quittingSec!.Data!.Value;
            Assert.That(quitting.GetProperty("isPaused").GetBoolean(), Is.False);
            Assert.That(quitting.GetProperty("isFocused").GetBoolean(), Is.True);
            Assert.That(quitting.GetProperty("isQuitting").GetBoolean(), Is.True);
            Assert.That(quitting.GetProperty("isActive").GetBoolean(), Is.False);
        }

        [Test]
        public async Task Controls_ExecuteStateChangesAndUpdateInteractabilityOnQuit()
        {
            using var lifecycle = new AppLifecycle();
            using var hub = SignalHost.Create().Build();
            using var binding = lifecycle.BindDebug(hub);

            var lowMemoryCount = 0;
            var quittingCount = 0;
            lifecycle.LowMemory += () => lowMemoryCount++;
            lifecycle.Quitting += () => quittingCount++;

            Assert.That(hub.TryGetNode("lifecycle.paused", out var pausedNode), Is.True);
            Assert.That(pausedNode!.Kind, Is.EqualTo(SignalNodeKind.Toggle));
            Assert.That(hub.TryGetNode("lifecycle.focused", out var focusedNode), Is.True);
            Assert.That(focusedNode!.Kind, Is.EqualTo(SignalNodeKind.Toggle));
            Assert.That(hub.TryGetNode("lifecycle.lowMemory", out var lowMemoryNode), Is.True);
            Assert.That(lowMemoryNode!.Kind, Is.EqualTo(SignalNodeKind.Button));
            Assert.That(hub.TryGetNode("lifecycle.quit", out var quitNode), Is.True);
            Assert.That(quitNode!.Kind, Is.EqualTo(SignalNodeKind.Button));

            Assert.That(lowMemoryNode.IsEnabled, Is.True);
            Assert.That(quitNode.IsEnabled, Is.True);

            var pauseResult = await hub.SetValueAsync("lifecycle.paused", true);
            Assert.That(pauseResult.IsSuccess, Is.True);
            Assert.That(lifecycle.IsPaused, Is.True);
            Assert.That(lifecycle.IsActive, Is.False);

            var unpauseResult = await hub.SetValueAsync("lifecycle.paused", false);
            Assert.That(unpauseResult.IsSuccess, Is.True);
            Assert.That(lifecycle.IsPaused, Is.False);

            var unfocusResult = await hub.SetValueAsync("lifecycle.focused", false);
            Assert.That(unfocusResult.IsSuccess, Is.True);
            Assert.That(lifecycle.IsFocused, Is.False);
            Assert.That(lifecycle.IsActive, Is.False);

            var focusResult = await hub.SetValueAsync("lifecycle.focused", true);
            Assert.That(focusResult.IsSuccess, Is.True);
            Assert.That(lifecycle.IsFocused, Is.True);
            Assert.That(lifecycle.IsActive, Is.True);

            var lowMemoryResult = await hub.InvokeAsync("lifecycle.lowMemory");
            Assert.That(lowMemoryResult.IsSuccess, Is.True);
            Assert.That(lowMemoryCount, Is.EqualTo(1));

            var quitResult = await hub.InvokeAsync("lifecycle.quit");
            Assert.That(quitResult.IsSuccess, Is.True);
            Assert.That(lifecycle.IsQuitting, Is.True);
            Assert.That(quittingCount, Is.EqualTo(1));

            Assert.That(hub.TryGetNode("lifecycle.lowMemory", out var lowMemAfter) && !lowMemAfter!.IsEnabled, Is.True);
            Assert.That(hub.TryGetNode("lifecycle.quit", out var quitAfter) && !quitAfter!.IsEnabled, Is.True);

            var lowMemoryAfterQuit = await hub.InvokeAsync("lifecycle.lowMemory");
            Assert.That(lowMemoryAfterQuit.IsSuccess, Is.False);
            Assert.That(lowMemoryAfterQuit.Result.ErrorCode, Is.EqualTo("NodeDisabled"));
            Assert.That(lowMemoryCount, Is.EqualTo(1));

            var quitAfterQuit = await hub.InvokeAsync("lifecycle.quit");
            Assert.That(quitAfterQuit.IsSuccess, Is.False);
            Assert.That(quitAfterQuit.Result.ErrorCode, Is.EqualTo("NodeDisabled"));
            Assert.That(quittingCount, Is.EqualTo(1));
        }

        [Test]
        public void DebugAssembly_ExposesOnlyLifecycleDebugExtensions()
        {
            var exportedTypes = typeof(LifecycleDebugExtensions)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace == "UnityKits.Lifecycle.Debug")
                .ToArray();

            Assert.That(exportedTypes, Is.EquivalentTo(new[] { typeof(LifecycleDebugExtensions) }));
        }
    }
}
