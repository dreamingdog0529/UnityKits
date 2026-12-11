using System;
using System.Collections;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace UnityKits.Input.Tests
{
    public sealed class InputBindingsMultiplayerRebindTests : InputTestFixture
    {
        private const string JumpGamepadPath = "<Gamepad>/buttonSouth";
        private const string StartButtonPath = "<Gamepad>/start";
        private static readonly TimeSpan RebindTimeout = TimeSpan.FromSeconds(10);

        [TearDown]
        public void SessionTearDown()
        {
            InputSession.ResetStaticState();
        }

        [UnityTest]
        public IEnumerator AssignedMode_IgnoresOtherPlayerSameTypeGamepadDuringRebind() =>
            RunAsync(async () =>
            {
                var pad0 = InputSystem.AddDevice<Gamepad>();
                var pad1 = InputSystem.AddDevice<Gamepad>();
                using var template = new TestInputMaster();
                using var session = InputSession.FromTemplate(template.Asset).Build();

                var p0 = session.Join(pad0);
                var p1 = session.Join(pad1);
                var p0Jump = p0.Input.Asset.FindActionMap("Player", throwIfNotFound: true)!.FindAction("Jump")!;
                var p1Jump = p1.Input.Asset.FindActionMap("Player", throwIfNotFound: true)!.FindAction("Jump")!;
                var p0Index = FindBindingIndex(p0Jump, JumpGamepadPath);
                var p1Index = FindBindingIndex(p1Jump, JumpGamepadPath);

                var task = p0
                    .Input.Bindings.Rebind(p0Jump, p0Index)
                    .CancelWith(StartButtonPath)
                    .StartAsync(CancellationToken.None);

                // P1 側の同種ゲームパッド入力およびキャンセルボタンは deviceId 単位で遮断されること
                Press(pad1.buttonNorth);
                Release(pad1.buttonNorth);
                Press(pad1.startButton);
                Release(pad1.startButton);
                Assert.That(p0.Input.Bindings.IsRebinding, Is.True);

                Press(pad0.buttonWest);
                var result = await task.WithTimeout(RebindTimeout);

                Assert.That(result, Is.EqualTo(new RebindResult.Completed("<Gamepad>/buttonWest")));
                Assert.That(p0Jump.bindings[p0Index].effectivePath, Is.EqualTo("<Gamepad>/buttonWest"));
                Assert.That(p1Jump.bindings[p1Index].effectivePath, Is.EqualTo(JumpGamepadPath));
            });

        [UnityTest]
        public IEnumerator AssignedMode_TwoPlayersCanRebindSimultaneouslyOnIdenticalGamepads() =>
            RunAsync(async () =>
            {
                var pad0 = InputSystem.AddDevice<Gamepad>();
                var pad1 = InputSystem.AddDevice<Gamepad>();
                using var template = new TestInputMaster();
                using var session = InputSession.FromTemplate(template.Asset).Build();

                var p0 = session.Join(pad0);
                var p1 = session.Join(pad1);
                var p0Jump = p0.Input.Asset.FindActionMap("Player", throwIfNotFound: true)!.FindAction("Jump")!;
                var p1Jump = p1.Input.Asset.FindActionMap("Player", throwIfNotFound: true)!.FindAction("Jump")!;
                var p0Index = FindBindingIndex(p0Jump, JumpGamepadPath);
                var p1Index = FindBindingIndex(p1Jump, JumpGamepadPath);

                var p0Task = p0.Input.Bindings.RebindAsync(p0Jump, p0Index, CancellationToken.None);
                var p1Task = p1.Input.Bindings.RebindAsync(p1Jump, p1Index, CancellationToken.None);

                Assert.That(p0.Input.Bindings.IsRebinding, Is.True);
                Assert.That(p1.Input.Bindings.IsRebinding, Is.True);

                // P1 が先に確定しても P0 は待機を継続する
                Press(pad1.buttonEast);
                var p1Result = await p1Task.WithTimeout(RebindTimeout);
                Assert.That(p1Result, Is.EqualTo(new RebindResult.Completed("<Gamepad>/buttonEast")));
                Assert.That(p0.Input.Bindings.IsRebinding, Is.True);

                Press(pad0.buttonNorth);
                var p0Result = await p0Task.WithTimeout(RebindTimeout);
                Assert.That(p0Result, Is.EqualTo(new RebindResult.Completed("<Gamepad>/buttonNorth")));

                Assert.That(p0Jump.bindings[p0Index].effectivePath, Is.EqualTo("<Gamepad>/buttonNorth"));
                Assert.That(p1Jump.bindings[p1Index].effectivePath, Is.EqualTo("<Gamepad>/buttonEast"));
            });

        [UnityTest]
        public IEnumerator AssignedMode_CancelControlFromOwnDeviceCancelsWhileOtherPlayerIsIgnored() =>
            RunAsync(async () =>
            {
                var pad0 = InputSystem.AddDevice<Gamepad>();
                var pad1 = InputSystem.AddDevice<Gamepad>();
                using var template = new TestInputMaster();
                using var session = InputSession.FromTemplate(template.Asset).Build();

                var p0 = session.Join(pad0);
                _ = session.Join(pad1);
                var p0Jump = p0.Input.Asset.FindActionMap("Player", throwIfNotFound: true)!.FindAction("Jump")!;
                var p0Index = FindBindingIndex(p0Jump, JumpGamepadPath);

                var task = p0
                    .Input.Bindings.Rebind(p0Jump, p0Index)
                    .CancelWith(StartButtonPath)
                    .StartAsync(CancellationToken.None);

                Press(pad1.startButton);
                Release(pad1.startButton);
                Assert.That(p0.Input.Bindings.IsRebinding, Is.True);

                Press(pad0.startButton);
                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Canceled>());
                Assert.That(p0.Input.Bindings.IsRebinding, Is.False);
                Assert.That(p0Jump.bindings[p0Index].effectivePath, Is.EqualTo(JumpGamepadPath));
            });

        [UnityTest]
        public IEnumerator AssignedMode_DeviceLostDuringRebind_CancelsAndReleasesSuppressAndRebinding() =>
            RunAsync(async () =>
            {
                var pad0 = InputSystem.AddDevice<Gamepad>();
                using var template = new TestInputMaster();
                using var session = InputSession
                    .FromTemplate(template.Asset)
                    .ConfigurePlayer((builder, _) => builder.WithInitialMap("Player"))
                    .Build();

                var p0 = session.Join(pad0);
                var p0Jump = p0.Input.Asset.FindActionMap("Player", throwIfNotFound: true)!.FindAction("Jump")!;
                var p0Index = FindBindingIndex(p0Jump, JumpGamepadPath);

                var task = p0.Input.Bindings.RebindAsync(p0Jump, p0Index, CancellationToken.None);
                Assert.That(p0.Input.Bindings.IsRebinding, Is.True);
                Assert.That(p0.Input.IsSuppressed, Is.True);

                InputSystem.RemoveDevice(pad0);

                // DeviceLost 時に Suppress が即時解除され、デッドロックしないこと
                Assert.That(p0.Input.IsSuppressed, Is.False);

                var result = await task.WithTimeout(RebindTimeout);
                Assert.That(result, Is.InstanceOf<RebindResult.Canceled>());
                Assert.That(p0.Input.Bindings.IsRebinding, Is.False);
                Assert.That(p0.Input.IsSuppressed, Is.False);
                Assert.That(p0Jump.bindings[p0Index].effectivePath, Is.EqualTo(JumpGamepadPath));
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
    }
}
