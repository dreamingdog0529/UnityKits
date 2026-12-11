using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    public sealed class InputBindingsConfigTests
    {
        private const string JumpKeyboardPath = "<Keyboard>/space";
        private const string JumpGamepadPath = "<Gamepad>/buttonSouth";
        private const string InteractKeyboardPath = "<Keyboard>/e";
        private const string SubmitKeyboardPath = "<Keyboard>/enter";
        private const string UnusedKeyboardPath = "<Keyboard>/f";
        private const string SecondUnusedKeyboardPath = "<Keyboard>/g";
        private const string UnusedGamepadPath = "<Gamepad>/buttonNorth";

        private static int FindBindingIndex(InputAction action, string path)
        {
            for (var i = 0; i < action.bindings.Count; i++)
            {
                if (action.bindings[i].path == path)
                    return i;
            }

            throw new AssertionException($"Binding not found: {action.name} {path}");
        }

        [Test]
        public void BindingSlots_ReportCompositePartsOverridesAndUnboundState()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, new FakeStore());
            var move = master.Player.Move;
            var jump = master.Player.Jump;

            Assert.That(service.Bindings.GetBindingSlotCount(move), Is.EqualTo(5));

            var buffer = new List<InputBindingSlot>();
            service.Bindings.GetBindingSlots(move, buffer);
            Assert.That(buffer, Has.Count.EqualTo(5));

            var compositeHeader = buffer[0];
            Assert.That(compositeHeader.BindingIndex, Is.EqualTo(0));
            Assert.That(compositeHeader.IsComposite, Is.True);
            Assert.That(compositeHeader.IsPartOfComposite, Is.False);
            Assert.That(compositeHeader.IsRebindable, Is.False);
            Assert.That(compositeHeader.PartName, Is.EqualTo(string.Empty));
            Assert.That(compositeHeader.IsUnbound, Is.False);

            var upPart = buffer[1];
            Assert.That(upPart.BindingIndex, Is.EqualTo(1));
            Assert.That(upPart.IsComposite, Is.False);
            Assert.That(upPart.IsPartOfComposite, Is.True);
            Assert.That(upPart.IsRebindable, Is.True);
            Assert.That(upPart.PartName, Is.EqualTo("up"));
            Assert.That(upPart.DefaultPath, Is.EqualTo("<Keyboard>/w"));
            Assert.That(upPart.EffectivePath, Is.EqualTo("<Keyboard>/w"));
            Assert.That(upPart.Groups, Is.EqualTo("Keyboard&Mouse"));
            Assert.That(upPart.IsOverridden, Is.False);
            Assert.That(upPart.IsUnbound, Is.False);

            var jumpKbIndex = FindBindingIndex(jump, JumpKeyboardPath);
            service.Bindings.SetBinding(jump, jumpKbIndex, UnusedKeyboardPath);
            Assert.That(service.Bindings.TryGetBindingSlot(jump, jumpKbIndex, out var overriddenSlot), Is.True);
            Assert.That(overriddenSlot.DefaultPath, Is.EqualTo(JumpKeyboardPath));
            Assert.That(overriddenSlot.EffectivePath, Is.EqualTo(UnusedKeyboardPath));
            Assert.That(overriddenSlot.IsOverridden, Is.True);
            Assert.That(overriddenSlot.IsUnbound, Is.False);

            service.Bindings.Unbind(jump, jumpKbIndex);
            Assert.That(service.Bindings.TryGetBindingSlot(jump, jumpKbIndex, out var unboundSlot), Is.True);
            Assert.That(unboundSlot.DefaultPath, Is.EqualTo(JumpKeyboardPath));
            Assert.That(unboundSlot.EffectivePath, Is.EqualTo(string.Empty));
            Assert.That(unboundSlot.IsOverridden, Is.True);
            Assert.That(unboundSlot.IsUnbound, Is.True);

            Assert.That(service.Bindings.TryGetBindingSlot(jump, -1, out _), Is.False);
            Assert.That(service.Bindings.TryGetBindingSlot(jump, jump.bindings.Count, out _), Is.False);

            var snapshot = service.Bindings.GetBindingSlots(jump);
            Assert.That(snapshot.Count, Is.EqualTo(jump.bindings.Count));
        }

        [Test]
        public void Unbind_ClearsEffectivePathSavesAndRollsBackOnStoreError()
        {
            var store = new FakeStore();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, store);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            var changedCount = 0;
            service.Bindings.Changed += () => changedCount++;

            service.Bindings.Unbind(jump, index);

            Assert.That(jump.bindings[index].overridePath, Is.EqualTo(string.Empty));
            Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(string.Empty));
            Assert.That(store.SaveCount, Is.EqualTo(1));
            Assert.That(changedCount, Is.EqualTo(1));

            var interact = master.Player.Interact;
            var interactIndex = FindBindingIndex(interact, InteractKeyboardPath);
            store.SaveException = new InvalidOperationException("save failed");

            Assert.Throws<InvalidOperationException>(() => service.Bindings.Unbind(interact, interactIndex));
            Assert.That(interact.bindings[interactIndex].overridePath, Is.Null);
            Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(InteractKeyboardPath));
            Assert.That(changedCount, Is.EqualTo(1));
        }

        [Test]
        public void SetBinding_ConflictResolutions_FollowRejectSwapOverwriteAndAllow()
        {
            var store = new FakeStore();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, store);
            var jump = master.Player.Jump;
            var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);
            var interact = master.Player.Interact;
            var interactIndex = FindBindingIndex(interact, InteractKeyboardPath);
            var changedCount = 0;
            service.Bindings.Changed += () => changedCount++;

            // Reject (default)
            var rejectResult = service.Bindings.SetBinding(jump, jumpIndex, InteractKeyboardPath);
            Assert.That(rejectResult, Is.InstanceOf<RebindResult.Conflicted>());
            Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo(JumpKeyboardPath));
            Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(InteractKeyboardPath));
            Assert.That(changedCount, Is.EqualTo(0));

            // Swap
            var swapResult = service.Bindings.SetBinding(
                jump,
                jumpIndex,
                InteractKeyboardPath,
                RebindConflictResolution.Swap
            );
            Assert.That(swapResult, Is.InstanceOf<RebindResult.Completed>());
            var swapCompleted = (RebindResult.Completed)swapResult;
            Assert.That(swapCompleted.Path, Is.EqualTo(InteractKeyboardPath));
            Assert.That(swapCompleted.ResolvedConflict, Is.Not.Null);
            Assert.That(swapCompleted.ResolvedConflict!.Value.Action, Is.SameAs(interact));
            Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo(InteractKeyboardPath));
            Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(JumpKeyboardPath));
            Assert.That(changedCount, Is.EqualTo(1));

            // Overwrite
            var overwriteResult = service.Bindings.SetBinding(
                jump,
                jumpIndex,
                JumpKeyboardPath,
                RebindConflictResolution.Overwrite
            );
            Assert.That(overwriteResult, Is.InstanceOf<RebindResult.Completed>());
            var overwriteCompleted = (RebindResult.Completed)overwriteResult;
            Assert.That(overwriteCompleted.ResolvedConflict, Is.Not.Null);
            Assert.That(overwriteCompleted.ResolvedConflict!.Value.Action, Is.SameAs(interact));
            Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo(JumpKeyboardPath));
            Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(string.Empty));
            Assert.That(changedCount, Is.EqualTo(2));

            // Allow
            service.Bindings.SetBinding(interact, interactIndex, InteractKeyboardPath);
            var allowResult = service.Bindings.SetBinding(
                jump,
                jumpIndex,
                InteractKeyboardPath,
                RebindConflictResolution.Allow
            );
            Assert.That(allowResult, Is.InstanceOf<RebindResult.Completed>());
            Assert.That(((RebindResult.Completed)allowResult).ResolvedConflict, Is.Null);
            Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo(InteractKeyboardPath));
            Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(InteractKeyboardPath));
        }

        [Test]
        public void SetBinding_DeviceMismatch_ReturnsMismatchWithoutMutation()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;
            var jumpKbIndex = FindBindingIndex(jump, JumpKeyboardPath);

            var result = service.Bindings.SetBinding(jump, jumpKbIndex, UnusedGamepadPath);

            Assert.That(result, Is.EqualTo(new RebindResult.DeviceMismatch(UnusedGamepadPath)));
            Assert.That(jump.bindings[jumpKbIndex].effectivePath, Is.EqualTo(JumpKeyboardPath));
        }

        [Test]
        public void FindConflict_AndSetBinding_RespectSameActionMapVsEntireAssetScope()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;
            var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);

            // UI.Submit の <Keyboard>/enter は別マップのため SameActionMap（既定）では競合しない
            var sameMapResult = service.Bindings.SetBinding(jump, jumpIndex, SubmitKeyboardPath);
            Assert.That(sameMapResult, Is.EqualTo(new RebindResult.Completed(SubmitKeyboardPath)));
            Assert.That(service.Bindings.FindConflict(jump, jumpIndex), Is.Null);
            Assert.That(service.Bindings.FindConflict(jump, jumpIndex, RebindConflictScope.SameActionMap), Is.Null);

            var entireAssetConflict = service.Bindings.FindConflict(jump, jumpIndex, RebindConflictScope.EntireAsset);
            Assert.That(entireAssetConflict, Is.Not.Null);
            Assert.That(entireAssetConflict!.Value.Action.name, Is.EqualTo("Submit"));

            service.Bindings.Reset(jump, jumpIndex);
            var entireAssetSetResult = service.Bindings.SetBinding(
                jump,
                jumpIndex,
                SubmitKeyboardPath,
                RebindConflictResolution.Reject,
                RebindConflictScope.EntireAsset
            );
            Assert.That(entireAssetSetResult, Is.InstanceOf<RebindResult.Conflicted>());
            Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo(JumpKeyboardPath));
        }

        [Test]
        public void Swap_ExchangesEffectivePathsAndRollsBackOnStoreError()
        {
            var store = new FakeStore();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, store);
            var jump = master.Player.Jump;
            var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);
            var interact = master.Player.Interact;
            var interactIndex = FindBindingIndex(interact, InteractKeyboardPath);
            var changedCount = 0;
            service.Bindings.Changed += () => changedCount++;

            service.Bindings.Swap(jump, jumpIndex, interact, interactIndex);

            Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo(InteractKeyboardPath));
            Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(JumpKeyboardPath));
            Assert.That(store.SaveCount, Is.EqualTo(1));
            Assert.That(changedCount, Is.EqualTo(1));

            store.SaveException = new InvalidOperationException("save failed");
            Assert.Throws<InvalidOperationException>(() =>
                service.Bindings.Swap(jump, jumpIndex, interact, interactIndex)
            );
            Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo(InteractKeyboardPath));
            Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(JumpKeyboardPath));
            Assert.That(changedCount, Is.EqualTo(1));
        }

        [Test]
        public void ResetAction_RestoresOnlyTargetActionOverrides()
        {
            var store = new FakeStore();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, store);
            var jump = master.Player.Jump;
            var jumpKbIndex = FindBindingIndex(jump, JumpKeyboardPath);
            var jumpGpIndex = FindBindingIndex(jump, JumpGamepadPath);
            var interact = master.Player.Interact;
            var interactIndex = FindBindingIndex(interact, InteractKeyboardPath);

            service.Bindings.SetBinding(jump, jumpKbIndex, UnusedKeyboardPath);
            service.Bindings.SetBinding(jump, jumpGpIndex, UnusedGamepadPath);
            service.Bindings.SetBinding(interact, interactIndex, SecondUnusedKeyboardPath);

            var changedCount = 0;
            service.Bindings.Changed += () => changedCount++;

            service.Bindings.ResetAction(jump);

            Assert.That(jump.bindings[jumpKbIndex].overridePath, Is.Null);
            Assert.That(jump.bindings[jumpGpIndex].overridePath, Is.Null);
            Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(SecondUnusedKeyboardPath));
            Assert.That(changedCount, Is.EqualTo(1));
        }

        [Test]
        public void ResetScheme_RestoresOnlyTargetControlSchemeOverrides()
        {
            var store = new FakeStore();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, store);
            var jump = master.Player.Jump;
            var jumpKbIndex = FindBindingIndex(jump, JumpKeyboardPath);
            var jumpGpIndex = FindBindingIndex(jump, JumpGamepadPath);
            var interact = master.Player.Interact;
            var interactIndex = FindBindingIndex(interact, InteractKeyboardPath);

            service.Bindings.SetBinding(jump, jumpKbIndex, UnusedKeyboardPath);
            service.Bindings.SetBinding(jump, jumpGpIndex, UnusedGamepadPath);
            service.Bindings.SetBinding(interact, interactIndex, SecondUnusedKeyboardPath);

            var changedCount = 0;
            service.Bindings.Changed += () => changedCount++;

            service.Bindings.ResetScheme("Keyboard&Mouse");

            Assert.That(jump.bindings[jumpKbIndex].overridePath, Is.Null);
            Assert.That(interact.bindings[interactIndex].overridePath, Is.Null);
            Assert.That(jump.bindings[jumpGpIndex].effectivePath, Is.EqualTo(UnusedGamepadPath));
            Assert.That(changedCount, Is.EqualTo(1));
        }

        [Test]
        public void BeginBatch_OutermostDisposeCommitsOnceAndSupportsNestingAndNoOpSkip()
        {
            var store = new FakeStore();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, store);
            var jump = master.Player.Jump;
            var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);
            var interact = master.Player.Interact;
            var interactIndex = FindBindingIndex(interact, InteractKeyboardPath);
            var changedCount = 0;
            service.Bindings.Changed += () => changedCount++;

            // 変更 0 件のバッチは Save も Changed も発火しない
            using (service.Bindings.BeginBatch()) { }

            Assert.That(store.SaveCount, Is.EqualTo(0));
            Assert.That(changedCount, Is.EqualTo(0));

            // ネストしたバッチは最外 Dispose 時に 1 回だけ Save + Changed を発火する
            using (service.Bindings.BeginBatch())
            {
                service.Bindings.SetBinding(jump, jumpIndex, UnusedKeyboardPath);
                using (service.Bindings.BeginBatch())
                {
                    service.Bindings.Unbind(interact, interactIndex);
                }

                Assert.That(store.SaveCount, Is.EqualTo(0));
                Assert.That(changedCount, Is.EqualTo(0));
            }

            Assert.That(store.SaveCount, Is.EqualTo(1));
            Assert.That(changedCount, Is.EqualTo(1));
            Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo(UnusedKeyboardPath));
            Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(string.Empty));
        }

        [Test]
        public void BeginBatch_SaveException_RollsBackAtomically()
        {
            var store = new FakeStore();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, store);
            var jump = master.Player.Jump;
            var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);
            var interact = master.Player.Interact;
            var interactIndex = FindBindingIndex(interact, InteractKeyboardPath);

            service.Bindings.SetBinding(jump, jumpIndex, UnusedKeyboardPath);
            var saveCountBeforeBatch = store.SaveCount;
            var changedCount = 0;
            service.Bindings.Changed += () => changedCount++;

            store.SaveException = new InvalidOperationException("disk full");
            Assert.Throws<InvalidOperationException>(() =>
            {
                using var batch = service.Bindings.BeginBatch();
                service.Bindings.SetBinding(jump, jumpIndex, SecondUnusedKeyboardPath);
                service.Bindings.Unbind(interact, interactIndex);
            });

            Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo(UnusedKeyboardPath));
            Assert.That(interact.bindings[interactIndex].overridePath, Is.Null);
            Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(InteractKeyboardPath));
            Assert.That(store.SaveCount, Is.EqualTo(saveCountBeforeBatch));
            Assert.That(changedCount, Is.EqualTo(0));
        }

        [Test]
        public void BeginBatch_RejectsRebindAsyncAndLoad()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;
            var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);

            using var batch = service.Bindings.BeginBatch();

            Assert.Throws<InvalidOperationException>(() => service.Bindings.RebindAsync(jump, jumpIndex));
            Assert.Throws<InvalidOperationException>(() => service.Bindings.Rebind(jump, jumpIndex).StartAsync());
            Assert.Throws<InvalidOperationException>(() => service.Bindings.Load());
        }

        [Test]
        public void Swap_AcrossIncompatibleSchemes_ThrowsArgumentExceptionWithoutMutation()
        {
            var store = new FakeStore();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, store);
            var jump = master.Player.Jump;
            var kbIndex = FindBindingIndex(jump, JumpKeyboardPath);
            var gpIndex = FindBindingIndex(jump, JumpGamepadPath);

            Assert.Throws<ArgumentException>(() => service.Bindings.Swap(jump, kbIndex, jump, gpIndex));
            Assert.That(jump.bindings[kbIndex].effectivePath, Is.EqualTo(JumpKeyboardPath));
            Assert.That(jump.bindings[gpIndex].effectivePath, Is.EqualTo(JumpGamepadPath));
            Assert.That(store.SaveCount, Is.EqualTo(0));
        }

        [Test]
        public void SlotQueryAndResetAction_SupportSchemeFilterAndSpanDestination()
        {
            var store = new FakeStore();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset, store);
            var jump = master.Player.Jump;
            var kbIndex = FindBindingIndex(jump, JumpKeyboardPath);
            var gpIndex = FindBindingIndex(jump, JumpGamepadPath);

            var kbCount = service.Bindings.GetBindingSlotCount(jump, "Keyboard&Mouse", includeCompositeHeaders: false);
            Assert.That(kbCount, Is.EqualTo(1));

            Span<InputBindingSlot> buffer = stackalloc InputBindingSlot[4];
            var written = service.Bindings.GetBindingSlots(
                jump,
                buffer,
                "Keyboard&Mouse",
                includeCompositeHeaders: false
            );
            Assert.That(written, Is.EqualTo(1));
            Assert.That(buffer[0].BindingIndex, Is.EqualTo(kbIndex));

            service.Bindings.SetBinding(jump, kbIndex, UnusedKeyboardPath);
            service.Bindings.SetBinding(jump, gpIndex, UnusedGamepadPath);
            service.Bindings.ResetAction(jump, "Keyboard&Mouse");

            Assert.That(jump.bindings[kbIndex].overridePath, Is.Null);
            Assert.That(jump.bindings[gpIndex].effectivePath, Is.EqualTo(UnusedGamepadPath));
        }

        [Test]
        public void AllowScrollWheelDirections_UpdatesExcludedControlsAndEnablesDirectionPreference()
        {
            var options = RebindOptions.Default.AllowScrollWheelDirections();

            Assert.That(options.PreferScrollWheelDirections, Is.True);
            Assert.That(options.ExcludedControls, Does.Not.Contain("<Mouse>/scroll"));
            Assert.That(options.ExcludedControls, Contains.Item("<Mouse>/scroll/x"));
            Assert.That(options.ExcludedControls, Contains.Item("<Mouse>/scroll/y"));
            Assert.That(options.ExcludedControls, Contains.Item("<Pointer>/position"));
            Assert.That(options.ExcludedControls, Contains.Item("<Pointer>/delta"));

            // 二重呼び出しでも重複しないこと
            var repeated = options.AllowScrollWheelDirections();
            Assert.That(repeated.ExcludedControls, Has.Count.EqualTo(options.ExcludedControls.Count));
        }

        private sealed class FakeStore : IInputBindingStore
        {
            public string? Json { get; private set; }
            public int SaveCount { get; private set; }
            public int ClearCount { get; private set; }
            public Exception? SaveException { get; set; }

            public string? LoadOverridesJson() => Json;

            public void SaveOverridesJson(string overridesJson)
            {
                if (SaveException is not null)
                    throw SaveException;

                SaveCount++;
                Json = overridesJson;
            }

            public void Clear()
            {
                ClearCount++;
                Json = null;
            }
        }
    }
}
