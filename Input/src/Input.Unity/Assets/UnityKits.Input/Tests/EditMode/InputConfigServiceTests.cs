#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityKits.Input;

namespace UnityKits.Input.Tests
{
    public sealed class InputConfigServiceTests
    {
        private const string JumpKeyboardPath = "<Keyboard>/space";
        private const string JumpGamepadPath = "<Gamepad>/buttonSouth";
        private const string InteractKeyboardPath = "<Keyboard>/e";
        private const string UnusedKeyboardPath = "<Keyboard>/f";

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
        public void Load_WithoutSavedData_KeepsDefaultBindings()
        {
            var store = new FakeStore();
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, store);

            service.Load();

            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            Assert.That(jump.bindings[index].overridePath, Is.Null);
            Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
        }

        [Test]
        public void SaveAndLoad_RoundTripsBindingOverride()
        {
            var store = new FakeStore();
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, store);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);

            service.Save();

            Assert.That(store.Json, Is.Not.Null.And.Not.Empty);

            var loadedMaster = new TestInputMaster();
            var loadedService = new InputConfigService(loadedMaster.Asset, store);
            loadedService.Load();

            var loadedJump = loadedMaster.Player.Jump;
            Assert.That(loadedJump.bindings[index].effectivePath, Is.EqualTo(UnusedKeyboardPath));
        }

        [Test]
        public void ResetBinding_RestoresDefaultAndSaves()
        {
            var store = new FakeStore();
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, store);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);
            service.Save();

            service.ResetBinding(jump, index);

            Assert.That(jump.bindings[index].overridePath, Is.Null);
            Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));

            // 保存側にも反映されている（新しいアセットへ読み込むと既定のまま）
            var loadedMaster = new TestInputMaster();
            var loadedService = new InputConfigService(loadedMaster.Asset, store);
            loadedService.Load();
            Assert.That(loadedMaster.Player.Jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
        }

        [Test]
        public void ResetAll_RestoresAllBindingsAndClearsStore()
        {
            var store = new FakeStore();
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, store);
            var jump = master.Player.Jump;
            var jumpIndex = FindBindingIndex(jump, JumpKeyboardPath);
            var interact = master.Player.Interact;
            var interactIndex = FindBindingIndex(interact, InteractKeyboardPath);
            jump.ApplyBindingOverride(jumpIndex, UnusedKeyboardPath);
            interact.ApplyBindingOverride(interactIndex, "<Keyboard>/g");
            service.Save();

            service.ResetAll();

            Assert.That(jump.bindings[jumpIndex].overridePath, Is.Null);
            Assert.That(interact.bindings[interactIndex].overridePath, Is.Null);
            Assert.That(store.Json, Is.Null);
        }

        [Test]
        public void FindConflict_DetectsPathUsedByOtherAction()
        {
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, InteractKeyboardPath);

            var conflict = service.FindConflict(jump, index);

            Assert.That(conflict, Is.Not.Null);
            Assert.That(conflict!.Value.Action.name, Is.EqualTo("Interact"));
            Assert.That(conflict.Value.Path, Is.EqualTo(InteractKeyboardPath));
        }

        [Test]
        public void FindConflict_ReturnsNullForUnusedPath()
        {
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);

            Assert.That(service.FindConflict(jump, index), Is.Null);
        }

        [Test]
        public void FindConflict_IgnoresBindingInNonOverlappingGroup()
        {
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);

            // Jump 自身のゲームパッド側バインディングと同じパスだが、グループが重ならないので競合にしない
            jump.ApplyBindingOverride(index, JumpGamepadPath);

            Assert.That(service.FindConflict(jump, index), Is.Null);
        }

        [Test]
        public void RebindAsync_CompositeBinding_Throws()
        {
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, new FakeStore());
            var move = master.Player.Move;
            var compositeIndex = -1;
            for (var i = 0; i < move.bindings.Count; i++)
            {
                if (move.bindings[i].isComposite)
                {
                    compositeIndex = i;
                    break;
                }
            }

            Assert.That(compositeIndex, Is.GreaterThanOrEqualTo(0));
            Assert.Throws<ArgumentException>(() => service.RebindAsync(move, compositeIndex));
        }

        [Test]
        public void RebindAsync_OutOfRangeIndex_Throws()
        {
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;

            Assert.Throws<ArgumentOutOfRangeException>(() => service.RebindAsync(jump, jump.bindings.Count));
        }

        [Test]
        public void IsDeviceAllowed_KeyboardMouseBinding_AcceptsKeyboardAndMouseOnly()
        {
            var master = new TestInputMaster();
            var jump = master.Player.Jump;
            var binding = jump.bindings[FindBindingIndex(jump, JumpKeyboardPath)];

            Assert.That(InputBindingRules.IsDeviceAllowed(master.Asset, binding, "<Keyboard>/f"), Is.True);
            Assert.That(InputBindingRules.IsDeviceAllowed(master.Asset, binding, "<Mouse>/leftButton"), Is.True);
            Assert.That(InputBindingRules.IsDeviceAllowed(master.Asset, binding, "<Gamepad>/buttonSouth"), Is.False);
        }

        [Test]
        public void IsDeviceAllowed_GamepadBinding_AcceptsGamepadOnly()
        {
            var master = new TestInputMaster();
            var jump = master.Player.Jump;
            var binding = jump.bindings[FindBindingIndex(jump, JumpGamepadPath)];

            Assert.That(InputBindingRules.IsDeviceAllowed(master.Asset, binding, "<Gamepad>/buttonNorth"), Is.True);
            Assert.That(InputBindingRules.IsDeviceAllowed(master.Asset, binding, "<Keyboard>/f"), Is.False);
        }

        [Test]
        public void Load_WithSavedData_LogsThatOverridesWereApplied()
        {
            var store = new FakeStore();
            var master = new TestInputMaster();
            var setupService = new InputConfigService(master.Asset, store);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);
            setupService.Save();

            var logger = new FakeLogger();
            var loadedMaster = new TestInputMaster();
            var service = new InputConfigService(loadedMaster.Asset, store, logger);

            service.Load();

            Assert.That(logger.Messages, Has.Count.EqualTo(1));
        }

        /// <summary>メモリ上にだけ保持する保存先フェイク</summary>
        private sealed class FakeStore : IInputBindingStore
        {
            public string? Json { get; private set; }

            public string? Load() => Json;

            public void Save(string json) => Json = json;

            public void Clear() => Json = null;
        }

        /// <summary>ログの出力先フェイク。整形済みメッセージを貯める</summary>
        private sealed class FakeLogger : ILogger<InputConfigService>
        {
            public List<string> Messages { get; } = new();

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                Messages.Add(formatter(state, exception));
            }
        }
    }
}
