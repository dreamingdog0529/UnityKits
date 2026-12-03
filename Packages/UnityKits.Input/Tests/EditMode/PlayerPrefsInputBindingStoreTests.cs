using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    public sealed class PlayerPrefsInputBindingStoreTests
    {
        private const string TestKey = "UnityKits.Input.Tests.PlayerPrefsInputBindingStore";

        [SetUp]
        public void SetUp()
        {
            PlayerPrefs.DeleteKey(TestKey);
            PlayerPrefs.Save();
        }

        [TearDown]
        public void TearDown()
        {
            PlayerPrefs.DeleteKey(TestKey);
            PlayerPrefs.Save();
        }

        [Test]
        public void Load_WithoutSavedData_ReturnsNull()
        {
            var store = new PlayerPrefsInputBindingStore(TestKey);

            Assert.That(store.Load(), Is.Null);
        }

        [Test]
        public void SaveAndLoad_RoundTripsJson()
        {
            var store = new PlayerPrefsInputBindingStore(TestKey);

            store.Save("{\"bindings\":[]}");

            Assert.That(store.Load(), Is.EqualTo("{\"bindings\":[]}"));
            Assert.That(new PlayerPrefsInputBindingStore(TestKey).Load(), Is.EqualTo("{\"bindings\":[]}"));
        }

        [Test]
        public void Clear_RemovesSavedData()
        {
            var store = new PlayerPrefsInputBindingStore(TestKey);
            store.Save("{}");

            store.Clear();

            Assert.That(store.Load(), Is.Null);
            Assert.That(PlayerPrefs.HasKey(TestKey), Is.False);
        }

        [Test]
        public void Save_ThroughService_RoundTripsBindingOverride()
        {
            var store = new PlayerPrefsInputBindingStore(TestKey);
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, store, Microsoft.Extensions.Logging.Abstractions.NullLogger<InputConfigService>.Instance);
            var jump = master.Player.Jump;
            var index = -1;
            for (var i = 0; i < jump.bindings.Count; i++)
            {
                if (jump.bindings[i].path == "<Keyboard>/space")
                    index = i;
            }

            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            jump.ApplyBindingOverride(index, "<Keyboard>/f");
            service.Save();

            var loadedMaster = new TestInputMaster();
            var loadedService = new InputConfigService(loadedMaster.Asset, new PlayerPrefsInputBindingStore(TestKey), Microsoft.Extensions.Logging.Abstractions.NullLogger<InputConfigService>.Instance);
            loadedService.Load();

            Assert.That(loadedMaster.Player.Jump.bindings[index].effectivePath, Is.EqualTo("<Keyboard>/f"));
        }
    }
}
