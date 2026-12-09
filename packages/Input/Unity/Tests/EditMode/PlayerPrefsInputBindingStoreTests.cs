using System;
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
        public void Constructor_NullOrWhiteSpaceKey_ThrowsArgumentException()
        {
            Assert.Throws<ArgumentException>(() => new PlayerPrefsInputBindingStore(null!));
            Assert.Throws<ArgumentException>(() => new PlayerPrefsInputBindingStore(""));
            Assert.Throws<ArgumentException>(() => new PlayerPrefsInputBindingStore("   "));
        }

        [Test]
        public void LoadOverridesJson_WithoutSavedData_ReturnsNull()
        {
            var store = new PlayerPrefsInputBindingStore(TestKey);

            Assert.That(store.LoadOverridesJson(), Is.Null);
        }

        [Test]
        public void SaveOverridesJson_NullJson_ThrowsArgumentNullException()
        {
            var store = new PlayerPrefsInputBindingStore(TestKey);

            Assert.Throws<ArgumentNullException>(() => store.SaveOverridesJson(null!));
        }

        [Test]
        public void SaveOverridesJsonAndLoadOverridesJson_RoundTripsJson()
        {
            var store = new PlayerPrefsInputBindingStore(TestKey);

            store.SaveOverridesJson("{\"bindings\":[]}");

            Assert.That(store.LoadOverridesJson(), Is.EqualTo("{\"bindings\":[]}"));
            Assert.That(new PlayerPrefsInputBindingStore(TestKey).LoadOverridesJson(), Is.EqualTo("{\"bindings\":[]}"));
        }

        [Test]
        public void Clear_RemovesSavedData()
        {
            var store = new PlayerPrefsInputBindingStore(TestKey);
            store.SaveOverridesJson("{}");

            store.Clear();

            Assert.That(store.LoadOverridesJson(), Is.Null);
            Assert.That(PlayerPrefs.HasKey(TestKey), Is.False);
        }

        [Test]
        public void Save_ThroughService_RoundTripsBindingOverride()
        {
            var store = new PlayerPrefsInputBindingStore(TestKey);
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, store);
            var jump = master.Player.Jump;
            var index = -1;
            for (var i = 0; i < jump.bindings.Count; i++)
            {
                if (jump.bindings[i].path == "<Keyboard>/space")
                    index = i;
            }

            Assert.That(index, Is.GreaterThanOrEqualTo(0));
            jump.ApplyBindingOverride(index, "<Keyboard>/f");
            service.Bindings.Save();

            using var loadedMaster = new TestInputMaster();
            using var loadedService = new InputService(loadedMaster.Asset, new PlayerPrefsInputBindingStore(TestKey));
            loadedService.Bindings.Load();

            Assert.That(loadedMaster.Player.Jump.bindings[index].effectivePath, Is.EqualTo("<Keyboard>/f"));
        }
    }
}
