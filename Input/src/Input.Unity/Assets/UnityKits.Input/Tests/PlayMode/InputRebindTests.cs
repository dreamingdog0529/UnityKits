using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityKits.Input;

namespace UnityKits.Input.Tests
{
    public sealed class InputRebindTests : InputTestFixture
    {
        private const string JumpKeyboardPath = "<Keyboard>/space";
        private const string JumpGamepadPath = "<Gamepad>/buttonSouth";

        [UnityTest]
        public IEnumerator Rebind_PressingNewKey_CompletesAndAppliesOverride() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var result = await task.Timeout(TimeSpan.FromSeconds(10));
                Assert.That(result.Status, Is.EqualTo(RebindStatus.Completed));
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
                var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.escapeKey);

                var result = await task.Timeout(TimeSpan.FromSeconds(10));
                Assert.That(result.Status, Is.EqualTo(RebindStatus.Canceled));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
            });

        [UnityTest]
        public IEnumerator Rebind_WhileRunning_SecondCallThrows() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Assert.Throws<InvalidOperationException>(() => service.RebindAsync(jump, index, CancellationToken.None));

                Press(keyboard.escapeKey);
                var result = await task.Timeout(TimeSpan.FromSeconds(10));
                Assert.That(result.Status, Is.EqualTo(RebindStatus.Canceled));
            });

        [UnityTest]
        public IEnumerator Rebind_PressingConflictingKey_RestoresOriginalBinding() =>
            UniTask.ToCoroutine(async () =>
            {
                var keyboard = InputSystem.AddDevice<Keyboard>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.eKey);

                var result = await task.Timeout(TimeSpan.FromSeconds(10));
                Assert.That(result.Status, Is.EqualTo(RebindStatus.Conflict));
                Assert.That(result.Conflict, Is.Not.Null);
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
            });

        [UnityTest]
        public IEnumerator Rebind_PressingGamepadButton_ReturnsDeviceMismatch() =>
            UniTask.ToCoroutine(async () =>
            {
                var gamepad = InputSystem.AddDevice<Gamepad>();
                var master = new TestInputMaster();
                var store = new FakeStore();
                var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpKeyboardPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(gamepad.buttonNorth);

                var result = await task.Timeout(TimeSpan.FromSeconds(10));
                Assert.That(result.Status, Is.EqualTo(RebindStatus.DeviceMismatch));
                Assert.That(result.NewPath, Is.EqualTo("<Gamepad>/buttonNorth"));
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
                var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpGamepadPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.fKey);

                var result = await task.Timeout(TimeSpan.FromSeconds(10));
                Assert.That(result.Status, Is.EqualTo(RebindStatus.DeviceMismatch));
                Assert.That(result.NewPath, Is.EqualTo("<Keyboard>/f"));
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
                var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
                var jump = master.Player.Jump;
                var index = FindBindingIndex(jump, JumpGamepadPath);

                var task = service.RebindAsync(jump, index, CancellationToken.None);
                Press(keyboard.escapeKey);

                var result = await task.Timeout(TimeSpan.FromSeconds(10));
                Assert.That(result.Status, Is.EqualTo(RebindStatus.Canceled));
                Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpGamepadPath));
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

            public string? Load() => Content;

            public void Save(string json) => Content = json;

            public void Clear() => Content = null;
        }
    }
}
