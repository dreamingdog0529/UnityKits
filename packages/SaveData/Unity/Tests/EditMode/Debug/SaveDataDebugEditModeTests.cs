#if UNITYKITS_SAVEDATA_DEBUG
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Debug;
using UnityKits.SaveData.Debug;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Unity.Tests.EditMode
{
    public sealed class SaveDataDebugEditModeTests
    {
        [Test]
        public async Task DebugAdapter_BindDebug_CapturesSnapshotAndInvokesResetControl()
        {
            var hub = new DebugHub();
            var session = new UnityTestSession(SaveBackend.InMemory());
            using var binding = session.BindDebug(hub, sectionName: "savedata", controlPrefix: "savedata");

            await session.LoadAsync();
            session.Profile.Replace(new UnityTestProfile { Name = "DebugHero", Level = 33 });

            var section = hub.CaptureSection("savedata");
            Assert.That(section, Is.Not.Null);
            Assert.That(section!.Data.HasValue, Is.True);
            var elem = section.Data!.Value;
            Assert.That(elem.GetProperty("isLoaded").GetBoolean(), Is.True);
            Assert.That(elem.GetProperty("isDirty").GetBoolean(), Is.True);
            Assert.That(elem.GetProperty("loadCount").GetInt32(), Is.EqualTo(1));

            var result = hub.Invoke("savedata.resetToDefaults");
            Assert.That(result.IsSuccess, Is.True);

            Assert.That(session.Profile.Value.Name, Is.EqualTo("Hero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(1));
        }

        [Test]
        public async Task DebugAdapter_BindDebug_CommitReloadAndDisposeCleanup()
        {
            var hub = new DebugHub();
            var backend = SaveBackend.InMemory();
            var session = new UnityTestSession(backend);
            var binding = session.BindDebug(hub, sectionName: "savedata", controlPrefix: "savedata");

            session.Profile.Replace(new UnityTestProfile { Name = "CommittedHero", Level = 12 });
            var commitResult = hub.Invoke("savedata.commit");
            Assert.That(commitResult.IsSuccess, Is.True);
            await Task.Delay(20);
            Assert.That(session.IsDirty, Is.False);

            session.Profile.Replace(new UnityTestProfile { Name = "UnsavedHero", Level = 99 });
            Assert.That(session.IsDirty, Is.True);

            var reloadResult = hub.Invoke("savedata.reload");
            Assert.That(reloadResult.IsSuccess, Is.True);
            await Task.Delay(20);
            Assert.That(session.Profile.Value.Name, Is.EqualTo("CommittedHero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(12));

            var resetResult = hub.Invoke("savedata.resetToDefaults");
            Assert.That(resetResult.IsSuccess, Is.True);
            Assert.That(session.Profile.Value.Name, Is.EqualTo("Hero"));
            Assert.That(session.Profile.Value.Level, Is.EqualTo(1));

            binding.Dispose();

            Assert.That(hub.CaptureSection("savedata"), Is.Null);
            Assert.That(hub.Invoke("savedata.commit").IsSuccess, Is.False);
            Assert.That(hub.Invoke("savedata.reload").IsSuccess, Is.False);
            Assert.That(hub.Invoke("savedata.resetToDefaults").IsSuccess, Is.False);
        }
    }
}
#endif
