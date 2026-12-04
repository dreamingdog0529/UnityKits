using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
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
        public IEnumerator Rebind_PressingNewKey_CompletesAndAppliesOverride() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputBindingService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Completed>());
                var completed = (RebindResult.Completed)result;
                Assert.That(completed.Path, Is.EqualTo("<Keyboard>/f"));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo("<Keyboard>/f"));
                Assert.That(store.Content, Is.Not.Null.And.Not.Empty);
            });

        [UnityTest]
        public IEnumerator Rebind_PressingEscape_CancelsAndKeepsOriginalBinding() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputBindingService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.escapeKey);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Canceled>());
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
            });

        [UnityTest]
        public IEnumerator Rebind_WhileRunning_SecondCallThrows() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputBindingService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Assert.Throws<InvalidOperationException>(() => service.RebindAsync(jump, index, CancellationToken.None));

                Press(keyboard.escapeKey);
                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Canceled>());
            });

        [UnityTest]
        public IEnumerator Rebind_PressingConflictingKey_RestoresOriginalBinding() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputBindingService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.eKey);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Conflicted>());
                var conflicted = (RebindResult.Conflicted)result;
                Assert.That(conflicted.Conflict.Action.name, Is.EqualTo("Interact"));
                Assert.That(conflicted.Conflict.Path, Is.EqualTo("<Keyboard>/e"));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
            });

        [UnityTest]
        public IEnumerator Rebind_PressingGamepadButton_ReturnsDeviceMismatch() =>
            UniTask.ToCoroutine(async () =>
            {
                var gamepad = InputSystem.AddDevice<Gamepad>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputBindingService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(gamepad.buttonNorth);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.DeviceMismatch>());
                var mismatch = (RebindResult.DeviceMismatch)result;
                Assert.That(mismatch.ControlPath, Is.EqualTo("<Gamepad>/buttonNorth"));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
                Assert.That(store.Content, Is.Null);
            });

        [UnityTest]
        public IEnumerator Rebind_PressingKeyboardKeyOnGamepadBinding_ReturnsDeviceMismatch() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                InputSystem.AddDevice<Gamepad>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputBindingService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpGamepadPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.DeviceMismatch>());
                var mismatch = (RebindResult.DeviceMismatch)result;
                Assert.That(mismatch.ControlPath, Is.EqualTo("<Keyboard>/f"));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpGamepadPath));
                Assert.That(store.Content, Is.Null);
            });

        [UnityTest]
        public IEnumerator Rebind_PressingEscapeOnGamepadBinding_CancelsAndKeepsOriginalBinding() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                InputSystem.AddDevice<Gamepad>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputBindingService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpGamepadPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.escapeKey);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Canceled>());
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpGamepadPath));
            });

        [UnityTest]
        public IEnumerator Rebind_WhenCancellationTokenCanceled_ThrowsOperationCanceledExceptionAndCleansUp() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                using var service = new InputBindingService(master.Asset, store);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                jump.Enable();

                using var cts = new CancellationTokenSource();
                var task = service.RebindAsync(jump, index, cts.Token);
                cts.Cancel();

                OperationCanceledException? caught = null;
                try
                {
                    await task;
                }
                catch (OperationCanceledException ex)
                {
                    caught = ex;
                }

                Assert.That(caught, Is.Not.Null);
                Assert.That(caught!.CancellationToken, Is.EqualTo(cts.Token));
                Assert.That(jump.enabled, Is.True);
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
                Assert.That(store.Content, Is.Null);

                var followUpTask = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var followUpResult = await followUpTask.Timeout(RebindTimeout);
                Assert.That(followUpResult, Is.EqualTo(new RebindResult.Completed("<Keyboard>/f")));
            });

        [UnityTest]
        public IEnumerator Rebind_RestoresOriginalDisabledState() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                using var service = new InputBindingService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                Assert.That(jump.enabled, Is.False);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Completed>());
                Assert.That(jump.enabled, Is.False);
            });

        [UnityTest]
        public IEnumerator Rebind_RestoresOriginalEnabledState() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                using var service = new InputBindingService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                jump.Enable();

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Assert.That(jump.enabled, Is.False);
                Press(keyboard.fKey);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Completed>());
                Assert.That(jump.enabled, Is.True);
            });

        [UnityTest]
        public IEnumerator Rebind_CustomCancelControlPath_CancelsWithoutDeviceMismatch() =>
            UniTask.ToCoroutine(async () =>
            {
                InputSystem.AddDevice<Keyboard>();
                var gamepad = InputSystem.AddDevice<Gamepad>();
                var master = new TestInputMaster();
                using var service = new InputBindingService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                var options = new RebindOptions { CancelControlPath = "<Gamepad>/start" };

                var task = service.RebindAsync(jump, index, options, CancellationToken.None);
                Press(gamepad.startButton);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Canceled>());
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
            });

        [UnityTest]
        public IEnumerator Rebind_NullCancelControlPath_DisablesCancelControl() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                InputSystem.AddDevice<Gamepad>();
                var master = new TestInputMaster();
                using var service = new InputBindingService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpGamepadPath);
                var options = new RebindOptions { CancelControlPath = null };

                var task = service.RebindAsync(jump, index, options, CancellationToken.None);
                Press(keyboard.escapeKey);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.DeviceMismatch("<Keyboard>/escape")));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpGamepadPath));
            });

        [UnityTest]
        public IEnumerator Rebind_ConfigureOperation_IsInvokedBeforeStart() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                using var service = new InputBindingService(master.Asset, new FakeStore());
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

                var task = service.RebindAsync(jump, index, options, CancellationToken.None);
                Assert.That(configured, Is.True);
                Press(keyboard.fKey);

                var result = await task.Timeout(RebindTimeout);
                Assert.That(result, Is.EqualTo(new RebindResult.Completed("<Keyboard>/f")));
            });

        [UnityTest]
        public IEnumerator Dispose_WhileRebinding_CancelsInFlightOperationAndRestoresActionState() =>
            UniTask.ToCoroutine(async () =>
            {
                InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                var service = new InputBindingService(master.Asset, new FakeStore());
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);
                jump.Enable();

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                service.Dispose();

                OperationCanceledException? caught = null;
                try
                {
                    await task;
                }
                catch (OperationCanceledException ex)
                {
                    caught = ex;
                }

                Assert.That(caught, Is.Not.Null);
                Assert.That(jump.enabled, Is.True);
            });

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

            public string? LoadOverridesJson() => Content;

            public void SaveOverridesJson(string overridesJson) => Content = overridesJson;

            public void Clear() => Content = null;
        }
    }
}
