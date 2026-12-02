using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityEngine;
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
            var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);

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
            var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);

            service.Save();

            Assert.That(store.Json, Is.Not.Null.And.Not.Empty);

            var loadedMaster = new TestInputMaster();
            var loadedService = new InputConfigService(loadedMaster.Asset, store, NullLogger<InputConfigService>.Instance);
            loadedService.Load();

            var loadedJump = loadedMaster.Player.Jump;
            Assert.That(loadedJump.bindings[index].effectivePath, Is.EqualTo(UnusedKeyboardPath));
        }

        [Test]
        public void ResetBinding_RestoresDefaultAndSaves()
        {
            var store = new FakeStore();
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);
            service.Save();

            service.ResetBinding(jump, index);

            Assert.That(jump.bindings[index].overridePath, Is.Null);
            Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));

            var loadedMaster = new TestInputMaster();
            var loadedService = new InputConfigService(loadedMaster.Asset, store, NullLogger<InputConfigService>.Instance);
            loadedService.Load();
            Assert.That(loadedMaster.Player.Jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
        }

        [Test]
        public void ResetAll_RestoresAllBindingsAndClearsStore()
        {
            var store = new FakeStore();
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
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
            var service = new InputConfigService(master.Asset, new FakeStore(), NullLogger<InputConfigService>.Instance);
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
            var service = new InputConfigService(master.Asset, new FakeStore(), NullLogger<InputConfigService>.Instance);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);

            Assert.That(service.FindConflict(jump, index), Is.Null);
        }

        [Test]
        public void FindConflict_IgnoresBindingInNonOverlappingGroup()
        {
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, new FakeStore(), NullLogger<InputConfigService>.Instance);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);

            jump.ApplyBindingOverride(index, JumpGamepadPath);

            Assert.That(service.FindConflict(jump, index), Is.Null);
        }

        [Test]
        public void FindConflict_CompositePart_IsDetected()
        {
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, new FakeStore(), NullLogger<InputConfigService>.Instance);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, "<Keyboard>/w");

            var conflict = service.FindConflict(jump, index);

            Assert.That(conflict, Is.Not.Null);
            Assert.That(conflict!.Value.Action.name, Is.EqualTo("Move"));
        }

        [Test]
        public void FindConflict_CompositeHeading_IsIgnored()
        {
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, new FakeStore(), NullLogger<InputConfigService>.Instance);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, "Dpad");

            Assert.That(service.FindConflict(jump, index), Is.Null);
        }

        [Test]
        public void FindConflict_EmptyGroup_OverlapsAllGroups()
        {
            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            var map = asset.AddActionMap("M");
            var actionA = map.AddAction("A", InputActionType.Button);
            var actionB = map.AddAction("B", InputActionType.Button);
            map.AddBinding("<Keyboard>/space", actionA, groups: "");
            map.AddBinding("<Keyboard>/space", actionB, groups: "Gamepad");
            var service = new InputConfigService(asset, new FakeStore(), NullLogger<InputConfigService>.Instance);

            var conflict = service.FindConflict(actionA, 0);

            Assert.That(conflict, Is.Not.Null);
            Assert.That(conflict!.Value.Action.name, Is.EqualTo("B"));
        }

        [Test]
        public void IsDeviceAllowed_BindingWithoutGroup_AllowsAnyDevice()
        {
            var master = new TestInputMaster();
            var binding = new InputBinding { path = JumpKeyboardPath, groups = "" };

            Assert.That(InputBindingRules.IsDeviceAllowed(master.Asset, binding, "<Gamepad>/buttonSouth"), Is.True);
        }

        [Test]
        public void IsDeviceAllowed_GroupWithoutScheme_AllowsAnyDevice()
        {
            var master = new TestInputMaster();
            var binding = new InputBinding { path = JumpKeyboardPath, groups = "NoSuchGroup" };

            Assert.That(InputBindingRules.IsDeviceAllowed(master.Asset, binding, "<Keyboard>/f"), Is.True);
        }

        [Test]
        public void RebindAsync_CompositeBinding_Throws()
        {
            var master = new TestInputMaster();
            var service = new InputConfigService(master.Asset, new FakeStore(), NullLogger<InputConfigService>.Instance);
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
            var service = new InputConfigService(master.Asset, new FakeStore(), NullLogger<InputConfigService>.Instance);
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
            var setupService = new InputConfigService(master.Asset, store, NullLogger<InputConfigService>.Instance);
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

        private sealed class FakeStore : IInputBindingStore
        {
            public string? Json { get; private set; }

            public string? Load() => Json;

            public void Save(string json) => Json = json;

            public void Clear() => Json = null;
        }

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
