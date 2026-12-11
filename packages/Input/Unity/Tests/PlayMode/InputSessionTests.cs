using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Users;
using UnityKits.Input.OnScreenControls;

namespace UnityKits.Input.Tests
{
    public sealed class InputSessionTests : InputTestFixture
    {
        private const int SixPlayers = 6;
        private const int LeaveSlotTwo = 2;
        private const int LeaveSlotFour = 4;
        private const float ScaleStep = 0.1f;

        [TearDown]
        public void SessionTearDown()
        {
            InputSession.ResetStaticState();
            OnScreenDevicePool.ResetStaticState();
        }

        [Test]
        public void JoinAndLeave_PreservesOtherPlayerIndicesAndReusesLowestFreeSlot()
        {
            var pad0 = InputSystem.AddDevice<Gamepad>();
            var pad1 = InputSystem.AddDevice<Gamepad>();
            var pad2 = InputSystem.AddDevice<Gamepad>();
            var pad3 = InputSystem.AddDevice<Gamepad>();

            using var template = new TestInputMaster();
            using var session = InputSession.FromTemplate(template.Asset).Build();

            var joinedIndices = new List<int>();
            var leftIndices = new List<int>();
            session.PlayerJoined += p => joinedIndices.Add(p.PlayerIndex);
            session.PlayerLeft += p => leftIndices.Add(p.PlayerIndex);

            var p0 = session.Join(pad0);
            var p1 = session.Join(pad1);
            var p2 = session.Join(pad2);

            Assert.That(p0.PlayerIndex, Is.EqualTo(0));
            Assert.That(p1.PlayerIndex, Is.EqualTo(1));
            Assert.That(p2.PlayerIndex, Is.EqualTo(2));
            Assert.That(session.PlayerCount, Is.EqualTo(3));

            session.Leave(p1);
            Assert.That(p1.IsActive, Is.False);
            Assert.That(p2.PlayerIndex, Is.EqualTo(2));
            Assert.That(session.GetPlayer(1), Is.Null);
            Assert.That(session.GetPlayer(2), Is.SameAs(p2));
            Assert.That(leftIndices, Is.EqualTo(new[] { 1 }));

            var pNew = session.Join(pad3);
            Assert.That(pNew.PlayerIndex, Is.EqualTo(1));
            Assert.That(session.GetPlayer(1), Is.SameAs(pNew));
            Assert.That(joinedIndices, Is.EqualTo(new[] { 0, 1, 2, 1 }));
        }

        [Test]
        public void KeyboardMousePolicy_SinglePlayerPair_AutoPairsCompanionAndBlocksOtherPlayers()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();

            using var template = new TestInputMaster();
            using var session = InputSession
                .FromTemplate(template.Asset)
                .WithKeyboardMousePolicy(KeyboardMousePolicy.SinglePlayerPair)
                .Build();

            var p0 = session.Join(keyboard);
            Assert.That(p0.Input.Devices.AssignedDevices, Contains.Item(keyboard));
            Assert.That(p0.Input.Devices.AssignedDevices, Contains.Item(mouse));
            Assert.That(session.FindPlayerByDevice(mouse), Is.SameAs(p0));

            Assert.That(session.TryJoin(mouse, out var rejectedMousePlayer), Is.False);
            Assert.That(rejectedMousePlayer, Is.Null);
            Assert.That(session.TryJoin(keyboard, out var rejectedKeyboardPlayer), Is.False);
            Assert.That(rejectedKeyboardPlayer, Is.Null);
        }

        [Test]
        public void KeyboardMousePolicy_SinglePlayerPair_LateConnectedMousePairsWithKeyboardOwnerFirst()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var pad1 = InputSystem.AddDevice<Gamepad>();

            using var template = new TestInputMaster();
            using var session = InputSession
                .FromTemplate(template.Asset)
                .WithKeyboardMousePolicy(KeyboardMousePolicy.SinglePlayerPair)
                .WithReconnectPolicy(DeviceReconnectPolicy.ClaimNextUnpairedForLostPlayer)
                .Build();

