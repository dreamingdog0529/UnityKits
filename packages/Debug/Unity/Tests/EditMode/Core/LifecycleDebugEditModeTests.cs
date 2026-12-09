using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug;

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
            var hub = new DebugHub();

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
            var hub = new DebugHub();

            var binding = lifecycle.BindDebug(hub, sectionName: "custom.lifecycle", controlPrefix: "custom.lc");

            Assert.That(hub.CaptureSection("custom.lifecycle"), Is.Not.Null);
            Assert.That(hub.Controls.Count, Is.EqualTo(4));
            Assert.That(hub.Controls.Contains("custom.lc.paused"), Is.True);
            Assert.That(hub.Controls.Contains("custom.lc.focused"), Is.True);
            Assert.That(hub.Controls.Contains("custom.lc.lowMemory"), Is.True);
            Assert.That(hub.Controls.Contains("custom.lc.quit"), Is.True);

            binding.Dispose();

            Assert.That(hub.CaptureSection("custom.lifecycle"), Is.Null);
            Assert.That(hub.Controls.Count, Is.EqualTo(0));
            Assert.That(hub.Controls.Contains("custom.lc.paused"), Is.False);
            Assert.That(hub.Controls.Contains("custom.lc.focused"), Is.False);
            Assert.That(hub.Controls.Contains("custom.lc.lowMemory"), Is.False);
            Assert.That(hub.Controls.Contains("custom.lc.quit"), Is.False);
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
            var hub = new DebugHub();

            using var binding = readOnly.BindDebug(hub);

            var snapshot = hub.CaptureSection("lifecycle");
            Assert.That(snapshot, Is.Not.Null);
            Assert.That(snapshot!.Data.HasValue, Is.True);
            var data = snapshot.Data!.Value;
            Assert.That(data.GetProperty("isPaused").GetBoolean(), Is.True);
            Assert.That(data.GetProperty("isFocused").GetBoolean(), Is.True);
            Assert.That(data.GetProperty("isQuitting").GetBoolean(), Is.False);
            Assert.That(data.GetProperty("isActive").GetBoolean(), Is.False);
            Assert.That(hub.Controls.Count, Is.EqualTo(0));
        }

        [Test]
        public void CaptureSnapshot_ExposesAllFourFieldsAcrossStateTransitions()
        {
            using var lifecycle = new AppLifecycle();
            var hub = new DebugHub();
            using var binding = lifecycle.BindDebug(hub);

            var initial = hub.CaptureSection("lifecycle")!.Data!.Value;
            Assert.That(initial.GetProperty("isPaused").GetBoolean(), Is.False);
            Assert.That(initial.GetProperty("isFocused").GetBoolean(), Is.True);
            Assert.That(initial.GetProperty("isQuitting").GetBoolean(), Is.False);
            Assert.That(initial.GetProperty("isActive").GetBoolean(), Is.True);

            lifecycle.SetPaused(true);
            lifecycle.SetFocused(false);
            var inactive = hub.CaptureSection("lifecycle")!.Data!.Value;
            Assert.That(inactive.GetProperty("isPaused").GetBoolean(), Is.True);
            Assert.That(inactive.GetProperty("isFocused").GetBoolean(), Is.False);
            Assert.That(inactive.GetProperty("isQuitting").GetBoolean(), Is.False);
            Assert.That(inactive.GetProperty("isActive").GetBoolean(), Is.False);

            lifecycle.SetPaused(false);
            lifecycle.SetFocused(true);
            lifecycle.NotifyQuitting();
            var quitting = hub.CaptureSection("lifecycle")!.Data!.Value;
            Assert.That(quitting.GetProperty("isPaused").GetBoolean(), Is.False);
            Assert.That(quitting.GetProperty("isFocused").GetBoolean(), Is.True);
            Assert.That(quitting.GetProperty("isQuitting").GetBoolean(), Is.True);
            Assert.That(quitting.GetProperty("isActive").GetBoolean(), Is.False);
        }

        [Test]
        public void Controls_ExecuteStateChangesAndUpdateInteractabilityOnQuit()
        {
            using var lifecycle = new AppLifecycle();
            var hub = new DebugHub();
            using var binding = lifecycle.BindDebug(hub);

            var lowMemoryCount = 0;
            var quittingCount = 0;
            lifecycle.LowMemory += () => lowMemoryCount++;
            lifecycle.Quitting += () => quittingCount++;

            Assert.That(hub.Controls.TryGet("lifecycle.paused", out var pausedControl), Is.True);
            Assert.That(pausedControl, Is.InstanceOf<DebugToggle>());
            Assert.That(hub.Controls.TryGet("lifecycle.focused", out var focusedControl), Is.True);
            Assert.That(focusedControl, Is.InstanceOf<DebugToggle>());
            Assert.That(hub.Controls.TryGet("lifecycle.lowMemory", out var lowMemoryControl), Is.True);
            Assert.That(lowMemoryControl, Is.InstanceOf<DebugButton>());
            Assert.That(hub.Controls.TryGet("lifecycle.quit", out var quitControl), Is.True);
            Assert.That(quitControl, Is.InstanceOf<DebugButton>());

            var lowMemoryButton = (DebugButton)lowMemoryControl!;
            var quitButton = (DebugButton)quitControl!;

            Assert.That(lowMemoryButton.IsInteractable, Is.True);
            Assert.That(quitButton.IsInteractable, Is.True);

            var pauseResult = hub.SetValue("lifecycle.paused", true);
            Assert.That(pauseResult.IsSuccess, Is.True);
            Assert.That(lifecycle.IsPaused, Is.True);
            Assert.That(lifecycle.IsActive, Is.False);

            var unpauseResult = hub.SetValue("lifecycle.paused", false);
            Assert.That(unpauseResult.IsSuccess, Is.True);
            Assert.That(lifecycle.IsPaused, Is.False);

            var unfocusResult = hub.SetValue("lifecycle.focused", false);
            Assert.That(unfocusResult.IsSuccess, Is.True);
            Assert.That(lifecycle.IsFocused, Is.False);
            Assert.That(lifecycle.IsActive, Is.False);

            var focusResult = hub.SetValue("lifecycle.focused", true);
            Assert.That(focusResult.IsSuccess, Is.True);
            Assert.That(lifecycle.IsFocused, Is.True);
            Assert.That(lifecycle.IsActive, Is.True);

            var lowMemoryResult = hub.Invoke("lifecycle.lowMemory");
            Assert.That(lowMemoryResult.IsSuccess, Is.True);
            Assert.That(lowMemoryCount, Is.EqualTo(1));

            var quitResult = hub.Invoke("lifecycle.quit");
            Assert.That(quitResult.IsSuccess, Is.True);
            Assert.That(lifecycle.IsQuitting, Is.True);
            Assert.That(quittingCount, Is.EqualTo(1));

            Assert.That(lowMemoryButton.IsInteractable, Is.False);
            Assert.That(quitButton.IsInteractable, Is.False);

            var lowMemoryAfterQuit = hub.Invoke("lifecycle.lowMemory");
            Assert.That(lowMemoryAfterQuit.IsSuccess, Is.False);
            Assert.That(lowMemoryAfterQuit.Error, Is.EqualTo(DebugControlError.NotInteractable));
            Assert.That(lowMemoryCount, Is.EqualTo(1));

            var quitAfterQuit = hub.Invoke("lifecycle.quit");
            Assert.That(quitAfterQuit.IsSuccess, Is.False);
            Assert.That(quitAfterQuit.Error, Is.EqualTo(DebugControlError.NotInteractable));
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
