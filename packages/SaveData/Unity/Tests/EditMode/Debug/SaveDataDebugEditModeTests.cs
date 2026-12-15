#if UNITYKITS_SAVEDATA_DEBUG
using System;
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
            await Task.Delay(20);
            Assert.That(session.IsDirty, Is.False);

            session.Profile.Replace(new UnityTestProfile { Name = "UnsavedHero", Level = 99 });
            Assert.That(session.IsDirty, Is.True);

            var reloadResult = await hub.InvokeAsync("savedata.reload");
            Assert.That(reloadResult.IsSuccess, Is.True);
            await Task.Delay(20);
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