            var p0 = session.Join(keyboard);
            var p1 = session.Join(pad1);
            InputSystem.RemoveDevice(pad1);
            Assert.That(p1.IsDeviceLost, Is.True);

            var lateMouse = InputSystem.AddDevice<Mouse>();
            Assert.That(session.FindPlayerByDevice(lateMouse), Is.SameAs(p0));
            Assert.That(p0.Input.Devices.AssignedDevices, Contains.Item(lateMouse));
            Assert.That(p1.IsDeviceLost, Is.True);
        }

        [Test]
        public void KeyboardMousePolicy_Disallowed_RejectsKeyboardAndMouse()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();

            using var template = new TestInputMaster();
            using var session = InputSession
                .FromTemplate(template.Asset)
                .WithKeyboardMousePolicy(KeyboardMousePolicy.Disallowed)
                .Build();

            Assert.That(session.TryJoin(keyboard, out _), Is.False);
            Assert.That(session.TryJoin(mouse, out _), Is.False);
            Assert.Throws<InvalidOperationException>(() => session.Join(keyboard));
        }

        [Test]
        public void KeyboardMousePolicy_SharedKeyboard_AllowsMultipleKeyboardPlayersButKeepsGamepadsExclusive()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var gamepad = InputSystem.AddDevice<Gamepad>();

            using var template = new TestInputMaster();
            using var session = InputSession
                .FromTemplate(template.Asset)
                .WithKeyboardMousePolicy(KeyboardMousePolicy.SharedKeyboard)
                .Build();

            var p0 = session.Join(keyboard);
            var p1 = session.Join(keyboard);
            var p2 = session.Join(gamepad);

            Assert.That(p0.PlayerIndex, Is.EqualTo(0));
            Assert.That(p1.PlayerIndex, Is.EqualTo(1));
            Assert.That(p2.PlayerIndex, Is.EqualTo(2));
            Assert.That(session.TryJoin(gamepad, out _), Is.False);
        }

        [Test]
        public void ReconnectPolicy_ClaimNextUnpairedForLostPlayer_ClaimsUnpairedGamepadForLowestLostPlayer()
        {
            var pad0 = InputSystem.AddDevice<Gamepad>();
            var pad1 = InputSystem.AddDevice<Gamepad>();

            using var template = new TestInputMaster();
            using var session = InputSession
                .FromTemplate(template.Asset)
                .WithReconnectPolicy(DeviceReconnectPolicy.ClaimNextUnpairedForLostPlayer)
                .ConfigurePlayer((builder, _) => builder.WithInitialMap("Player"))
                .Build();

            var lostPlayers = new List<int>();
            session.PlayerDeviceLost += (p, _) => lostPlayers.Add(p.PlayerIndex);

            var p0 = session.Join(pad0);
            var p1 = session.Join(pad1);

            InputSystem.RemoveDevice(pad1);
            InputSystem.RemoveDevice(pad0);

            Assert.That(p0.IsDeviceLost, Is.True);
            Assert.That(p1.IsDeviceLost, Is.True);
            Assert.That(p0.Input.Asset.devices.HasValue, Is.True);
            Assert.That(p0.Input.Asset.devices!.Value.Count, Is.EqualTo(0));
            Assert.That(lostPlayers, Is.EqualTo(new[] { 1, 0 }));

            var replacementPad = InputSystem.AddDevice<Gamepad>();
            Press(replacementPad.buttonSouth);

            Assert.That(p0.IsDeviceLost, Is.False);
            Assert.That(p1.IsDeviceLost, Is.True);
            Assert.That(session.FindPlayerByDevice(replacementPad), Is.SameAs(p0));

            Release(replacementPad.buttonSouth);
            var p0Jump = p0.Input.GetButton("Player", "Jump");
            Press(replacementPad.buttonSouth);
            Assert.That(p0Jump.IsPressed, Is.True);
        }

        [Test]
        public void ReconnectPolicy_SameDeviceOnly_WaitsForExplicitReassign()
        {
            var pad0 = InputSystem.AddDevice<Gamepad>();

            using var template = new TestInputMaster();
            using var session = InputSession
                .FromTemplate(template.Asset)
                .WithReconnectPolicy(DeviceReconnectPolicy.SameDeviceOnly)
                .Build();

            var p0 = session.Join(pad0);
            InputSystem.RemoveDevice(pad0);
            Assert.That(p0.IsDeviceLost, Is.True);

            var otherPad = InputSystem.AddDevice<Gamepad>();
            Press(otherPad.buttonSouth);
            Assert.That(p0.IsDeviceLost, Is.True);
            Assert.That(session.FindPlayerByDevice(otherPad), Is.Null);

            session.ReassignDevice(p0, otherPad);
            Assert.That(p0.IsDeviceLost, Is.False);
            Assert.That(session.FindPlayerByDevice(otherPad), Is.SameAs(p0));
        }

        [Test]
        public void ReassignDevice_TransferFromOtherPlayer_EnforcesOwnershipRule()
        {
            var pad0 = InputSystem.AddDevice<Gamepad>();
            var pad1 = InputSystem.AddDevice<Gamepad>();

            using var template = new TestInputMaster();
            using var session = InputSession.FromTemplate(template.Asset).Build();

            var p0 = session.Join(pad0);
            var p1 = session.Join(pad1);

            Assert.Throws<InvalidOperationException>(() =>
                session.ReassignDevice(p0, pad1, transferFromOtherPlayer: false)
            );

            session.ReassignDevice(p0, pad1, transferFromOtherPlayer: true);
            Assert.That(session.FindPlayerByDevice(pad1), Is.SameAs(p0));
            Assert.That(p1.Input.Devices.AssignedDevices, Is.Empty);
            Assert.That(p1.Input.Asset.devices.HasValue, Is.True);
            Assert.That(p1.Input.Asset.devices!.Value.Count, Is.EqualTo(0));
        }

        [Test]
        public void SuppressAll_SuppressesExistingAndNewlyJoinedPlayersAndRestoresOnDispose()
        {
            var pad0 = InputSystem.AddDevice<Gamepad>();
            var pad1 = InputSystem.AddDevice<Gamepad>();

            using var template = new TestInputMaster();
            using var session = InputSession
                .FromTemplate(template.Asset)
                .ConfigurePlayer((builder, _) => builder.WithInitialMap("Player"))
                .Build();

            var p0 = session.Join(pad0);
            Assert.That(p0.Input.IsSuppressed, Is.False);

            var suppressScope = session.SuppressAll();
            Assert.That(p0.Input.IsSuppressed, Is.True);

            var p1 = session.Join(pad1);
            Assert.That(p1.Input.IsSuppressed, Is.True);

            suppressScope.Dispose();
            Assert.That(p0.Input.IsSuppressed, Is.False);
            Assert.That(p1.Input.IsSuppressed, Is.False);
        }

        [Test]
        public void EnableJoining_JoinsOnButtonPressAndRestoresOnlyPackageListenCount()
        {
            var pad = InputSystem.AddDevice<Gamepad>();
            using var template = new TestInputMaster();
            using var session = InputSession.FromTemplate(template.Asset).Build();

            ++InputUser.listenForUnpairedDeviceActivity;
            var baselineCount = InputUser.listenForUnpairedDeviceActivity;
            try
            {
                using (session.EnableJoining())
                {
                    Assert.That(session.IsJoiningEnabled, Is.True);
                    Assert.That(InputUser.listenForUnpairedDeviceActivity, Is.EqualTo(baselineCount + 1));

                    Press(pad.buttonSouth);
                    Assert.That(session.PlayerCount, Is.EqualTo(1));
                    Assert.That(session.FindPlayerByDevice(pad), Is.Not.Null);
                }

                Assert.That(session.IsJoiningEnabled, Is.False);
                Assert.That(InputUser.listenForUnpairedDeviceActivity, Is.EqualTo(baselineCount));
            }
            finally
            {
                --InputUser.listenForUnpairedDeviceActivity;
            }
        }

        [Test]
        public void SixPlayerLocalMultiplayer_SupportsBeyondFourPlayersWithIndependentStoresAndExclusivity()
        {
            using var template = new TestInputMaster();
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                InputSession.FromTemplate(template.Asset).WithMaxPlayers(0)
            );

            var bindingStores = new Dictionary<int, MemoryBindingStore>();
            var adjustmentStores = new Dictionary<int, MemoryAdjustmentStore>();

            using var session = InputSession
                .FromTemplate(template.Asset)
                .WithMaxPlayers(SixPlayers)
                .WithBindingStoreFactory(index =>
                {
                    var store = new MemoryBindingStore();
                    bindingStores[index] = store;
                    return store;
                })
                .WithAdjustmentStoreFactory(index =>
                {
                    var store = new MemoryAdjustmentStore();
                    adjustmentStores[index] = store;
                    return store;
                })
                .ConfigurePlayer((builder, _) => builder.WithInitialMap("Player"))
                .Build();

            Assert.That(session.MaxPlayers, Is.EqualTo(SixPlayers));

            var pads = new Gamepad[SixPlayers];
            var players = new InputPlayer[SixPlayers];
            for (var i = 0; i < SixPlayers; i++)
            {
                pads[i] = InputSystem.AddDevice<Gamepad>();
                players[i] = session.Join(pads[i]);
                Assert.That(players[i].PlayerIndex, Is.EqualTo(i));
            }

            Assert.That(session.PlayerCount, Is.EqualTo(SixPlayers));
            Assert.That(bindingStores, Has.Count.EqualTo(SixPlayers));
            Assert.That(adjustmentStores, Has.Count.EqualTo(SixPlayers));

            var seventhPad = InputSystem.AddDevice<Gamepad>();
            Assert.That(session.TryJoin(seventhPad, out _), Is.False);
            Assert.That(session.TryJoin(pads[0], out _), Is.False);

            var jumpButtons = new InputButton[SixPlayers];
            for (var i = 0; i < SixPlayers; i++)
            {
                jumpButtons[i] = players[i].Input.GetButton("Player", "Jump");
                players[i].Input.Adjustments.VibrationScale = ScaleStep * (i + 1);
            }

            players[0]
                .Input.GetMap("Player")
                .FindAction("Jump", throwIfNotFound: true)!
                .ApplyBindingOverride(1, "<Gamepad>/buttonEast");
            players[0].Input.Bindings.Save();

            Assert.That(bindingStores[0].Content, Is.Not.Null.And.Not.Empty);
            Assert.That(bindingStores[5].Content, Is.Null);
            Assert.That(players[0].Input.Adjustments.VibrationScale, Is.EqualTo(ScaleStep).Within(1e-4f));
            Assert.That(players[5].Input.Adjustments.VibrationScale, Is.EqualTo(ScaleStep * SixPlayers).Within(1e-4f));

            Press(pads[5].buttonSouth);
            Assert.That(jumpButtons[5].IsPressed, Is.True);
            for (var i = 0; i < SixPlayers - 1; i++)
            {
                Assert.That(jumpButtons[i].IsPressed, Is.False);
            }
            Release(pads[5].buttonSouth);

            session.Leave(LeaveSlotTwo);
            session.Leave(LeaveSlotFour);
            Assert.That(session.PlayerCount, Is.EqualTo(SixPlayers - 2));
            Assert.That(players[5].PlayerIndex, Is.EqualTo(5));
            Assert.That(session.GetPlayer(5), Is.SameAs(players[5]));

            var rejoined = session.Join(seventhPad);
            Assert.That(rejoined.PlayerIndex, Is.EqualTo(LeaveSlotTwo));
        }

        private sealed class MemoryBindingStore : IInputBindingStore
        {
            public string? Content { get; set; }

            public string? LoadOverridesJson() => Content;

            public void SaveOverridesJson(string overridesJson) => Content = overridesJson;

            public void Clear() => Content = null;
        }

        private sealed class MemoryAdjustmentStore : IInputAdjustmentStore
        {
            public InputAdjustmentSnapshot? Snapshot { get; set; }

            public InputAdjustmentSnapshot? Load() => Snapshot;

            public void Save(InputAdjustmentSnapshot snapshot) => Snapshot = snapshot;

            public void Clear() => Snapshot = null;
        }
    }
}
