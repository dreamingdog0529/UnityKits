using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    public sealed class InputServiceBuilderTests
    {
        [Test]
        public void FromTemplate_FluentChain_LoadsBindingsAndEnablesInitialAndOverlayMaps()
        {
            var templateMaster = new TestInputMaster();
            var savedJson = CreateJumpOverrideJson(templateMaster, "<Keyboard>/g");
            var store = new MemoryStore { Content = savedJson };

            using var service = InputService
                .FromTemplate(templateMaster.Asset)
                .WithBindingStore(store)
                .LoadBindings()
                .WithInitialMap("Player")
                .WithOverlayMap("Overlay")
                .Build();

            Assert.That(service.Asset, Is.Not.SameAs(templateMaster.Asset));
            Assert.That(service.ActiveMaps, Has.Count.EqualTo(2));
            Assert.That(service.GetMap("Player").enabled, Is.True);
            Assert.That(service.GetMap("Overlay").enabled, Is.True);

            var jump = service.GetMap("Player").FindAction("Jump", throwIfNotFound: true)!;
            var hasOverride = false;
            for (var i = 0; i < jump.bindings.Count; i++)
            {
                if (string.Equals(jump.bindings[i].effectivePath, "<Keyboard>/g", StringComparison.OrdinalIgnoreCase))
                {
                    hasOverride = true;
                    break;
                }
            }

            Assert.That(hasOverride, Is.True);
            UnityEngine.Object.DestroyImmediate(templateMaster.Asset);
        }

        [Test]
        public void FromTemplate_WhenBuildFails_DisposesClonedAsset()
        {
            var templateMaster = new TestInputMaster();
            var beforeCount = Resources.FindObjectsOfTypeAll<InputActionAsset>().Length;

            Assert.Throws<ArgumentException>(() =>
                InputService.FromTemplate(templateMaster.Asset).WithInitialMap("DoesNotExist").Build()
            );

            var afterCount = Resources.FindObjectsOfTypeAll<InputActionAsset>().Length;
            Assert.That(afterCount, Is.EqualTo(beforeCount));
            Assert.That(templateMaster.Asset != null, Is.True);
            UnityEngine.Object.DestroyImmediate(templateMaster.Asset);
        }

        [Test]
        public void FromAssetAndFromTemplate_NullAsset_ThrowArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => InputService.FromAsset(null!));
            Assert.Throws<ArgumentNullException>(() => InputService.FromTemplate(null!));
        }

        [Test]
        public void WithInitialMapAndWithOverlayMap_ExternalMap_ThrowsArgumentException()
        {
            var master = new TestInputMaster();
            var otherMaster = new TestInputMaster();

            try
            {
                var builder = InputService.FromAsset(master.Asset);
                Assert.Throws<ArgumentException>(() => builder.WithInitialMap(otherMaster.Player));
                Assert.Throws<ArgumentException>(() => builder.WithOverlayMap(otherMaster.Overlay));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(master.Asset);
                UnityEngine.Object.DestroyImmediate(otherMaster.Asset);
            }
        }

        [Test]
        public void WithInitialMap_MixedOverloads_PreservesOrderAndResolvesClonedAsset()
        {
            var templateMaster = new TestInputMaster();
            try
            {
                using var service = InputService
                    .FromTemplate(templateMaster.Asset)
                    .WithInitialMap("UI")
                    .WithInitialMap(templateMaster.Player)
                    .WithInitialMap("Camera")
                    .Build();

                Assert.That(service.ActiveMaps, Has.Count.EqualTo(3));
                Assert.That(service.ActiveMaps[0].name, Is.EqualTo("UI"));
                Assert.That(service.ActiveMaps[1].name, Is.EqualTo("Player"));
                Assert.That(service.ActiveMaps[2].name, Is.EqualTo("Camera"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(templateMaster.Asset);
            }
        }

        [Test]
        public void FromTemplate_OwnsAssetFalse_ThrowsInvalidOperationException()
        {
            var templateMaster = new TestInputMaster();

            Assert.Throws<InvalidOperationException>(() =>
                InputService.FromTemplate(templateMaster.Asset).OwnsAsset(false)
            );

            UnityEngine.Object.DestroyImmediate(templateMaster.Asset);
        }

        [Test]
        public void SwitchMap_ReplacesActiveBaseMap()
        {
            var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).Build();

            service.SwitchMap(master.Player);
            service.SwitchMap("UI");

            Assert.That(service.ActiveMaps, Has.Count.EqualTo(1));
            Assert.That(service.ActiveMaps[0].name, Is.EqualTo("UI"));
        }

        [Test]
        public void Suppress_FiresIsSuppressedChangedOnlyOnTransitions()
        {
            var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithInitialMap("Player").Build();
            var events = new List<bool>();
            service.IsSuppressedChanged += value => events.Add(value);

            var s1 = service.Suppress();
            var s2 = service.Suppress();
            s1.Dispose();
            s2.Dispose();

            Assert.That(events, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void RebindOptions_FluentHelpers_CreateExpectedCopies()
        {
            var custom = RebindOptions
                .Default.WithCancelControl("<Keyboard>/backspace")
                .WithExcludedControl("<Gamepad>/start")
                .WithSuppressInput(false);

            Assert.That(custom.CancelControlPath, Is.EqualTo("<Keyboard>/backspace"));
            Assert.That(custom.ExcludedControls, Does.Contain("<Gamepad>/start"));
            Assert.That(custom.SuppressInput, Is.False);
            Assert.That(RebindOptions.Default.CancelControlPath, Is.EqualTo("<Keyboard>/escape"));
            Assert.That(RebindOptions.Default.SuppressInput, Is.True);
        }

        private static string CreateJumpOverrideJson(TestInputMaster master, string newPath)
        {
            var jump = master.Player.Jump;
            var index = -1;
            for (var i = 0; i < jump.bindings.Count; i++)
            {
                if (jump.bindings[i].path == "<Keyboard>/space")
                {
                    index = i;
                    break;
                }
            }

            jump.ApplyBindingOverride(index, newPath);
            var json = master.Asset.SaveBindingOverridesAsJson();
            master.Asset.RemoveAllBindingOverrides();
            return json;
        }

        private sealed class MemoryStore : IInputBindingStore
        {
            public string? Content { get; set; }

            public string? LoadOverridesJson() => Content;

            public void SaveOverridesJson(string overridesJson) => Content = overridesJson;

            public void Clear() => Content = null;
        }
    }
}
