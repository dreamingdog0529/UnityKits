using System;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    public sealed class InputServiceTests
    {
        [Test]
        public void Constructor_NullAsset_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new InputService(null!));
        }

        [Test]
        public void Constructor_StartsWithAllMapsDisabledAndNoActiveMaps()
        {
            var master = new TestInputMaster();
            master.Asset.Enable();

            using var service = new InputService(master.Asset);

            Assert.That(service.ActiveMaps, Is.Empty);
            Assert.That(service.IsSuppressed, Is.False);
            Assert.That(((InputActionMap)master.Player).enabled, Is.False);
            Assert.That(((InputActionMap)master.UI).enabled, Is.False);
        }

        [Test]
        public void CreateFromTemplate_ClonesAssetAndDestroysCloneOnDispose()
        {
            var template = new TestInputMaster().Asset;
            InputActionAsset clonedAsset;

            using (var service = InputService.FromTemplate(template).Build())
            {
                clonedAsset = service.Asset;
                Assert.That(clonedAsset, Is.Not.SameAs(template));

                service.SwitchMap("Player");
                Assert.That(clonedAsset.FindActionMap("Player")!.enabled, Is.True);
                Assert.That(template.FindActionMap("Player")!.enabled, Is.False);
            }

            Assert.That(clonedAsset == null, Is.True);
            Assert.That(template != null, Is.True);
        }

        [Test]
        public void Dispose_WhenOwnsAssetFalse_DisablesMapsWithoutDestroyingAsset()
        {
            var master = new TestInputMaster();
            var service = new InputService(master.Asset, ownsAsset: false);
            service.SwitchMap(master.Player);

            service.Dispose();
            service.Dispose();

            Assert.That(master.Asset != null, Is.True);
            Assert.That(((InputActionMap)master.Player).enabled, Is.False);
            Assert.That(service.ActiveMaps, Is.Empty);
        }

        [Test]
        public void HandleResolution_ByActionAndByName_ResolvesValidHandles()
        {
            var master = new TestInputMaster();
            using var service = new InputService(master.Asset);

            var jumpByAction = service.GetButton(master.Player.Jump);
            var jumpByName = service.GetButton("Player", "Jump");
            var tryFound = service.TryGetButton("Player", "Jump", out var jumpByTry);
            var tryMissing = service.TryGetButton("Player", "DoesNotExist", out var missingButton);

            var moveByAction = service.GetValue<Vector2>(master.Player.Move);
            var moveByName = service.GetValue<Vector2>("Player", "Move");
            var tryValueFound = service.TryGetValue<Vector2>("Player", "Move", out var moveByTry);
            var tryValueMissing = service.TryGetValue<Vector2>("MissingMap", "Move", out var missingValue);

            Assert.That(jumpByAction.IsValid, Is.True);
            Assert.That(jumpByAction.Name, Is.EqualTo("Jump"));
            Assert.That(jumpByName.IsValid, Is.True);
            Assert.That(jumpByName.Name, Is.EqualTo("Jump"));
            Assert.That(tryFound, Is.True);
            Assert.That(jumpByTry.IsValid, Is.True);
            Assert.That(tryMissing, Is.False);
            Assert.That(missingButton.IsValid, Is.False);

            Assert.That(moveByAction.IsValid, Is.True);
            Assert.That(moveByAction.Name, Is.EqualTo("Move"));
            Assert.That(moveByName.IsValid, Is.True);
            Assert.That(tryValueFound, Is.True);
            Assert.That(moveByTry.IsValid, Is.True);
            Assert.That(tryValueMissing, Is.False);
            Assert.That(missingValue.IsValid, Is.False);
        }

        [Test]
        public void HandleResolution_InvalidActionOrName_ThrowsArgumentException()
        {
            var master = new TestInputMaster();
            var otherMaster = new TestInputMaster();
            using var service = new InputService(master.Asset);

            Assert.Throws<ArgumentException>(() => service.GetMap("Unknown"));
            Assert.Throws<ArgumentException>(() => service.GetButton(otherMaster.Player.Jump));
            Assert.Throws<ArgumentException>(() => service.GetButton("Player", "Unknown"));
            Assert.Throws<ArgumentException>(() => service.GetValue<Vector2>(otherMaster.Player.Move));
            Assert.Throws<ArgumentException>(() => service.GetValue<Vector2>("Unknown", "Move"));
        }

        [Test]
        public void DefaultHandles_PollingReturnsDefaultsAndSubscribeThrowsInvalidOperationException()
        {
            InputButton defaultButton = default;
            InputValue<Vector2> defaultValue = default;

            Assert.That(defaultButton.IsValid, Is.False);
            Assert.That(defaultButton.Name, Is.EqualTo(string.Empty));
            Assert.That(defaultButton.IsEnabled, Is.False);
            Assert.That(defaultButton.IsPressed, Is.False);
            Assert.That(defaultButton.WasPressedThisFrame, Is.False);
            Assert.That(defaultButton.WasReleasedThisFrame, Is.False);
            Assert.That(defaultButton.WasPerformedThisFrame, Is.False);

            Assert.That(defaultValue.IsValid, Is.False);
            Assert.That(defaultValue.Name, Is.EqualTo(string.Empty));
            Assert.That(defaultValue.IsEnabled, Is.False);
            Assert.That(defaultValue.Read(), Is.EqualTo(Vector2.zero));

            Assert.Throws<InvalidOperationException>(() => defaultButton.OnPerformed(() => { }));
            Assert.Throws<InvalidOperationException>(() => defaultValue.OnPerformed((Action<Vector2>)(_ => { })));
        }

        [Test]
        public void SwitchMapAndSwitchMaps_ManageBaseLayerAndEmptySpanDisablesAll()
        {
            var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var changedCount = 0;
            service.ActiveMapsChanged += () => changedCount++;

            service.SwitchMap(master.Player);
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Player }));
            Assert.That(((InputActionMap)master.Player).enabled, Is.True);
            Assert.That(changedCount, Is.EqualTo(1));

            service.SwitchMap("Player");
            Assert.That(changedCount, Is.EqualTo(1));

            service.SwitchMaps(new InputActionMap[] { master.Player, master.Camera });
            Assert.That(service.ActiveMaps, Is.EquivalentTo(new InputActionMap[] { master.Player, master.Camera }));
            Assert.That(((InputActionMap)master.Player).enabled, Is.True);
            Assert.That(((InputActionMap)master.Camera).enabled, Is.True);
            Assert.That(changedCount, Is.EqualTo(2));

            service.SwitchMaps(ReadOnlySpan<InputActionMap>.Empty);
            Assert.That(service.ActiveMaps, Is.Empty);
            Assert.That(((InputActionMap)master.Player).enabled, Is.False);
            Assert.That(((InputActionMap)master.Camera).enabled, Is.False);
            Assert.That(changedCount, Is.EqualTo(3));
        }

        [Test]
        public void PushMap_LifoAndOutOfOrderDisposal_RestoresExpectedLayer()
        {
            var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);

            var uiScope = service.PushMap(master.UI);
            Assert.That(((InputActionMap)master.Player).enabled, Is.False);
            Assert.That(((InputActionMap)master.UI).enabled, Is.True);
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.UI }));

            var cameraScope = service.PushMap(master.Camera);
            Assert.That(((InputActionMap)master.UI).enabled, Is.False);
            Assert.That(((InputActionMap)master.Camera).enabled, Is.True);
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Camera }));

            var changedCount = 0;
            service.ActiveMapsChanged += () => changedCount++;
            uiScope.Dispose();
            Assert.That(((InputActionMap)master.Camera).enabled, Is.True);
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Camera }));
            Assert.That(changedCount, Is.EqualTo(0));

            cameraScope.Dispose();
            Assert.That(((InputActionMap)master.Camera).enabled, Is.False);
            Assert.That(((InputActionMap)master.Player).enabled, Is.True);
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Player }));
            Assert.That(changedCount, Is.EqualTo(1));

            cameraScope.Dispose();
            uiScope.Dispose();
            Assert.That(changedCount, Is.EqualTo(1));
        }

        [Test]
        public void PushMaps_MultipleMaps_ActivatesAllAndRestoresPreviousOnDispose()
        {
            var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);

            using (service.PushMaps(new InputActionMap[] { master.UI, master.Camera }))
            {
                Assert.That(((InputActionMap)master.Player).enabled, Is.False);
                Assert.That(((InputActionMap)master.UI).enabled, Is.True);
                Assert.That(((InputActionMap)master.Camera).enabled, Is.True);
            }

            Assert.That(((InputActionMap)master.Player).enabled, Is.True);
            Assert.That(((InputActionMap)master.UI).enabled, Is.False);
            Assert.That(((InputActionMap)master.Camera).enabled, Is.False);
        }

        [Test]
        public void EnableOverlayMap_PersistsAcrossSwitchesAndRespectsMultipleRegistrations()
        {
            var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);

            var overlay1 = service.EnableOverlayMap(master.Overlay);
            var overlay2 = service.EnableOverlayMap("Overlay");

            Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);

            service.SwitchMap(master.UI);
            Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);
            Assert.That(((InputActionMap)master.UI).enabled, Is.True);

            using (service.PushMap(master.Camera))
            {
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);
                Assert.That(((InputActionMap)master.Camera).enabled, Is.True);
            }

            overlay1.Dispose();
            Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);

            overlay2.Dispose();
            Assert.That(((InputActionMap)master.Overlay).enabled, Is.False);
        }

        [Test]
        public void Suppress_NestedScopes_DisablesAllMapsIncludingOverlaysUntilAllDisposed()
        {
            var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);
            using var overlay = service.EnableOverlayMap(master.Overlay);

            var suppress1 = service.Suppress();
            Assert.That(service.IsSuppressed, Is.True);
            Assert.That(service.ActiveMaps, Is.Empty);
            Assert.That(((InputActionMap)master.Player).enabled, Is.False);
            Assert.That(((InputActionMap)master.Overlay).enabled, Is.False);

            var suppress2 = service.Suppress();
            suppress1.Dispose();
            Assert.That(service.IsSuppressed, Is.True);
            Assert.That(((InputActionMap)master.Player).enabled, Is.False);
            Assert.That(((InputActionMap)master.Overlay).enabled, Is.False);

            suppress1.Dispose();
            Assert.That(service.IsSuppressed, Is.True);

            suppress2.Dispose();
            Assert.That(service.IsSuppressed, Is.False);
            Assert.That(((InputActionMap)master.Player).enabled, Is.True);
            Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);
        }

        [Test]
        public void Subscribe_WithPreCanceledToken_ReturnsNoOpDisposableWithoutAttaching()
        {
            var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var sub1 = jump.OnPerformed(() => { }, cts.Token);
            var sub2 = jump.OnStarted(() => { }, cts.Token);

            Assert.That(sub1, Is.SameAs(sub2));
            Assert.DoesNotThrow(() => sub1.Dispose());
        }

        [Test]
        public void Methods_AfterDispose_ThrowObjectDisposedException()
        {
            var master = new TestInputMaster();
            var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            service.Dispose();

            Assert.Throws<ObjectDisposedException>(() => service.GetMap("Player"));
            Assert.Throws<ObjectDisposedException>(() => service.GetButton(master.Player.Jump));
            Assert.Throws<ObjectDisposedException>(() => service.SwitchMap(master.Player));
            Assert.Throws<ObjectDisposedException>(() => service.PushMap(master.Player));
            Assert.Throws<ObjectDisposedException>(() => service.EnableOverlayMap(master.Overlay));
            Assert.Throws<ObjectDisposedException>(() => service.Suppress());
            Assert.Throws<ObjectDisposedException>(() => jump.OnPerformed(() => { }));
        }

        [Test]
        public void ApplyEffectiveMaps_WhenReenteredFromActiveMapsChanged_KeepsEnabledAndActiveMapsConsistent()
        {
            var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var reentered = false;
            service.ActiveMapsChanged += () =>
            {
                if (!reentered)
                {
                    reentered = true;
                    service.SwitchMap(master.UI);
                }
            };

            service.SwitchMap(master.Player);

            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.UI }));
            Assert.That(((InputActionMap)master.Player).enabled, Is.False);
            Assert.That(((InputActionMap)master.UI).enabled, Is.True);
        }

        [Test]
        public void Suppress_WhenReenteredFromActiveMapsChanged_DoesNotInvertNotificationOrder()
        {
            var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);
            var events = new System.Collections.Generic.List<bool>();
            service.IsSuppressedChanged += v => events.Add(v);

            var s1 = service.Suppress();
            IDisposable? innerSuppress = null;
            service.ActiveMapsChanged += () =>
            {
                if (innerSuppress is null)
                {
                    innerSuppress = service.Suppress();
                }
            };

            s1.Dispose();

            Assert.That(service.IsSuppressed, Is.True);
            Assert.That(events[^1], Is.True);
            innerSuppress?.Dispose();
        }

        [Test]
        public void Dispose_WhenDisposingSubscriberThrows_StillCleansUpMapsAndAsset()
        {
            var templateMaster = new TestInputMaster();
            var service = InputService.FromTemplate(templateMaster.Asset).WithInitialMap("Player").Build();
            var clonedAsset = service.Asset;
            service.Disposing += () => throw new InvalidOperationException("listener boom");

            Assert.Throws<InvalidOperationException>(() => service.Dispose());
            Assert.That(service.IsDisposed, Is.True);
            Assert.That(clonedAsset == null, Is.True);

            UnityEngine.Object.DestroyImmediate(templateMaster.Asset);
        }
    }
}
