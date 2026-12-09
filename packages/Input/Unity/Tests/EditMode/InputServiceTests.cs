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
            using var master = new TestInputMaster();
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
            using var master = new TestInputMaster();
            var template = master.Asset;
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
            using var master = new TestInputMaster();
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
            using var master = new TestInputMaster();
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
            using var master = new TestInputMaster();
            using var otherMaster = new TestInputMaster();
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
            using var master = new TestInputMaster();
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
            using var master = new TestInputMaster();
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
            using var master = new TestInputMaster();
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
            using var master = new TestInputMaster();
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
            using var master = new TestInputMaster();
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
            using var master = new TestInputMaster();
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
            using var master = new TestInputMaster();
            var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            var move = service.GetValue<Vector2>(master.Player.Move);
            service.Dispose();

            Assert.Throws<ObjectDisposedException>(() => service.GetMap("Player"));
            Assert.Throws<ObjectDisposedException>(() => service.GetButton(master.Player.Jump));
            Assert.Throws<ObjectDisposedException>(() => service.GetButton("Player", "Jump"));
            Assert.Throws<ObjectDisposedException>(() => service.TryGetButton("Player", "Jump", out _));
            Assert.Throws<ObjectDisposedException>(() => service.GetValue<Vector2>(master.Player.Move));
            Assert.Throws<ObjectDisposedException>(() => service.GetValue<Vector2>("Player", "Move"));
            Assert.Throws<ObjectDisposedException>(() => service.TryGetValue<Vector2>("Player", "Move", out _));
            Assert.Throws<ObjectDisposedException>(() => service.SwitchMap(master.Player));
            Assert.Throws<ObjectDisposedException>(() => service.SwitchMaps(new InputActionMap[] { master.Player }));
            Assert.Throws<ObjectDisposedException>(() => service.PushMap(master.Player));
            Assert.Throws<ObjectDisposedException>(() => service.PushMaps(new InputActionMap[] { master.Player }));
            Assert.Throws<ObjectDisposedException>(() => service.EnableOverlayMap(master.Overlay));
            Assert.Throws<ObjectDisposedException>(() => service.Suppress());
            Assert.Throws<ObjectDisposedException>(() => jump.OnPerformed(() => { }));
            Assert.Throws<ObjectDisposedException>(() => move.OnPerformed((Action<Vector2>)(_ => { })));
        }

        [Test]
        public void ApplyEffectiveMaps_WhenReenteredFromActiveMapsChanged_KeepsEnabledAndActiveMapsConsistent()
        {
            using var master = new TestInputMaster();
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
            using var master = new TestInputMaster();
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
            using var templateMaster = new TestInputMaster();
            var service = InputService.FromTemplate(templateMaster.Asset).WithInitialMap("Player").Build();
            var clonedAsset = service.Asset;
            service.Disposing += () => throw new InvalidOperationException("listener boom");

            Assert.Throws<InvalidOperationException>(() => service.Dispose());
            Assert.That(service.IsDisposed, Is.True);
            Assert.That(clonedAsset == null, Is.True);
        }

        [Test]
        public void PushMap_WhenActiveMapsChangedThrows_RollsBackScopeAndRestoresMaps()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);

            Action throwingHandler = () => throw new InvalidOperationException("push boom");
            service.ActiveMapsChanged += throwingHandler;

            Assert.Throws<InvalidOperationException>(() => service.PushMap(master.UI));

            service.ActiveMapsChanged -= throwingHandler;
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Player }));
            Assert.That(((InputActionMap)master.Player).enabled, Is.True);
            Assert.That(((InputActionMap)master.UI).enabled, Is.False);

            service.SwitchMap(master.Camera);
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Camera }));
        }

        [Test]
        public void PushMaps_WhenActiveMapsChangedThrows_RollsBackScopeAndRestoresMaps()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);

            Action throwingHandler = () => throw new InvalidOperationException("pushMaps boom");
            service.ActiveMapsChanged += throwingHandler;

            Assert.Throws<InvalidOperationException>(() =>
                service.PushMaps(new InputActionMap[] { master.UI, master.Camera })
            );

            service.ActiveMapsChanged -= throwingHandler;
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Player }));
            Assert.That(((InputActionMap)master.Player).enabled, Is.True);
            Assert.That(((InputActionMap)master.UI).enabled, Is.False);
            Assert.That(((InputActionMap)master.Camera).enabled, Is.False);
        }

        [Test]
        public void EnableOverlayMap_WhenActiveMapsChangedThrows_RollsBackOverlayAndRestoresMaps()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);

            Action throwingHandler = () => throw new InvalidOperationException("overlay boom");
            service.ActiveMapsChanged += throwingHandler;

            Assert.Throws<InvalidOperationException>(() => service.EnableOverlayMap(master.Overlay));

            service.ActiveMapsChanged -= throwingHandler;
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Player }));
            Assert.That(((InputActionMap)master.Player).enabled, Is.True);
            Assert.That(((InputActionMap)master.Overlay).enabled, Is.False);

            service.SwitchMap(master.UI);
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.UI }));
            Assert.That(((InputActionMap)master.Overlay).enabled, Is.False);
        }

        [Test]
        public void Suppress_WhenActiveMapsChangedThrows_RollsBackSuppressCountAndRestoresMaps()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);

            Action throwingHandler = () => throw new InvalidOperationException("suppress maps boom");
            service.ActiveMapsChanged += throwingHandler;

            Assert.Throws<InvalidOperationException>(() => service.Suppress());

            service.ActiveMapsChanged -= throwingHandler;
            Assert.That(service.IsSuppressed, Is.False);
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Player }));
            Assert.That(((InputActionMap)master.Player).enabled, Is.True);
        }

        [Test]
        public void Suppress_WhenIsSuppressedChangedThrows_RollsBackSuppressCountAndRestoresMaps()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);

            Action<bool> throwingHandler = _ => throw new InvalidOperationException("suppress event boom");
            service.IsSuppressedChanged += throwingHandler;

            Assert.Throws<InvalidOperationException>(() => service.Suppress());

            service.IsSuppressedChanged -= throwingHandler;
            Assert.That(service.IsSuppressed, Is.False);
            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Player }));
            Assert.That(((InputActionMap)master.Player).enabled, Is.True);

            var notified = false;
            service.IsSuppressedChanged += value => notified = value;
            using var scope = service.Suppress();
            Assert.That(service.IsSuppressed, Is.True);
            Assert.That(notified, Is.True);
        }

        [Test]
        public void PushMaps_EmptySpan_DisablesAllMapsAndRestoresPreviousOnDispose()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            service.SwitchMap(master.Player);

            using (service.PushMaps(ReadOnlySpan<InputActionMap>.Empty))
            {
                Assert.That(service.ActiveMaps, Is.Empty);
                Assert.That(((InputActionMap)master.Player).enabled, Is.False);
            }

            Assert.That(service.ActiveMaps, Is.EqualTo(new InputActionMap[] { master.Player }));
            Assert.That(((InputActionMap)master.Player).enabled, Is.True);
        }

        [Test]
        public void SwitchMapsAndPushMaps_DuplicateMaps_DeduplicatesActiveMaps()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);

            service.SwitchMaps(new InputActionMap[] { master.Player, master.Player, master.Camera, master.Camera });
            Assert.That(service.ActiveMaps, Has.Count.EqualTo(2));
            Assert.That(service.ActiveMaps, Is.EquivalentTo(new InputActionMap[] { master.Player, master.Camera }));

            using (service.PushMaps(new InputActionMap[] { master.UI, master.UI, master.Overlay, master.UI }))
            {
                Assert.That(service.ActiveMaps, Has.Count.EqualTo(2));
                Assert.That(service.ActiveMaps, Is.EquivalentTo(new InputActionMap[] { master.UI, master.Overlay }));
            }

            Assert.That(service.ActiveMaps, Has.Count.EqualTo(2));
            Assert.That(service.ActiveMaps, Is.EquivalentTo(new InputActionMap[] { master.Player, master.Camera }));
        }

        [Test]
        public void ArgumentValidation_NullOrWhitespaceArguments_ThrowsExpectedExceptions()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            var move = service.GetValue<Vector2>(master.Player.Move);

            Assert.Throws<ArgumentNullException>(() => InputService.FromAsset(null!));
            Assert.Throws<ArgumentNullException>(() => InputService.FromTemplate(null!));

            Assert.Throws<ArgumentNullException>(() => service.GetMap(null!));
            Assert.Throws<ArgumentException>(() => service.GetMap("   "));
            Assert.Throws<ArgumentNullException>(() => service.GetButton((InputAction)null!));
            Assert.Throws<ArgumentNullException>(() => service.GetButton("Player", null!));
            Assert.Throws<ArgumentException>(() => service.GetButton("Player", "  "));
            Assert.Throws<ArgumentNullException>(() => service.GetValue<Vector2>((InputAction)null!));
            Assert.Throws<ArgumentNullException>(() => service.GetValue<Vector2>("Player", null!));
            Assert.Throws<ArgumentException>(() => service.GetValue<Vector2>("Player", "  "));
            Assert.Throws<ArgumentNullException>(() => service.SwitchMap((InputActionMap)null!));
            Assert.Throws<ArgumentNullException>(() => service.PushMap((InputActionMap)null!));
            Assert.Throws<ArgumentNullException>(() => service.EnableOverlayMap((InputActionMap)null!));

            Assert.That(service.TryGetButton(null!, "Jump", out _), Is.False);
            Assert.That(service.TryGetButton("  ", "Jump", out _), Is.False);
            Assert.That(service.TryGetButton("Player", "  ", out _), Is.False);
            Assert.That(service.TryGetValue<Vector2>(null!, "Move", out _), Is.False);
            Assert.That(service.TryGetValue<Vector2>("Player", "  ", out _), Is.False);

            Assert.Throws<ArgumentNullException>(() => jump.OnStarted((Action)null!));
            Assert.Throws<ArgumentNullException>(() => jump.OnPerformed((Action)null!));
            Assert.Throws<ArgumentNullException>(() => jump.OnCanceled((Action)null!));
            Assert.Throws<ArgumentNullException>(() => move.OnStarted((Action<Vector2>)null!));
            Assert.Throws<ArgumentNullException>(() => move.OnPerformed((Action<Vector2>)null!));
            Assert.Throws<ArgumentNullException>(() => move.OnCanceled((Action)null!));
        }

        [Test]
        public void Handles_EqualityAndHashCode_CompareActionAndMapState()
        {
            using var master1 = new TestInputMaster();
            using var master2 = new TestInputMaster();
            using var service1 = new InputService(master1.Asset);
            using var service2 = new InputService(master2.Asset);

            var jump1 = service1.GetButton(master1.Player.Jump);
            var jump1Again = service1.GetButton("Player", "Jump");
            var interact1 = service1.GetButton(master1.Player.Interact);
            var jump2 = service2.GetButton(master2.Player.Jump);
            InputButton defaultButton = default;

            Assert.That(jump1.Equals(jump1Again), Is.True);
            Assert.That(jump1.Equals((object)jump1Again), Is.True);
            Assert.That(jump1 == jump1Again, Is.True);
            Assert.That(jump1 != jump1Again, Is.False);
            Assert.That(jump1.GetHashCode(), Is.EqualTo(jump1Again.GetHashCode()));

            Assert.That(jump1.Equals(interact1), Is.False);
            Assert.That(jump1 == interact1, Is.False);
            Assert.That(jump1 != interact1, Is.True);
            Assert.That(jump1 == jump2, Is.False);
            Assert.That(jump1 == defaultButton, Is.False);
            Assert.That(defaultButton == default, Is.True);
            Assert.That(jump1.Equals(null), Is.False);
            Assert.That(jump1.Equals("Jump"), Is.False);

            var move1 = service1.GetValue<Vector2>(master1.Player.Move);
            var move1Again = service1.GetValue<Vector2>("Player", "Move");
            var move2 = service2.GetValue<Vector2>(master2.Player.Move);
            InputValue<Vector2> defaultValue = default;

            Assert.That(move1.Equals(move1Again), Is.True);
            Assert.That(move1.Equals((object)move1Again), Is.True);
            Assert.That(move1 == move1Again, Is.True);
            Assert.That(move1 != move1Again, Is.False);
            Assert.That(move1.GetHashCode(), Is.EqualTo(move1Again.GetHashCode()));

            Assert.That(move1.Equals(move2), Is.False);
            Assert.That(move1 == move2, Is.False);
            Assert.That(move1 != move2, Is.True);
            Assert.That(move1 == defaultValue, Is.False);
            Assert.That(defaultValue == default, Is.True);
            Assert.That(move1.Equals(null), Is.False);
            Assert.That(move1.Equals("Move"), Is.False);
        }
    }
}
