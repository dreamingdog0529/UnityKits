using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    public sealed class InputBindingServiceTests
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
        public void Constructor_WithoutLogger_DefaultsToNullLogger()
        {
            var master = new TestInputMaster();

            Assert.DoesNotThrow(() =>
            {
                using var service = new InputBindingService(master.Asset, new FakeStore());
                service.Load();
            });
        }

        [Test]
        public void Load_WithoutSavedData_KeepsDefaultBindings()
        {
            var store = new FakeStore();
            var master = new TestInputMaster();
            using var service = new InputBindingService(master.Asset, store);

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
            using var service = new InputBindingService(master.Asset, store);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);

            service.Save();

            Assert.That(store.Json, Is.Not.Null.And.Not.Empty);

            var loadedMaster = new TestInputMaster();
            using var loadedService = new InputBindingService(loadedMaster.Asset, store);
            loadedService.Load();

            var loadedJump = loadedMaster.Player.Jump;
            Assert.That(loadedJump.bindings[index].effectivePath, Is.EqualTo(UnusedKeyboardPath));
        }

        [Test]
        public void Reset_RestoresDefaultAndSaves()
        {
            var store = new FakeStore();
            var master = new TestInputMaster();
            using var service = new InputBindingService(master.Asset, store);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);
            service.Save();

            service.Reset(jump, index);

            Assert.That(jump.bindings[index].overridePath, Is.Null);
            Assert.That(jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));

            var loadedMaster = new TestInputMaster();
            using var loadedService = new InputBindingService(loadedMaster.Asset, store);
            loadedService.Load();
            Assert.That(loadedMaster.Player.Jump.bindings[index].effectivePath, Is.EqualTo(JumpKeyboardPath));
        }

        [Test]
        public void Reset_ActionFromAnotherAsset_ThrowsArgumentException()
        {
            var master = new TestInputMaster();
            var otherMaster = new TestInputMaster();
            using var service = new InputBindingService(master.Asset, new FakeStore());

            Assert.Throws<ArgumentException>(() => service.Reset(otherMaster.Player.Jump, 0));
        }

        [Test]
        public void ResetAll_RestoresAllBindingsAndClearsStore()
        {
            var store = new FakeStore();
            var master = new TestInputMaster();
            using var service = new InputBindingService(master.Asset, store);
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
            using var service = new InputBindingService(master.Asset, new FakeStore());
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
            using var service = new InputBindingService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);

            Assert.That(service.FindConflict(jump, index), Is.Null);
        }

        [Test]
        public void FindConflict_IgnoresBindingInNonOverlappingGroup()
        {
            var master = new TestInputMaster();
            using var service = new InputBindingService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);

            jump.ApplyBindingOverride(index, JumpGamepadPath);

            Assert.That(service.FindConflict(jump, index), Is.Null);
        }

        [Test]
        public void FindConflict_CompositePart_IsDetected()
        {
            var master = new TestInputMaster();
            using var service = new InputBindingService(master.Asset, new FakeStore());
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
            using var service = new InputBindingService(master.Asset, new FakeStore());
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
            using var service = new InputBindingService(asset, new FakeStore());

            var conflict = service.FindConflict(actionA, 0);

            Assert.That(conflict, Is.Not.Null);
            Assert.That(conflict!.Value.Action.name, Is.EqualTo("B"));
        }

        [Test]
        public void FindConflict_ActionFromAnotherAsset_ThrowsArgumentException()
        {
            var master = new TestInputMaster();
            var otherMaster = new TestInputMaster();
            using var service = new InputBindingService(master.Asset, new FakeStore());

            Assert.Throws<ArgumentException>(() => service.FindConflict(otherMaster.Player.Jump, 0));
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
            using var service = new InputBindingService(master.Asset, new FakeStore());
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
            using var service = new InputBindingService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;

            Assert.Throws<ArgumentOutOfRangeException>(() => service.RebindAsync(jump, jump.bindings.Count));
        }

        [Test]
        public void RebindAsync_ActionFromAnotherAsset_ThrowsArgumentException()
        {
            var master = new TestInputMaster();
            var otherMaster = new TestInputMaster();
            using var service = new InputBindingService(master.Asset, new FakeStore());

            Assert.Throws<ArgumentException>(() => service.RebindAsync(otherMaster.Player.Jump, 0));
        }

        [Test]
        public void RebindAsync_NullOptions_ThrowsArgumentNullException()
        {
            var master = new TestInputMaster();
            using var service = new InputBindingService(master.Asset, new FakeStore());

            Assert.Throws<ArgumentNullException>(() => service.RebindAsync(master.Player.Jump, 0, null!));
        }

        [Test]
        public void RebindAsync_PreCanceledToken_ThrowsOperationCanceledException()
        {
            var master = new TestInputMaster();
            using var service = new InputBindingService(master.Asset, new FakeStore());
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var task = service.RebindAsync(jump, index, cts.Token);

            var ex = Assert.Throws<OperationCanceledException>(() => task.GetAwaiter().GetResult());
            Assert.That(ex!.CancellationToken, Is.EqualTo(cts.Token));
        }

        [Test]
        public void RebindOptions_Defaults_HaveExpectedValues()
        {
            var options = RebindOptions.Default;

            Assert.That(options.CancelControlPath, Is.EqualTo("<Keyboard>/escape"));
            Assert.That(options.ExcludedControls, Is.SameAs(RebindOptions.DefaultExcludedControls));
            Assert.That(options.ExcludedControls, Is.EqualTo(new[] { "<Pointer>/position", "<Pointer>/delta", "<Mouse>/scroll" }));
            Assert.That(options.ConfigureOperation, Is.Null);
        }

        [Test]
        public void RebindResult_PatternMatching_ExtractsCaseData()
        {
            var master = new TestInputMaster();
            var conflict = new InputBindingConflict(master.Player.Interact, 0, InteractKeyboardPath);

            RebindResult completed = new RebindResult.Completed(UnusedKeyboardPath);
            RebindResult canceled = new RebindResult.Canceled();
            RebindResult conflicted = new RebindResult.Conflicted(conflict);
            RebindResult mismatch = new RebindResult.DeviceMismatch(JumpGamepadPath);

            Assert.That(completed is RebindResult.Completed(var completedPath) ? completedPath : null, Is.EqualTo(UnusedKeyboardPath));
            Assert.That(canceled is RebindResult.Canceled, Is.True);
            Assert.That(conflicted is RebindResult.Conflicted(var extractedConflict) ? extractedConflict : default, Is.EqualTo(conflict));
            Assert.That(mismatch is RebindResult.DeviceMismatch(var controlPath) ? controlPath : null, Is.EqualTo(JumpGamepadPath));
            Assert.That(new RebindResult.Canceled(), Is.EqualTo(canceled));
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
            using var setupService = new InputBindingService(master.Asset, store);
            var jump = master.Player.Jump;
            var index = FindBindingIndex(jump, JumpKeyboardPath);
            jump.ApplyBindingOverride(index, UnusedKeyboardPath);
            setupService.Save();

            var logger = new FakeLogger();
            var loadedMaster = new TestInputMaster();
            using var service = new InputBindingService(loadedMaster.Asset, store, logger);

            service.Load();

            Assert.That(logger.Messages, Has.Count.EqualTo(1));
        }

        private sealed class FakeStore : IInputBindingStore
        {
            public string? Json { get; private set; }

            public string? LoadOverridesJson() => Json;

            public void SaveOverridesJson(string overridesJson) => Json = overridesJson;

            public void Clear() => Json = null;
        }

        private sealed class FakeLogger : ILogger<InputBindingService>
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
