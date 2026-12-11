using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    public sealed class InputHintsTests
    {
        private const string CustomHintAssetJson =
            @"
            {
              ""name"": ""HintEdgeCaseInput"",
              ""maps"": [
                {
                  ""name"": ""Player"",
                  ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b01"",
                  ""actions"": [
                    { ""name"": ""ScrollDown"", ""type"": ""Button"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b02"", ""expectedControlType"": ""Button"" },
                    { ""name"": ""TouchTap"", ""type"": ""Button"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b03"", ""expectedControlType"": ""Button"" },
                    { ""name"": ""EmptySingle"", ""type"": ""Button"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b04"", ""expectedControlType"": ""Button"" },
                    { ""name"": ""EmptyComposite"", ""type"": ""Value"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b05"", ""expectedControlType"": ""Vector2"" },
                    { ""name"": ""OtherComposite"", ""type"": ""Button"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b06"", ""expectedControlType"": ""Button"" }
                  ],
                  ""bindings"": [
                    { ""name"": """", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b10"", ""path"": ""<Mouse>/scroll/down"", ""groups"": ""Keyboard&Mouse"", ""action"": ""ScrollDown"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b11"", ""path"": ""<Touchscreen>/primaryTouch/tap"", ""groups"": ""Touch"", ""action"": ""TouchTap"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": """", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b12"", ""path"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""EmptySingle"", ""isComposite"": false, ""isPartOfComposite"": false },
                    { ""name"": ""EmptyWASD"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b13"", ""path"": ""2DVector"", ""groups"": """", ""action"": ""EmptyComposite"", ""isComposite"": true, ""isPartOfComposite"": false },
                    { ""name"": ""up"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b14"", ""path"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""EmptyComposite"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""down"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b15"", ""path"": """", ""groups"": ""Keyboard&Mouse"", ""action"": ""EmptyComposite"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""CustomComp"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b16"", ""path"": ""CustomUnknownComposite"", ""groups"": """", ""action"": ""OtherComposite"", ""isComposite"": true, ""isPartOfComposite"": false },
                    { ""name"": ""first"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b17"", ""path"": ""<Keyboard>/z"", ""groups"": ""Keyboard&Mouse"", ""action"": ""OtherComposite"", ""isComposite"": false, ""isPartOfComposite"": true },
                    { ""name"": ""second"", ""id"": ""5c8a1e2f-3b4d-4f6a-9c7e-1d2e3f4a5b18"", ""path"": ""<Keyboard>/x"", ""groups"": ""Keyboard&Mouse"", ""action"": ""OtherComposite"", ""isComposite"": false, ""isPartOfComposite"": true }
                  ]
                }
              ],
              ""controlSchemes"": [
                { ""name"": ""Keyboard&Mouse"", ""bindingGroup"": ""Keyboard&Mouse"", ""devices"": [ { ""devicePath"": ""<Keyboard>"", ""isOptional"": false, ""isOR"": false }, { ""devicePath"": ""<Mouse>"", ""isOptional"": false, ""isOR"": false } ] },
                { ""name"": ""Touch"", ""bindingGroup"": ""Touch"", ""devices"": [ { ""devicePath"": ""<Touchscreen>"", ""isOptional"": false, ""isOR"": false } ] }
              ]
            }
            ";

        private readonly List<InputActionAsset> _ownedAssets = new();

        [TearDown]
        public void TearDown()
        {
            for (var i = _ownedAssets.Count - 1; i >= 0; i--)
            {
                var asset = _ownedAssets[i];
                if (asset != null)
                    UnityEngine.Object.DestroyImmediate(asset);
            }

            _ownedAssets.Clear();
        }

        [Test]
        public void SingleBinding_ResolvesDeterministicGlyphKeysAcrossDeviceFamilies()
        {
            var asset = TrackAsset(TestInputMaster.CreateExtendedAsset());
            using var service = new InputService(asset);

            var jump = asset.FindActionMap("Player").FindAction("Jump");
            var interact = asset.FindActionMap("Player").FindAction("Interact");
            var aim = asset.FindActionMap("Player").FindAction("Aim");

            service.Hints.ForcedDeviceFamily = InputDeviceFamily.KeyboardMouse;
            var kbInteract = service.Hints.GetHint(interact);
            var mouseAim = service.Hints.GetHint(aim);
            Assert.That(kbInteract.IsBound, Is.True);
            Assert.That(kbInteract.Kind, Is.EqualTo(InputHintKind.Single));
            Assert.That(kbInteract.DeviceFamily, Is.EqualTo(InputDeviceFamily.KeyboardMouse));
            Assert.That(kbInteract.ControlScheme, Is.EqualTo("Keyboard&Mouse"));
            Assert.That(kbInteract.Parts.Count, Is.EqualTo(1));
            Assert.That(kbInteract.Parts[0].GlyphKey, Is.EqualTo("keyboard/e"));
            Assert.That(kbInteract.DisplayText, Is.Not.Empty);

            Assert.That(mouseAim.IsBound, Is.True);
            Assert.That(mouseAim.Parts[0].GlyphKey, Is.EqualTo("mouse/rightButton"));

            service.Hints.ForcedDeviceFamily = InputDeviceFamily.Xbox;
            var xboxJump = service.Hints.GetHint(jump);
            Assert.That(xboxJump.IsBound, Is.True);
            Assert.That(xboxJump.DeviceFamily, Is.EqualTo(InputDeviceFamily.Xbox));
            Assert.That(xboxJump.ControlScheme, Is.EqualTo("Gamepad"));
            Assert.That(xboxJump.Parts[0].GlyphKey, Is.EqualTo("xbox/buttonSouth"));

            service.Hints.ForcedDeviceFamily = InputDeviceFamily.PlayStation;
            var psJump = service.Hints.GetHint(jump);
            Assert.That(psJump.DeviceFamily, Is.EqualTo(InputDeviceFamily.PlayStation));
            Assert.That(psJump.Parts[0].GlyphKey, Is.EqualTo("playstation/buttonSouth"));

            service.Hints.ForcedDeviceFamily = InputDeviceFamily.NintendoSwitch;
            var switchJump = service.Hints.GetHint(jump);
            Assert.That(switchJump.DeviceFamily, Is.EqualTo(InputDeviceFamily.NintendoSwitch));
            Assert.That(switchJump.Parts[0].GlyphKey, Is.EqualTo("switch/buttonSouth"));

            service.Hints.ForcedDeviceFamily = InputDeviceFamily.GenericGamepad;
            var genericJump = service.Hints.GetHint(jump);
            Assert.That(genericJump.DeviceFamily, Is.EqualTo(InputDeviceFamily.GenericGamepad));
            Assert.That(genericJump.Parts[0].GlyphKey, Is.EqualTo("gamepad/buttonSouth"));
        }

        [Test]
        public void SingleBinding_ScrollSubControlAndTouch_ProduceDeterministicGlyphKeys()
        {
            var asset = TrackAsset(InputActionAsset.FromJson(CustomHintAssetJson));
            using var service = new InputService(asset);

            service.Hints.ForcedDeviceFamily = InputDeviceFamily.KeyboardMouse;
            var scrollHint = service.Hints.GetHint("Player", "ScrollDown");
            Assert.That(scrollHint.IsBound, Is.True);
            Assert.That(scrollHint.Parts[0].GlyphKey, Is.EqualTo("mouse/scroll/down"));

            service.Hints.ForcedDeviceFamily = InputDeviceFamily.Touch;
            var touchHint = service.Hints.GetHint("Player", "TouchTap");
            Assert.That(touchHint.IsBound, Is.True);
            Assert.That(touchHint.DeviceFamily, Is.EqualTo(InputDeviceFamily.Touch));
            Assert.That(touchHint.Parts[0].GlyphKey, Is.EqualTo("touch/primaryTouch/tap"));
        }

        [Test]
        public void CompositeBindings_DecomposePartsAndFormatDisplayTextWithExpectedSeparators()
        {
            var asset = TrackAsset(TestInputMaster.CreateExtendedAsset());
            using var service = new InputService(asset);
            service.Hints.ForcedDeviceFamily = InputDeviceFamily.KeyboardMouse;

            var moveHint = service.Hints.GetHint("Player", "Move");
            Assert.That(moveHint.IsBound, Is.True);
            Assert.That(moveHint.Kind, Is.EqualTo(InputHintKind.CompositeVector2));
            Assert.That(moveHint.Parts.Count, Is.EqualTo(4));
            Assert.That(moveHint.Parts[0].PartName, Is.EqualTo("up"));
            Assert.That(moveHint.Parts[0].GlyphKey, Is.EqualTo("keyboard/w"));
            Assert.That(moveHint.Parts[1].PartName, Is.EqualTo("down"));
            Assert.That(moveHint.Parts[1].GlyphKey, Is.EqualTo("keyboard/s"));
            Assert.That(moveHint.Parts[2].PartName, Is.EqualTo("left"));
            Assert.That(moveHint.Parts[2].GlyphKey, Is.EqualTo("keyboard/a"));
            Assert.That(moveHint.Parts[3].PartName, Is.EqualTo("right"));
            Assert.That(moveHint.Parts[3].GlyphKey, Is.EqualTo("keyboard/d"));
            Assert.That(
                moveHint.DisplayText,
                Is.EqualTo(
                    string.Join(
                        "/",
                        moveHint.Parts[0].DisplayText,
                        moveHint.Parts[1].DisplayText,
                        moveHint.Parts[2].DisplayText,
                        moveHint.Parts[3].DisplayText
                    )
                )
            );

            var zoomHint = service.Hints.GetHint("Player", "ZoomAxis");
            Assert.That(zoomHint.IsBound, Is.True);
            Assert.That(zoomHint.Kind, Is.EqualTo(InputHintKind.CompositeAxis1D));
            Assert.That(zoomHint.Parts.Count, Is.EqualTo(2));
            Assert.That(zoomHint.Parts[0].GlyphKey, Is.EqualTo("keyboard/q"));
            Assert.That(zoomHint.Parts[1].GlyphKey, Is.EqualTo("keyboard/r"));
            Assert.That(
                zoomHint.DisplayText,
                Is.EqualTo($"{zoomHint.Parts[0].DisplayText}/{zoomHint.Parts[1].DisplayText}")
            );

            var chordHint = service.Hints.GetHint("Player", "QuickSave");
            Assert.That(chordHint.IsBound, Is.True);
            Assert.That(chordHint.Kind, Is.EqualTo(InputHintKind.CompositeChord));
            Assert.That(chordHint.Parts.Count, Is.EqualTo(2));
            Assert.That(chordHint.Parts[0].GlyphKey, Is.EqualTo("keyboard/leftCtrl"));
            Assert.That(chordHint.Parts[1].GlyphKey, Is.EqualTo("keyboard/s"));
            Assert.That(
                chordHint.DisplayText,
                Is.EqualTo($"{chordHint.Parts[0].DisplayText} + {chordHint.Parts[1].DisplayText}")
            );

            var customAsset = TrackAsset(InputActionAsset.FromJson(CustomHintAssetJson));
            using var customService = new InputService(customAsset);
            customService.Hints.ForcedDeviceFamily = InputDeviceFamily.KeyboardMouse;
            var otherCompositeHint = customService.Hints.GetHint("Player", "OtherComposite");
            Assert.That(otherCompositeHint.IsBound, Is.True);
            Assert.That(otherCompositeHint.Kind, Is.EqualTo(InputHintKind.CompositeOther));
            Assert.That(otherCompositeHint.Parts.Count, Is.EqualTo(2));
            Assert.That(
                otherCompositeHint.DisplayText,
                Is.EqualTo($"{otherCompositeHint.Parts[0].DisplayText}/{otherCompositeHint.Parts[1].DisplayText}")
            );
        }

        [Test]
        public void UnboundOrSchemeMismatch_ReturnsInputHintUnbound()
        {
            var customAsset = TrackAsset(InputActionAsset.FromJson(CustomHintAssetJson));
            using var customService = new InputService(customAsset);
            customService.Hints.ForcedDeviceFamily = InputDeviceFamily.KeyboardMouse;

            Assert.That(customService.Hints.GetHint("Player", "EmptySingle"), Is.EqualTo(InputHint.Unbound));
            Assert.That(customService.Hints.GetHint("Player", "EmptyComposite"), Is.EqualTo(InputHint.Unbound));

            var extendedAsset = TrackAsset(TestInputMaster.CreateExtendedAsset());
            using var service = new InputService(extendedAsset);
            service.Hints.ForcedDeviceFamily = InputDeviceFamily.Xbox;

            // ZoomAxis と QuickSave は Keyboard&Mouse のみ定義されているため Gamepad 系では Unbound になる
            Assert.That(service.Hints.GetHint("Player", "ZoomAxis"), Is.EqualTo(InputHint.Unbound));
            Assert.That(service.Hints.GetHint("Player", "QuickSave"), Is.EqualTo(InputHint.Unbound));

            var zoomAction = extendedAsset.FindActionMap("Player").FindAction("ZoomAxis");
            Assert.That(service.Hints.GetHintForScheme(zoomAction, "Gamepad"), Is.EqualTo(InputHint.Unbound));
        }

        [Test]
        public void GetHintForSlot_And_GetHintForScheme_ResolveSpecificTargets()
        {
            var asset = TrackAsset(TestInputMaster.CreateExtendedAsset());
            using var service = new InputService(asset);

            var move = asset.FindActionMap("Player").FindAction("Move");
            var jump = asset.FindActionMap("Player").FindAction("Jump");

            var compositeSlot = service.Hints.GetHintForSlot(move, 0);
            Assert.That(compositeSlot.IsBound, Is.True);
            Assert.That(compositeSlot.Kind, Is.EqualTo(InputHintKind.CompositeVector2));
            Assert.That(compositeSlot.Parts.Count, Is.EqualTo(4));

            var partSlot = service.Hints.GetHintForSlot(move, 1);
            Assert.That(partSlot.IsBound, Is.True);
            Assert.That(partSlot.Kind, Is.EqualTo(InputHintKind.Single));
            Assert.That(partSlot.Parts[0].GlyphKey, Is.EqualTo("keyboard/w"));
            Assert.That(partSlot.Parts[0].PartName, Is.EqualTo("up"));

            var gamepadSlotWithOverride = service.Hints.GetHintForSlot(jump, 1, InputDeviceFamily.PlayStation);
            Assert.That(gamepadSlotWithOverride.IsBound, Is.True);
            Assert.That(gamepadSlotWithOverride.DeviceFamily, Is.EqualTo(InputDeviceFamily.PlayStation));
            Assert.That(gamepadSlotWithOverride.Parts[0].GlyphKey, Is.EqualTo("playstation/buttonSouth"));

            // ForcedDeviceFamily が Xbox でも Keyboard&Mouse スキームを明示要求すればキーボードヒントになる
            service.Hints.ForcedDeviceFamily = InputDeviceFamily.Xbox;
            var kbSchemeHint = service.Hints.GetHintForScheme(jump, "Keyboard&Mouse");
            Assert.That(kbSchemeHint.IsBound, Is.True);
            Assert.That(kbSchemeHint.DeviceFamily, Is.EqualTo(InputDeviceFamily.KeyboardMouse));
            Assert.That(kbSchemeHint.Parts[0].GlyphKey, Is.EqualTo("keyboard/space"));

            var switchSchemeHint = service.Hints.GetHintForScheme(jump, "Gamepad", InputDeviceFamily.NintendoSwitch);
            Assert.That(switchSchemeHint.IsBound, Is.True);
            Assert.That(switchSchemeHint.DeviceFamily, Is.EqualTo(InputDeviceFamily.NintendoSwitch));
            Assert.That(switchSchemeHint.Parts[0].GlyphKey, Is.EqualTo("switch/buttonSouth"));

            Assert.Throws<ArgumentOutOfRangeException>(() => service.Hints.GetHintForSlot(jump, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => service.Hints.GetHintForSlot(jump, jump.bindings.Count));
            Assert.Throws<ArgumentNullException>(() => service.Hints.GetHintForScheme(jump, null!));
            Assert.Throws<ArgumentException>(() => service.Hints.GetHintForScheme(jump, "   "));
        }

        [Test]
        public void ForcedDeviceFamily_FiresChangedOnlyOnValueChangeAndInvalidatesCache()
        {
            var asset = TrackAsset(TestInputMaster.CreateExtendedAsset());
            using var service = new InputService(asset);

            var changedCount = 0;
            service.Hints.Changed += () => changedCount++;

            var jump = asset.FindActionMap("Player").FindAction("Jump");

            service.Hints.ForcedDeviceFamily = InputDeviceFamily.KeyboardMouse;
            Assert.That(service.Hints.EffectiveDeviceFamily, Is.EqualTo(InputDeviceFamily.KeyboardMouse));
            Assert.That(changedCount, Is.EqualTo(1));

            var kbFirst = service.Hints.GetHint(jump);
            var kbSecond = service.Hints.GetHint(jump);
            Assert.That(ReferenceEquals(kbFirst, kbSecond), Is.True);

            // 同値の再設定ではイベント発火もキャッシュ無効化も起きない
            service.Hints.ForcedDeviceFamily = InputDeviceFamily.KeyboardMouse;
            Assert.That(changedCount, Is.EqualTo(1));
            Assert.That(ReferenceEquals(kbFirst, service.Hints.GetHint(jump)), Is.True);

            service.Hints.ForcedDeviceFamily = InputDeviceFamily.Xbox;
            Assert.That(service.Hints.EffectiveDeviceFamily, Is.EqualTo(InputDeviceFamily.Xbox));
            Assert.That(changedCount, Is.EqualTo(2));

            var xboxHint = service.Hints.GetHint(jump);
            Assert.That(ReferenceEquals(kbFirst, xboxHint), Is.False);
            Assert.That(xboxHint.Parts[0].GlyphKey, Is.EqualTo("xbox/buttonSouth"));

            service.Hints.ForcedDeviceFamily = null;
            Assert.That(service.Hints.EffectiveDeviceFamily, Is.EqualTo(service.Devices.ActiveDeviceFamily));
            Assert.That(changedCount, Is.EqualTo(3));
        }

        [Test]
        public void BindingsChanged_InvalidatesCacheAndFiresHintsChanged()
        {
            var asset = TrackAsset(TestInputMaster.CreateExtendedAsset());
            var interact = asset.FindActionMap("Player").FindAction("Interact");

            // 上書き JSON をあらかじめ生成して InMemoryStore へ保存する
            interact.ApplyBindingOverride(0, "<Keyboard>/f");
            var overridesJson = asset.SaveBindingOverridesAsJson();
            interact.RemoveAllBindingOverrides();

            var store = new InMemoryBindingStore(overridesJson);
            using var service = InputService.FromAsset(asset).WithBindingStore(store).Build();
            service.Hints.ForcedDeviceFamily = InputDeviceFamily.KeyboardMouse;

            var changedCount = 0;
            service.Hints.Changed += () => changedCount++;

            var before = service.Hints.GetHint(interact);
            Assert.That(before.Parts[0].GlyphKey, Is.EqualTo("keyboard/e"));

            service.Bindings.Load();
            Assert.That(changedCount, Is.EqualTo(1));

            var afterLoad = service.Hints.GetHint(interact);
            Assert.That(ReferenceEquals(before, afterLoad), Is.False);
            Assert.That(afterLoad.Parts[0].GlyphKey, Is.EqualTo("keyboard/f"));

            service.Bindings.Reset(interact, 0);
            Assert.That(changedCount, Is.EqualTo(2));

            var afterReset = service.Hints.GetHint(interact);
            Assert.That(ReferenceEquals(afterLoad, afterReset), Is.False);
            Assert.That(afterReset.Parts[0].GlyphKey, Is.EqualTo("keyboard/e"));
        }

        [Test]
        public void CustomHintFormatter_OverridesGlyphKeyAndDisplayFormatting()
        {
            var asset = TrackAsset(TestInputMaster.CreateExtendedAsset());
            var customFormatter = new StubHintFormatter();
            using var service = InputService.FromAsset(asset).WithHintFormatter(customFormatter).Build();
            service.Hints.ForcedDeviceFamily = InputDeviceFamily.KeyboardMouse;

            var interactHint = service.Hints.GetHint("Player", "Interact");
            Assert.That(interactHint.Parts[0].GlyphKey, Is.EqualTo("custom:KeyboardMouse:e"));
            Assert.That(interactHint.DisplayText, Is.EqualTo("[e]"));

            var chordHint = service.Hints.GetHint("Player", "QuickSave");
            Assert.That(chordHint.DisplayText, Is.EqualTo("CompositeChord:[leftCtrl]|[s]"));
        }

        [Test]
        public void ButtonAndValueOverloads_And_DefaultStructs_WorkAsExpected()
        {
            var asset = TrackAsset(TestInputMaster.CreateExtendedAsset());
            using var service = new InputService(asset);
            service.Hints.ForcedDeviceFamily = InputDeviceFamily.KeyboardMouse;

            var jumpButton = service.GetButton("Player", "Jump");
            var moveValue = service.GetValue<Vector2>("Player", "Move");

            var jumpByButton = service.Hints.GetHint(jumpButton);
            var jumpByName = service.Hints.GetHint("Player", "Jump");
            Assert.That(ReferenceEquals(jumpByButton, jumpByName), Is.True);

            var moveByValue = service.Hints.GetHint(moveValue);
            var moveByName = service.Hints.GetHint("Player", "Move");
            Assert.That(ReferenceEquals(moveByValue, moveByName), Is.True);

            Assert.That(service.Hints.GetHint(default(InputButton)), Is.EqualTo(InputHint.Unbound));
            Assert.That(service.Hints.GetHint(default(InputValue<Vector2>)), Is.EqualTo(InputHint.Unbound));
        }

        [Test]
        public void DefaultInputHintFormatter_ResolvesLayoutInheritanceWhenFamilyIsUnknown()
        {
            var formatter = DefaultInputHintFormatter.Default;

            Assert.That(
                formatter.FormatGlyphKey(
                    InputDeviceFamily.Unknown,
                    "XInputController",
                    "<Gamepad>/buttonSouth",
                    "buttonSouth"
                ),
                Is.EqualTo("xbox/buttonSouth")
            );
            Assert.That(
                formatter.FormatGlyphKey(
                    InputDeviceFamily.Unknown,
                    "DualSenseGamepadHID",
                    "<Gamepad>/buttonSouth",
                    "buttonSouth"
                ),
                Is.EqualTo("playstation/buttonSouth")
            );
            Assert.That(
                formatter.FormatGlyphKey(
                    InputDeviceFamily.Unknown,
                    "SwitchProControllerHID",
                    "<Gamepad>/buttonSouth",
                    "buttonSouth"
                ),
                Is.EqualTo("switch/buttonSouth")
            );
            Assert.That(
                formatter.FormatGlyphKey(InputDeviceFamily.Unknown, "Mouse", "<Mouse>/leftButton", "leftButton"),
                Is.EqualTo("mouse/leftButton")
            );
        }

        [Test]
        public void DisposedService_ThrowsObjectDisposedExceptionOnHintOperations()
        {
            var asset = TrackAsset(TestInputMaster.CreateExtendedAsset());
            var service = new InputService(asset);
            var jump = asset.FindActionMap("Player").FindAction("Jump");

            service.Dispose();

            Assert.Throws<ObjectDisposedException>(() => _ = service.Hints.GetHint(jump));
            Assert.Throws<ObjectDisposedException>(() => _ = service.Hints.GetHint("Player", "Jump"));
            Assert.Throws<ObjectDisposedException>(() => _ = service.Hints.GetHintForSlot(jump, 0));
            Assert.Throws<ObjectDisposedException>(() => _ = service.Hints.GetHintForScheme(jump, "Gamepad"));
            Assert.Throws<ObjectDisposedException>(() => service.Hints.ForcedDeviceFamily = InputDeviceFamily.Xbox);
        }

        private InputActionAsset TrackAsset(InputActionAsset asset)
        {
            _ownedAssets.Add(asset);
            return asset;
        }

        private sealed class InMemoryBindingStore : IInputBindingStore
        {
            private string? _json;

            public InMemoryBindingStore(string? initialJson) => _json = initialJson;

            public string? LoadOverridesJson() => _json;

            public void SaveOverridesJson(string overridesJson) => _json = overridesJson;

            public void Clear() => _json = null;
        }

        private sealed class StubHintFormatter : IInputHintFormatter
        {
            public string FormatGlyphKey(
                InputDeviceFamily deviceFamily,
                string? deviceLayoutName,
                string controlPath,
                string controlName
            )
            {
                return $"custom:{deviceFamily}:{controlName}";
            }

            public string FormatPartDisplayText(
                string rawDisplayText,
                InputDeviceFamily deviceFamily,
                string controlPath,
                string controlName
            )
            {
                return $"[{controlName}]";
            }

            public string FormatCompositeDisplayText(InputHintKind kind, IReadOnlyList<InputHintPart> parts)
            {
                var texts = new string[parts.Count];
                for (var i = 0; i < parts.Count; i++)
                {
                    texts[i] = parts[i].DisplayText;
                }

                return $"{kind}:{string.Join("|", texts)}";
            }
        }
    }
}
