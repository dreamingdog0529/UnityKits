#if UNITYKITS_SAVEDATA_DEBUG
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug.Signals;
using UnityKits.SaveData.Debug;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Unity.Tests.EditMode
{
    public sealed class SaveDataDebugEditModeTests
    {
        [Test]
        public async Task DebugAdapter_BindDebug_CapturesSnapshotAndInvokesResetControl()
        {
            using var hub = SignalHost.Create().Build();
            var session = new UnityTestSession(SaveBackend.InMemory());
            using var binding = session.BindDebug(hub, sectionName: "savedata", controlPrefix: "savedata");

            await session.LoadAsync();
            session.Profile.Replace(new UnityTestProfile { Name = "DebugHero", Level = 33 });

            hub.TryGetSection("savedata", out var section);
            Assert.That(section, Is.Not.Null);
            Assert.That(section!.Data.HasValue, Is.True);
            var elem = section.Data!.Value;
            Assert.That(elem.GetProperty("isLoaded").GetBoolean(), Is.True);
            Assert.That(elem.GetProperty("isDirty").GetBoolean(), Is.True);
            Assert.That(elem.GetProperty("loadCount").GetInt32(), Is.EqualTo(1));

            var result = await hub.InvokeAsync("savedata.resetToDefaults");
            Assert.That(result.IsSuccess, Is.True);

            Assert.That(session.Profile.Value.Name, Is.EqualTo("Hero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(1));
        }

        [Test]
        public async Task DebugAdapter_BindDebug_CommitReloadAndDisposeCleanup()
        {
            using var hub = SignalHost.Create().Build();
            var backend = SaveBackend.InMemory();
            var session = new UnityTestSession(backend);
            var binding = session.BindDebug(hub, sectionName: "savedata", controlPrefix: "savedata");

            session.Profile.Replace(new UnityTestProfile { Name = "CommittedHero", Level = 12 });
            var commitResult = await hub.InvokeAsync("savedata.commit");
            Assert.That(commitResult.IsSuccess, Is.True);
            await WaitUntilAsync(() =>
                hub.TryGetSection("savedata", out var s)
                && !s!.Data!.Value.GetProperty("isOperationRunning").GetBoolean()
                && s.Data.Value.GetProperty("lastOperationId").GetInt64() == 1
            );
            Assert.That(session.IsDirty, Is.False);

            session.Profile.Replace(new UnityTestProfile { Name = "UnsavedHero", Level = 99 });
            Assert.That(session.IsDirty, Is.True);

            var reloadResult = await hub.InvokeAsync("savedata.reload");
            Assert.That(reloadResult.IsSuccess, Is.True);
            await WaitUntilAsync(() =>
                hub.TryGetSection("savedata", out var s)
                && !s!.Data!.Value.GetProperty("isOperationRunning").GetBoolean()
                && s.Data.Value.GetProperty("lastOperationId").GetInt64() == 2
            );
            Assert.That(session.Profile.Value.Name, Is.EqualTo("CommittedHero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(12));

            var resetResult = await hub.InvokeAsync("savedata.resetToDefaults");
            Assert.That(resetResult.IsSuccess, Is.True);
            Assert.That(session.Profile.Value.Name, Is.EqualTo("Hero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(1));

            binding.Dispose();

            Assert.That(hub.TryGetSection("savedata", out _), Is.False);
            Assert.That((await hub.InvokeAsync("savedata.commit")).IsSuccess, Is.False);
            Assert.That((await hub.InvokeAsync("savedata.reload")).IsSuccess, Is.False);
            Assert.That((await hub.InvokeAsync("savedata.resetToDefaults")).IsSuccess, Is.False);
        }

        [Test]
        public async Task DebugAdapter_ReloadControl_DiscardsDirtyChangesWhileNormalLoadRejectsDirty()
        {
            using var hub = SignalHost.Create().Build();
            var backend = SaveBackend.InMemory();
            var session = new UnityTestSession(backend);
            using var binding = session.BindDebug(hub, sectionName: "savedata", controlPrefix: "savedata");

            session.Profile.Replace(new UnityTestProfile { Name = "SavedHero", Level = 10 });
            await session.CommitAsync();

            session.Profile.Replace(new UnityTestProfile { Name = "DirtyHero", Level = 99 });
            Assert.That(session.IsDirty, Is.True);

            Assert.ThrowsAsync<InvalidOperationException>(async () => await session.LoadAsync());
            Assert.That(session.Profile.Value.Name, Is.EqualTo("DirtyHero"));
            Assert.That(session.IsDirty, Is.True);

            var reloadResult = await hub.InvokeAsync("savedata.reload");
            Assert.That(reloadResult.IsSuccess, Is.True);
            await Task.Delay(50);

            Assert.That(session.IsDirty, Is.False);
            Assert.That(session.Profile.Value.Name, Is.EqualTo("SavedHero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(10));
        }

        [Test]
        public async Task DebugAdapter_ReloadControl_PreparationFailurePreservesDirtyChanges()
        {
            using var hub = SignalHost.Create().Build();
            var inner = SaveBackend.InMemory();
            var backend = new FailingReadBackend(inner);
            var session = new UnityTestSession(backend);
            using var binding = session.BindDebug(hub, sectionName: "savedata", controlPrefix: "savedata");

            session.Profile.Replace(new UnityTestProfile { Name = "SavedHero", Level = 10 });
            await session.CommitAsync();

            session.Profile.Replace(new UnityTestProfile { Name = "UnsavedHero", Level = 77 });
            backend.FailNextRead = true;

            var reloadResult = await hub.InvokeAsync("savedata.reload");
            Assert.That(reloadResult.IsSuccess, Is.True);
            await Task.Delay(50);

            Assert.That(session.IsDirty, Is.True);
            Assert.That(session.Profile.Value.Name, Is.EqualTo("UnsavedHero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(77));
        }

        [Test]
        public async Task DebugAdapter_AsyncCommitAndReloadFailure_ObservedToTerminalFailedStateAndDisablesResetWhileRunning()
        {
            using var hub = SignalHost.Create().Build();
            var inner = SaveBackend.InMemory();
            var backend = new SynchronizedFailingBackend(inner);
            var session = new UnityTestSession(backend);
            using var binding = session.BindDebug(hub, sectionName: "savedata", controlPrefix: "savedata");

            Assert.That(hub.TryGetNode("savedata.reload", out var reloadNode), Is.True);
            Assert.That(reloadNode!.Label, Is.EqualTo("Reload (Discard Unsaved)"));

            session.Profile.Replace(new UnityTestProfile { Name = "SavedHero", Level = 10 });
            await session.CommitAsync();

            session.Profile.Replace(new UnityTestProfile { Name = "PendingCommitFailure", Level = 20 });
            backend.ArmNextWriteFailure("Simulated commit failure.");

            var commitAccepted = await hub.InvokeAsync("savedata.commit");
            Assert.That(commitAccepted.IsSuccess, Is.True);

            await WaitWithTimeoutAsync(backend.WriteEntered.Task);

            // Reset must be disabled while an async save operation is in flight.
            Assert.That(hub.TryGetNode("savedata.resetToDefaults", out var resetWhileCommit), Is.True);
            Assert.That(resetWhileCommit!.IsEnabled, Is.False);
            Assert.That(hub.TryGetSection("savedata", out var runningCommitSection), Is.True);
            Assert.That(runningCommitSection!.Data!.Value.GetProperty("isOperationRunning").GetBoolean(), Is.True);

            backend.ReleaseWrite.TrySetResult(true);
            await WaitUntilAsync(() =>
                hub.TryGetSection("savedata", out var s)
                && !s!.Data!.Value.GetProperty("isOperationRunning").GetBoolean()
                && s.Data.Value.GetProperty("lastOperationId").GetInt64() == 1
            );

            Assert.That(hub.TryGetSection("savedata", out var failedCommitSection), Is.True);
            var commitData = failedCommitSection!.Data!.Value;
            Assert.That(commitData.GetProperty("isOperationRunning").GetBoolean(), Is.False);
            Assert.That(commitData.GetProperty("lastOperation").GetString(), Is.EqualTo("commit"));
            Assert.That(commitData.GetProperty("lastOperationState").GetString(), Is.EqualTo("failed"));
            Assert.That(commitData.GetProperty("lastOperationError").GetString(), Is.Not.Null.And.Not.Empty);

            Assert.That(hub.TryGetNode("savedata.resetToDefaults", out var resetAfterCommit), Is.True);
            Assert.That(resetAfterCommit!.IsEnabled, Is.True);

            backend.ArmNextReadFailure("Simulated reload failure.");
            var reloadAccepted = await hub.InvokeAsync("savedata.reload");
            Assert.That(reloadAccepted.IsSuccess, Is.True);

            await WaitWithTimeoutAsync(backend.ReadEntered.Task);

            Assert.That(hub.TryGetNode("savedata.resetToDefaults", out var resetWhileReload), Is.True);
            Assert.That(resetWhileReload!.IsEnabled, Is.False);

            backend.ReleaseRead.TrySetResult(true);
            await WaitUntilAsync(() =>
                hub.TryGetSection("savedata", out var s)
                && !s!.Data!.Value.GetProperty("isOperationRunning").GetBoolean()
                && s.Data.Value.GetProperty("lastOperationId").GetInt64() == 2
            );

            Assert.That(hub.TryGetSection("savedata", out var failedReloadSection), Is.True);
            var reloadData = failedReloadSection!.Data!.Value;
            Assert.That(reloadData.GetProperty("isOperationRunning").GetBoolean(), Is.False);
            Assert.That(reloadData.GetProperty("lastOperation").GetString(), Is.EqualTo("reload"));
            Assert.That(reloadData.GetProperty("lastOperationState").GetString(), Is.EqualTo("failed"));
            Assert.That(reloadData.GetProperty("lastOperationError").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(session.IsDirty, Is.True);
            Assert.That(session.Profile.Value.Name, Is.EqualTo("PendingCommitFailure"));
        }

        private static async Task WaitWithTimeoutAsync(Task task, int timeoutMilliseconds = 5000)
        {
            var timeout = Task.Delay(timeoutMilliseconds);
            var completed = await Task.WhenAny(task, timeout).ConfigureAwait(false);
            if (!ReferenceEquals(completed, task))
                Assert.Fail($"Timed out waiting for task after {timeoutMilliseconds}ms.");
            await task.ConfigureAwait(false);
        }

        private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMilliseconds = 5000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
            while (!condition())
            {
                if (DateTime.UtcNow >= deadline)
                    Assert.Fail($"Timed out waiting for condition after {timeoutMilliseconds}ms.");
                await Task.Delay(5).ConfigureAwait(false);
            }
        }

        private sealed class SynchronizedFailingBackend : ISaveBackend
        {
            private readonly ISaveBackend _inner;
            private string? _nextReadError;
            private string? _nextWriteError;

            public SynchronizedFailingBackend(ISaveBackend inner) => _inner = inner;

            public TaskCompletionSource<bool> ReadEntered { get; private set; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource<bool> ReleaseRead { get; private set; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource<bool> WriteEntered { get; private set; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource<bool> ReleaseWrite { get; private set; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public void ArmNextReadFailure(string message)
            {
                _nextReadError = message;
                ReadEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                ReleaseRead = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            public void ArmNextWriteFailure(string message)
            {
                _nextWriteError = message;
                WriteEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                ReleaseWrite = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
            {
                var error = _nextReadError;
                if (error is not null)
                {
                    _nextReadError = null;
                    ReadEntered.TrySetResult(true);
                    await ReleaseRead.Task.ConfigureAwait(false);
                    throw new InvalidOperationException(error);
                }

                return await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
            {
                var error = _nextWriteError;
                if (error is not null)
                {
                    _nextWriteError = null;
                    WriteEntered.TrySetResult(true);
                    await ReleaseWrite.Task.ConfigureAwait(false);
                    throw new IOException(error);
                }

                await _inner.WriteAsync(bundle, cancellationToken).ConfigureAwait(false);
            }
        }

        private sealed class FailingReadBackend : ISaveBackend
        {
            private readonly ISaveBackend _inner;

            public FailingReadBackend(ISaveBackend inner) => _inner = inner;

            public bool FailNextRead { get; set; }

            public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
            {
                if (FailNextRead)
                    throw new InvalidOperationException("Simulated read failure.");
                return _inner.ReadAsync(cancellationToken);
            }

            public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) =>
                _inner.WriteAsync(bundle, cancellationToken);
        }
    }
}
#endif
