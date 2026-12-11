using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace UnityKits.Input.Tests
{
    public sealed class InputRebindTests : InputTestFixture
    {
        private const string JumpKeyboardPath = "<Keyboard>/space";
        private const string JumpGamepadPath = "<Gamepad>/buttonSouth";
        private static readonly TimeSpan RebindTimeout = TimeSpan.FromSeconds(10);

        [UnityTest]
        public IEnumerator Rebind_PressingNewKey_CompletesAppliesOverrideAndFiresChanged() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var changedCount = 0;
                service.Bindings.Changed += () => changedCount++;

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Assert.That(service.Bindings.IsRebinding, Is.True);
                Press(keyboard.fKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(service.Bindings.IsRebinding, Is.False);
                Assert.That(result, Is.InstanceOf<RebindResult.Completed>());
                var completed = (RebindResult.Completed)result;
                Assert.That(completed.Path, Is.EqualTo("<Keyboard>/f"));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo("<Keyboard>/f"));
                Assert.That(store.Content, Is.Not.Null.And.Not.Empty);
                Assert.That(changedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator Rebind_PressingEscape_CancelsAndKeepsOriginalBinding() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var changedCount = 0;
                service.Bindings.Changed += () => changedCount++;

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.escapeKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(service.Bindings.IsRebinding, Is.False);
                Assert.That(result, Is.InstanceOf<RebindResult.Canceled>());
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
                Assert.That(changedCount, Is.EqualTo(0));
            });

        [UnityTest]
        public IEnumerator Rebind_WhileRunning_SecondCallThrows() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Assert.Throws<InvalidOperationException>(() =>
                    service.Bindings.RebindAsync(jump, index, CancellationToken.None)
                );

                Press(keyboard.escapeKey);
                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Canceled>());
            });

        [UnityTest]
        public IEnumerator Rebind_PressingConflictingKey_RestoresOriginalBinding() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var changedCount = 0;
                service.Bindings.Changed += () => changedCount++;

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.eKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Conflicted>());
                var conflicted = (RebindResult.Conflicted)result;
                Assert.That(conflicted.Conflict.Action.name, Is.EqualTo("Interact"));
                Assert.That(conflicted.Conflict.Path, Is.EqualTo("<Keyboard>/e"));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
                Assert.That(changedCount, Is.EqualTo(0));
            });

        [UnityTest]
        public IEnumerator Rebind_PressingGamepadButton_ReturnsDeviceMismatch() =>
            RunAsync(async () =>
            {
                var gamepad = InputSystem.AddDevice<Gamepad>();
                using var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var changedCount = 0;
                service.Bindings.Changed += () => changedCount++;

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(gamepad.buttonNorth);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.DeviceMismatch>());
                var mismatch = (RebindResult.DeviceMismatch)result;
                Assert.That(mismatch.ControlPath, Is.EqualTo("<Gamepad>/buttonNorth"));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
                Assert.That(store.Content, Is.Null);
                Assert.That(changedCount, Is.EqualTo(0));
            });

        [UnityTest]
        public IEnumerator Rebind_PressingKeyboardKeyOnGamepadBinding_ReturnsDeviceMismatch() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                InputSystem.AddDevice<Gamepad>();
                using var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpGamepadPath);

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.DeviceMismatch>());
                var mismatch = (RebindResult.DeviceMismatch)result;
                Assert.That(mismatch.ControlPath, Is.EqualTo("<Keyboard>/f"));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpGamepadPath));
                Assert.That(store.Content, Is.Null);
            });

        [UnityTest]
        public IEnumerator Rebind_PressingEscapeOnGamepadBinding_CancelsAndKeepsOriginalBinding() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                InputSystem.AddDevice<Gamepad>();
                using var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpGamepadPath);

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.escapeKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Canceled>());
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpGamepadPath));
            });

        [UnityTest]
        public IEnumerator Rebind_WhenCancellationTokenCanceled_ThrowsOperationCanceledExceptionAndRestoresMaps() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputService(master.Asset, store);
                service.SwitchMap(master.Player);
                using var overlay = service.EnableOverlayMap(master.Overlay);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                using var cts = new CancellationTokenSource();
                var task = service.Bindings.RebindAsync(jump, index, cts.Token);
                Assert.That(service.IsSuppressed, Is.True);
                Assert.That(((InputActionMap)master.Player).enabled, Is.False);
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.False);

                cts.Cancel();

                OperationCanceledException? caught = null;
                try
                {
                    await task.WithTimeout(RebindTimeout);
                }
                catch (OperationCanceledException ex)
                {
                    caught = ex;
                }

                Assert.That(caught, Is.Not.Null);
                Assert.That(caught!.CancellationToken, Is.EqualTo(cts.Token));
                Assert.That(service.Bindings.IsRebinding, Is.False);
                Assert.That(service.IsSuppressed, Is.False);
                Assert.That(((InputActionMap)master.Player).enabled, Is.True);
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
                Assert.That(store.Content, Is.Null);

                var followUpTask = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var followUpResult = await followUpTask.WithTimeout(RebindTimeout);
                Assert.That(followUpResult, Is.EqualTo(new RebindResult.Completed("<Keyboard>/f")));
            });

        [UnityTest]
        public IEnumerator Rebind_SuppressInputDefault_SuppressesAllMapsAndRestoresOnCompletionAndCancel() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                service.SwitchMap(master.Player);
                using var overlay = service.EnableOverlayMap(master.Overlay);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var completeTask = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Assert.That(service.IsSuppressed, Is.True);
                Assert.That(((InputActionMap)master.Player).enabled, Is.False);
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.False);
                Press(keyboard.fKey);

                var completed = await completeTask.WithTimeout(RebindTimeout);
                Assert.That(completed, Is.InstanceOf<RebindResult.Completed>());
                Assert.That(service.IsSuppressed, Is.False);
                Assert.That(((InputActionMap)master.Player).enabled, Is.True);
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);

                Release(keyboard.fKey);

                var cancelTask = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Assert.That(service.IsSuppressed, Is.True);
                Assert.That(((InputActionMap)master.Player).enabled, Is.False);
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.False);
                Press(keyboard.escapeKey);

                var canceled = await cancelTask.WithTimeout(RebindTimeout);
                Assert.That(canceled, Is.InstanceOf<RebindResult.Canceled>());
                Assert.That(service.IsSuppressed, Is.False);
                Assert.That(((InputActionMap)master.Player).enabled, Is.True);
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);
            });

        [UnityTest]
        public IEnumerator Rebind_SuppressInputDefault_RestoresPriorMapsWhenConfigureOperationThrows() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                service.SwitchMap(master.Player);
                using var overlay = service.EnableOverlayMap(master.Overlay);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var options = new RebindOptions
                {
                    ConfigureOperation = _ => throw new InvalidOperationException("boom"),
                };

                InvalidOperationException? caught = null;
                try
                {
                    await service.Bindings.RebindAsync(jump, index, options, CancellationToken.None);
                }
                catch (InvalidOperationException ex)
                {
                    caught = ex;
                }

                Assert.That(caught, Is.Not.Null);
                Assert.That(service.Bindings.IsRebinding, Is.False);
                Assert.That(service.IsSuppressed, Is.False);
                Assert.That(((InputActionMap)master.Player).enabled, Is.True);
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);

                var followUpTask = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var result = await followUpTask.WithTimeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.Completed("<Keyboard>/f")));
            });

        [UnityTest]
        public IEnumerator Rebind_SuppressInputFalse_DisablesOnlyTargetActionAndKeepsOtherMapsEnabled() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                service.SwitchMap(master.Player);
                using var overlay = service.EnableOverlayMap(master.Overlay);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var options = new RebindOptions { SuppressInput = false };

                var task = service.Bindings.RebindAsync(jump, index, options, CancellationToken.None);
                Assert.That(service.IsSuppressed, Is.False);
                Assert.That(jump.enabled, Is.False);
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);
                Press(keyboard.fKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Completed>());
                Assert.That(jump.enabled, Is.True);
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.True);
            });

        [UnityTest]
        public IEnumerator Rebind_RestoresOriginalDisabledState() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                Assert.That(jump.enabled, Is.False);

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Completed>());
                Assert.That(jump.enabled, Is.False);
            });

        [UnityTest]
        public IEnumerator Rebind_CustomCancelControlPath_CancelsWithoutDeviceMismatch() =>
            RunAsync(async () =>
            {
                InputSystem.AddDevice<Keyboard>();
                var gamepad = InputSystem.AddDevice<Gamepad>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var options = new RebindOptions { CancelControlPath = "<Gamepad>/start" };

                var task = service.Bindings.RebindAsync(jump, index, options, CancellationToken.None);
                Press(gamepad.startButton);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Canceled>());
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
            });

        [UnityTest]
        public IEnumerator Rebind_NullCancelControlPath_DisablesCancelControl() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                InputSystem.AddDevice<Gamepad>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpGamepadPath);
                var options = new RebindOptions { CancelControlPath = null };

                var task = service.Bindings.RebindAsync(jump, index, options, CancellationToken.None);
                Press(keyboard.escapeKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.DeviceMismatch("<Keyboard>/escape")));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpGamepadPath));
            });

        [UnityTest]
        public IEnumerator Rebind_ConfigureOperation_IsInvokedBeforeStart() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var configured = false;
                var options = new RebindOptions
                {
                    ConfigureOperation = op =>
                    {
                        configured = true;
                        Assert.That(op.started, Is.False);
                    },
                };

                var task = service.Bindings.RebindAsync(jump, index, options, CancellationToken.None);
                Assert.That(configured, Is.True);
                Press(keyboard.fKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.Completed("<Keyboard>/f")));
            });

        [UnityTest]
        public IEnumerator Dispose_WhileRebinding_CancelsInFlightOperationAndDisablesMaps() =>
            RunAsync(async () =>
            {
                InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                var service = new InputService(master.Asset, new FakeStore());
                service.SwitchMap(master.Player);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                service.Dispose();

                OperationCanceledException? caught = null;
                try
                {
                    await task.WithTimeout(RebindTimeout);
                }
                catch (OperationCanceledException ex)
                {
                    caught = ex;
                }

                Assert.That(caught, Is.Not.Null);
                Assert.That(service.Bindings.IsRebinding, Is.False);
                Assert.That(((InputActionMap)master.Player).enabled, Is.False);
            });

        [UnityTest]
        public IEnumerator RebindBuilder_FluentChain_CompletesAndFiresIsRebindingChanged() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = InputService.FromAsset(master.Asset).WithBindingStore(store).Build();
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var rebindingStates = new List<bool>();
                service.Bindings.IsRebindingChanged += state => rebindingStates.Add(state);

                var task = service
                    .Bindings.Rebind(jump, index)
                    .CancelWith("<Keyboard>/backspace")
                    .Exclude("<Mouse>/scroll")
                    .SuppressInput(true)
                    .StartAsync(CancellationToken.None);

                Assert.That(service.Bindings.IsRebinding, Is.True);
                Press(keyboard.hKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Completed>());
                Assert.That(((RebindResult.Completed)result).Path, Is.EqualTo("<Keyboard>/h"));
                Assert.That(rebindingStates, Is.EqualTo(new[] { true, false }));
            });

        [UnityTest]
        public IEnumerator Rebind_WithExistingOverride_RestoresPreviousOverrideOnCancelAndConflict() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                jump.ApplyBindingOverride(index, "<Keyboard>/g");

                var cancelTask = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.escapeKey);
                var cancelResult = await cancelTask.WithTimeout(RebindTimeout);
                Assert.That(cancelResult, Is.InstanceOf<RebindResult.Canceled>());
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo("<Keyboard>/g"));

                Release(keyboard.escapeKey);
                InputSystem.Update();
                await Awaitable.NextFrameAsync();

                var conflictTask = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.eKey);
                var conflictResult = await conflictTask.WithTimeout(RebindTimeout);
                Assert.That(conflictResult, Is.InstanceOf<RebindResult.Conflicted>());
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo("<Keyboard>/g"));
            });

        [UnityTest]
        public IEnumerator Rebind_SamePathAndExcludedControl_CompletesAndIgnoresExcluded() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var changedCount = 0;
                service.Bindings.Changed += () => changedCount++;

                // 除外指定キーは無視され、現在の同一パス押下で Completed になる
                var task = service
                    .Bindings.Rebind(jump, index)
                    .Exclude("<Keyboard>/h")
                    .StartAsync(CancellationToken.None);
                Press(keyboard.hKey);
                Release(keyboard.hKey);
                Assert.That(service.Bindings.IsRebinding, Is.True);

                Press(keyboard.spaceKey);
                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.Completed(JumpKeyboardPath)));
                Assert.That(changedCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator Rebind_WhileRebinding_LoadResetResetAllThrowAndCompositePartSucceeds() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var move = master.Player.Move;
                var upIndex = FindBindingIndex(move, "<Keyboard>/w");

                var task = service.Bindings.RebindAsync(move, upIndex, CancellationToken.None);
                Assert.Throws<InvalidOperationException>(() => service.Bindings.Load());
                Assert.Throws<InvalidOperationException>(() => service.Bindings.Reset(move, upIndex));
                Assert.Throws<InvalidOperationException>(() => service.Bindings.ResetAll());

                Press(keyboard.iKey);
                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.Completed("<Keyboard>/i")));
                Assert.That(move.bindings[upIndex].effectivePath, Is.EqualTo("<Keyboard>/i"));
            });

        [UnityTest]
        public IEnumerator Rebind_WhenStoreSaveThrows_RollsBackOverrideDoesNotFireChangedAndClearsIsRebinding() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                var store = new FakeStore { SaveException = new InvalidOperationException("save failed") };
                using var service = new InputService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var changedCount = 0;
                service.Bindings.Changed += () => changedCount++;

                var defaultTask = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                InvalidOperationException? defaultCaught = null;
                try
                {
                    await defaultTask.WithTimeout(RebindTimeout);
                }
                catch (InvalidOperationException ex)
                {
                    defaultCaught = ex;
                }

                Assert.That(defaultCaught, Is.Not.Null);
                Assert.That(jump.bindings[index].overridePath, Is.Null);
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
                Assert.That(changedCount, Is.EqualTo(0));
                Assert.That(service.Bindings.IsRebinding, Is.False);

                Release(keyboard.fKey);
                InputSystem.Update();
                await Awaitable.NextFrameAsync();

                jump.ApplyBindingOverride(index, "<Keyboard>/g");

                var overrideTask = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.hKey);

                InvalidOperationException? overrideCaught = null;
                try
                {
                    await overrideTask.WithTimeout(RebindTimeout);
                }
                catch (InvalidOperationException ex)
                {
                    overrideCaught = ex;
                }

                Assert.That(overrideCaught, Is.Not.Null);
                Assert.That(jump.bindings[index].overridePath, Is.EqualTo("<Keyboard>/g"));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo("<Keyboard>/g"));
                Assert.That(changedCount, Is.EqualTo(0));
                Assert.That(service.Bindings.IsRebinding, Is.False);
            });

        [UnityTest]
        public IEnumerator Rebind_WithOuterSuppressScope_KeepsSuppressedAndMapsDisabledAfterCompletion() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                service.SwitchMap(master.Player);
                using var overlay = service.EnableOverlayMap(master.Overlay);
                using var outer = service.Suppress();
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.Completed("<Keyboard>/f")));
                Assert.That(service.IsSuppressed, Is.True);
                Assert.That(((InputActionMap)master.Player).enabled, Is.False);
                Assert.That(((InputActionMap)master.Overlay).enabled, Is.False);
            });

        [UnityTest]
        public IEnumerator Rebind_UnmanagedEnabledAction_RestoresEnabledStateAfterCompletion() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                jump.Enable();
                Assert.That(jump.enabled, Is.True);

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Assert.That(jump.enabled, Is.False);
                Press(keyboard.fKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.Completed("<Keyboard>/f")));
                Assert.That(jump.enabled, Is.True);
            });

        [UnityTest]
        public IEnumerator Rebind_WhenCompleted_ChangedHandlerSeesIsRebindingFalse() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                bool? isRebindingDuringChanged = null;
                service.Bindings.Changed += () => isRebindingDuringChanged = service.Bindings.IsRebinding;

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.Completed("<Keyboard>/f")));
                Assert.That(isRebindingDuringChanged, Is.False);
            });

        [UnityTest]
        public IEnumerator Rebind_DuringNextFrameWait_BlocksConcurrentOperationsAndHandlesDispose() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                var service = new InputService(master.Asset, new FakeStore(), ownsAsset: false);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var originalPath = jump.bindings[index].effectivePath;

                var task = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                // NextFrameAsync 待機中も IsRebinding は true のまま排他される
                Assert.That(service.Bindings.IsRebinding, Is.True);
                Assert.Throws<InvalidOperationException>(() => service.Bindings.ResetAll());

                service.Dispose();

                var canceled = false;
                try
                {
                    await task.WithTimeout(RebindTimeout);
                }
                catch (OperationCanceledException)
                {
                    canceled = true;
                }

                Assert.That(canceled, Is.True);
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(originalPath));
            });

        [UnityTest]
        public IEnumerator Rebind_DefaultConflictScope_AllowsOtherMapKeyAndEntireAssetRejects() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                // UI.Submit の <Keyboard>/enter は別マップのため、既定の SameActionMap では競合しない
                var defaultTask = service.Bindings.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.enterKey);

                var defaultResult = await defaultTask.WithTimeout(RebindTimeout);
                Assert.That(defaultResult, Is.EqualTo(new RebindResult.Completed("<Keyboard>/enter")));
                Assert.That(((RebindResult.Completed)defaultResult).ResolvedConflict, Is.Null);
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo("<Keyboard>/enter"));

                Release(keyboard.enterKey);
                InputSystem.Update();
                await Awaitable.NextFrameAsync();

                service.Bindings.Reset(jump, index);

                var entireAssetTask = service
                    .Bindings.Rebind(jump, index)
                    .WithConflictScope(RebindConflictScope.EntireAsset)
                    .StartAsync(CancellationToken.None);
                Press(keyboard.enterKey);

                var entireAssetResult = await entireAssetTask.WithTimeout(RebindTimeout);
                Assert.That(entireAssetResult, Is.InstanceOf<RebindResult.Conflicted>());
                var conflicted = (RebindResult.Conflicted)entireAssetResult;
                Assert.That(conflicted.Conflict.Action.name, Is.EqualTo("Submit"));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
            });

        [UnityTest]
        public IEnumerator Rebind_ConflictResolutionSwap_SwapsSlotsAndSetsResolvedConflict() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);
                var interact = master.Player.Interact;
                var interactIndex = FindBindingIndex(interact, "<Keyboard>/e");

                var task = service
                    .Bindings.Rebind(jump, jumpIndex)
                    .WithConflictResolution(RebindConflictResolution.Swap)
                    .StartAsync(CancellationToken.None);
                Press(keyboard.eKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Completed>());
                var completed = (RebindResult.Completed)result;
                Assert.That(completed.Path, Is.EqualTo("<Keyboard>/e"));
                Assert.That(completed.ResolvedConflict, Is.Not.Null);
                Assert.That(completed.ResolvedConflict!.Value.Action, Is.SameAs(interact));
                Assert.That(completed.ResolvedConflict.Value.BindingIndex, Is.EqualTo(interactIndex));
                Assert.That(completed.ResolvedConflict.Value.Path, Is.EqualTo("<Keyboard>/e"));
                Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo("<Keyboard>/e"));
                Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(JumpKeyboardPath));
            });

        [UnityTest]
        public IEnumerator Rebind_ConflictResolutionOverwrite_UnbindsConflictingSlotAndSetsResolvedConflict() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);
                var interact = master.Player.Interact;
                var interactIndex = FindBindingIndex(interact, "<Keyboard>/e");

                var task = service
                    .Bindings.Rebind(jump, jumpIndex)
                    .WithConflictResolution(RebindConflictResolution.Overwrite)
                    .StartAsync(CancellationToken.None);
                Press(keyboard.eKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Completed>());
                var completed = (RebindResult.Completed)result;
                Assert.That(completed.Path, Is.EqualTo("<Keyboard>/e"));
                Assert.That(completed.ResolvedConflict, Is.Not.Null);
                Assert.That(completed.ResolvedConflict!.Value.Action, Is.SameAs(interact));
                Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo("<Keyboard>/e"));
                Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo(string.Empty));
            });

        [UnityTest]
        public IEnumerator Rebind_ConflictResolutionAllow_KeepsConflictingSlotWithNullResolvedConflict() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);
                var interact = master.Player.Interact;
                var interactIndex = FindBindingIndex(interact, "<Keyboard>/e");

                var task = service
                    .Bindings.Rebind(jump, jumpIndex)
                    .WithConflictResolution(RebindConflictResolution.Allow)
                    .StartAsync(CancellationToken.None);
                Press(keyboard.eKey);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Completed>());
                var completed = (RebindResult.Completed)result;
                Assert.That(completed.Path, Is.EqualTo("<Keyboard>/e"));
                Assert.That(completed.ResolvedConflict, Is.Null);
                Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo("<Keyboard>/e"));
                Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo("<Keyboard>/e"));
            });

        [UnityTest]
        public IEnumerator Rebind_ConflictResolutionSwap_WhenStoreSaveThrows_RollsBackBothSlots() =>
            RunAsync(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                using var master = new TestInputMaster();
                var store = new FakeStore { SaveException = new InvalidOperationException("save failed") };
                using var service = new InputService(master.Asset, store);
                var jump = master.Player.Jump;
                var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);
                var interact = master.Player.Interact;
                var interactIndex = FindBindingIndex(interact, "<Keyboard>/e");

                var task = service
                    .Bindings.Rebind(jump, jumpIndex)
                    .WithConflictResolution(RebindConflictResolution.Swap)
                    .StartAsync(CancellationToken.None);
                Press(keyboard.eKey);

                InvalidOperationException? caught = null;
                try
                {
                    await task.WithTimeout(RebindTimeout);
                }
                catch (InvalidOperationException ex)
                {
                    caught = ex;
                }

                Assert.That(caught, Is.Not.Null);
                Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo(JumpKeyboardPath));
                Assert.That(interact.bindings[interactIndex].effectivePath, Is.EqualTo("<Keyboard>/e"));
            });

        [UnityTest]
        public IEnumerator Rebind_AllowScrollWheelDirections_BindsScrollDirectionControl() =>
            RunAsync(async () =>
            {
                var mouse = InputSystem.AddDevice<Mouse>();
                using var master = new TestInputMaster();
                using var service = new InputService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service
                    .Bindings.Rebind(jump, jumpIndex)
                    .AllowScrollWheelDirections()
                    .StartAsync(CancellationToken.None);
                Set(mouse.scroll, new Vector2(0f, 120f));

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.Completed("<Mouse>/scroll/up")));
                Assert.That(jump.bindings[jumpIndex].effectivePath, Is.EqualTo("<Mouse>/scroll/up"));
            });

        private static IEnumerator RunAsync(Func<Task> body)
        {
            var task = body();
            while (!task.IsCompleted)
                yield return null;

            if (task.IsFaulted && task.Exception is not null)
                ExceptionDispatchInfo.Capture(task.Exception.InnerException ?? task.Exception).Throw();
        }

        private static int FindBindingIndex(InputAction action, string path)
        {
            for (var i = 0; i < action.bindings.Count; i++)
            {
                if (action.bindings[i].path == path)
                    return i;
            }

            throw new AssertionException($"Binding not found: {action.name} {path}");
        }

        private sealed class FakeStore : IInputBindingStore
        {
            public string? Content { get; private set; }
            public Exception? SaveException { get; set; }

            public string? LoadOverridesJson() => Content;

            public void SaveOverridesJson(string overridesJson)
            {
                if (SaveException is not null)
                    throw SaveException;

                Content = overridesJson;
            }

            public void Clear() => Content = null;
        }
    }

    internal static class ValueTaskTestExtensions
    {
        public static async Task<T> WithTimeout<T>(this ValueTask<T> valueTask, TimeSpan timeout)
        {
            var task = valueTask.AsTask();
            var deadline = Time.realtimeSinceStartup + (float)timeout.TotalSeconds;
            while (!task.IsCompleted)
            {
                if (Time.realtimeSinceStartup >= deadline)
                    throw new TimeoutException($"Operation timed out after {timeout}.");

                await Awaitable.NextFrameAsync();
            }

            return await task;
        }
    }
}
