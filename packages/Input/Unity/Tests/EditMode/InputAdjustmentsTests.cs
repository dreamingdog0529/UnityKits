using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    public sealed class InputAdjustmentsTests
    {
        private const string TestStoreKey = "UnityKits.Input.Tests.PlayerPrefsInputAdjustmentStore";
        private const float Tolerance = 1e-4f;

        [SetUp]
        public void SetUp()
        {
            PlayerPrefs.DeleteKey(TestStoreKey);
            PlayerPrefs.Save();
        }

        [TearDown]
        public void TearDown()
        {
            PlayerPrefs.DeleteKey(TestStoreKey);
            PlayerPrefs.Save();
        }

        [Test]
        public void Defaults_MatchExpectedValuesAndNotDirty()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var adjustments = service.Adjustments;

            Assert.That(adjustments.LookStick, Is.EqualTo(StickSettings.LookDefault));
            Assert.That(adjustments.MoveStick, Is.EqualTo(StickSettings.MoveDefault));
            Assert.That(adjustments.MouseLook, Is.EqualTo(PointerSettings.Default));
            Assert.That(adjustments.LeftTrigger, Is.EqualTo(TriggerSettings.Default));
            Assert.That(adjustments.RightTrigger, Is.EqualTo(TriggerSettings.Default));
            Assert.That(adjustments.GlobalAdsMultiplier, Is.EqualTo(AimContextSettings.DefaultSensitivityMultiplier));
            Assert.That(adjustments.UsePerContextAimMultipliers, Is.False);
            Assert.That(adjustments.ActiveAimContext, Is.Null);
            Assert.That(adjustments.VibrationEnabled, Is.True);
            Assert.That(adjustments.VibrationScale, Is.EqualTo(1.0f));
            Assert.That(adjustments.HasUnsavedChanges, Is.False);
        }

        [Test]
        public void PropertySetters_ValidateClampAndFireChangedOnlyOnDifference()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var adjustments = service.Adjustments;
            var changedCount = 0;
            adjustments.Changed += () => changedCount++;

            adjustments.GlobalAdsMultiplier = 100f;
            Assert.That(adjustments.GlobalAdsMultiplier, Is.EqualTo(InputAdjustmentMath.MaxAimMultiplier));
            Assert.That(adjustments.HasUnsavedChanges, Is.True);
            Assert.That(changedCount, Is.EqualTo(1));

            adjustments.GlobalAdsMultiplier = InputAdjustmentMath.MaxAimMultiplier;
            Assert.That(changedCount, Is.EqualTo(1));

            adjustments.VibrationScale = -5f;
            Assert.That(adjustments.VibrationScale, Is.EqualTo(InputAdjustmentMath.MinVibrationScale));
            Assert.That(changedCount, Is.EqualTo(2));

            adjustments.LookStick = adjustments.LookStick with { InnerDeadzone = -1f, OuterDeadzone = 2f };
            Assert.That(adjustments.LookStick.InnerDeadzone, Is.EqualTo(InputAdjustmentMath.MinInnerDeadzone));
            Assert.That(adjustments.LookStick.OuterDeadzone, Is.EqualTo(InputAdjustmentMath.MaxOuterDeadzone));
            Assert.That(changedCount, Is.EqualTo(3));

            Assert.Throws<ArgumentOutOfRangeException>(() => adjustments.GlobalAdsMultiplier = float.NaN);
            Assert.Throws<ArgumentOutOfRangeException>(() => adjustments.VibrationScale = float.PositiveInfinity);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                adjustments.LookStick = adjustments.LookStick with { SensitivityX = float.NaN }
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                adjustments.MouseLook = adjustments.MouseLook with { SensitivityY = float.NegativeInfinity }
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                adjustments.LeftTrigger = adjustments.LeftTrigger with { PressThreshold = float.NaN }
            );
        }

        [Test]
        public void AimContextStack_SupportsLifoOutOfOrderDisposeAndBaseFallback()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var adjustments = service.Adjustments;
            var changedCount = 0;
            adjustments.Changed += () => changedCount++;

            adjustments.SetActiveAimContext("Hip");
            Assert.That(adjustments.ActiveAimContext, Is.EqualTo("Hip"));
            Assert.That(adjustments.HasUnsavedChanges, Is.False);
            Assert.That(changedCount, Is.EqualTo(1));

            var adsScope = adjustments.PushAimContext("ADS");
            Assert.That(adjustments.ActiveAimContext, Is.EqualTo("ADS"));
            Assert.That(changedCount, Is.EqualTo(2));

            var scope4x = adjustments.PushAimContext("Scope4x");
            Assert.That(adjustments.ActiveAimContext, Is.EqualTo("Scope4x"));
            Assert.That(changedCount, Is.EqualTo(3));

            adsScope.Dispose();
            Assert.That(adjustments.ActiveAimContext, Is.EqualTo("Scope4x"));
            Assert.That(changedCount, Is.EqualTo(3));

            scope4x.Dispose();
            Assert.That(adjustments.ActiveAimContext, Is.EqualTo("Hip"));
            Assert.That(changedCount, Is.EqualTo(4));

            scope4x.Dispose();
            adsScope.Dispose();
            Assert.That(changedCount, Is.EqualTo(4));

            adjustments.SetActiveAimContext(null);
            Assert.That(adjustments.ActiveAimContext, Is.Null);
            Assert.That(changedCount, Is.EqualTo(5));
        }

        [Test]
        public void AimContextCrud_ThrowsKeyNotFoundWhenMissingAndTracksDirtyState()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var adjustments = service.Adjustments;

            Assert.Throws<KeyNotFoundException>(() => adjustments.GetAimContext("ADS"));
            Assert.That(adjustments.TryGetAimContext("ADS", out _), Is.False);

            var expected = new AimContextSettings(0.6f, 2.4f);
            adjustments.SetAimContext("ADS", expected);

            Assert.That(adjustments.GetAimContext("ADS"), Is.EqualTo(expected));
            Assert.That(adjustments.TryGetAimContext("ADS", out var found), Is.True);
            Assert.That(found, Is.EqualTo(expected));
            Assert.That(adjustments.HasUnsavedChanges, Is.True);

            Assert.That(adjustments.RemoveAimContext("ADS"), Is.True);
            Assert.That(adjustments.RemoveAimContext("ADS"), Is.False);

            adjustments.SetAimContext("Scope2x", new AimContextSettings(0.4f));
            adjustments.ClearAimContexts();
            Assert.That(adjustments.TryGetAimContext("Scope2x", out _), Is.False);
        }

        [Test]
        public void ConflictingRoleOnGetButtonOrGetValue_ThrowsInvalidOperationException()
        {
            var asset = TestInputMaster.CreateExtendedAsset();
            try
            {
                using var service = new InputService(asset);

                _ = service.GetValue<Vector2>("Player", "Look", InputAdjustmentRole.Look);
                Assert.Throws<InvalidOperationException>(() =>
                    service.GetValue<Vector2>("Player", "Look", InputAdjustmentRole.Move)
                );

                _ = service.GetButton("Player", "LeftTrigger", InputAdjustmentRole.LeftTrigger);
                Assert.Throws<InvalidOperationException>(() =>
                    service.GetButton("Player", "LeftTrigger", InputAdjustmentRole.RightTrigger)
                );
                Assert.DoesNotThrow(() => service.GetButton("Player", "LeftTrigger", InputAdjustmentRole.LeftTrigger));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void ExportAndApplySnapshot_RoundTripsAllFieldsAndResetDefaultsBehavesAsExpected()
        {
            using var master = new TestInputMaster();
            var store = new InMemoryAdjustmentStore();
            using var service = InputService.FromAsset(master.Asset).WithAdjustmentStore(store).Build();
            var adjustments = service.Adjustments;

            adjustments.LookStick = new StickSettings(
                0.12f,
                0.92f,
                DeadzoneShape.Axial,
                2.5f,
                3.0f,
                2.0f,
                true,
                true,
                new OuterBoostSettings(1.5f, 1.0f, 0.2f, 0.4f)
            );
            adjustments.MoveStick = new StickSettings(0.15f, 0.95f, DeadzoneShape.Radial, 1.2f, 1.1f, 1.2f);
            adjustments.MouseLook = new PointerSettings(2.2f, 1.8f, false, true);
            adjustments.LeftTrigger = new TriggerSettings(0.08f, 0.95f, 1.5f, 1.2f, false, 0.3f);
            adjustments.RightTrigger = new TriggerSettings(0.04f, 0.9f, 1.0f, 1.0f, true, 0.4f);
            adjustments.GlobalAdsMultiplier = 0.65f;
            adjustments.UsePerContextAimMultipliers = true;
            adjustments.SetAimContext("ADS", new AimContextSettings(0.55f, 2.0f));
            adjustments.SetAimContext("Scope", new AimContextSettings(0.3f, null));
            adjustments.SetButtonMode("Player", "Jump", ButtonActivationMode.Toggle);
            adjustments.VibrationEnabled = false;
            adjustments.VibrationScale = 0.4f;

            var snapshot = adjustments.ExportSnapshot();
            adjustments.Save();
            Assert.That(adjustments.HasUnsavedChanges, Is.False);
            Assert.That(store.SavedSnapshot, Is.Not.Null);

            adjustments.ResetDefaults(clearStore: false);
            Assert.That(adjustments.LookStick, Is.EqualTo(StickSettings.LookDefault));
            Assert.That(adjustments.TryGetAimContext("ADS", out _), Is.False);
            Assert.That(adjustments.GetButtonMode("Player", "Jump"), Is.EqualTo(ButtonActivationMode.Hold));
            Assert.That(adjustments.HasUnsavedChanges, Is.True);
            Assert.That(store.SavedSnapshot, Is.Not.Null);

            adjustments.Load();
            Assert.That(adjustments.LookStick, Is.EqualTo(snapshot.LookStick));
            Assert.That(adjustments.MoveStick, Is.EqualTo(snapshot.MoveStick));
            Assert.That(adjustments.MouseLook, Is.EqualTo(snapshot.MouseLook));
            Assert.That(adjustments.LeftTrigger, Is.EqualTo(snapshot.LeftTrigger));
            Assert.That(adjustments.RightTrigger, Is.EqualTo(snapshot.RightTrigger));
            Assert.That(adjustments.GlobalAdsMultiplier, Is.EqualTo(snapshot.GlobalAdsMultiplier).Within(Tolerance));
            Assert.That(adjustments.UsePerContextAimMultipliers, Is.True);
            Assert.That(adjustments.GetAimContext("ADS"), Is.EqualTo(new AimContextSettings(0.55f, 2.0f)));
            Assert.That(adjustments.GetAimContext("Scope"), Is.EqualTo(new AimContextSettings(0.3f, null)));
            Assert.That(adjustments.GetButtonMode("Player", "Jump"), Is.EqualTo(ButtonActivationMode.Toggle));
            Assert.That(adjustments.VibrationEnabled, Is.False);
            Assert.That(adjustments.VibrationScale, Is.EqualTo(0.4f).Within(Tolerance));
            Assert.That(adjustments.HasUnsavedChanges, Is.False);

            adjustments.ResetDefaults(clearStore: true);
            Assert.That(adjustments.HasUnsavedChanges, Is.False);
            Assert.That(store.SavedSnapshot, Is.Null);
        }

        [Test]
        public void PlayerPrefsInputAdjustmentStore_RoundTripsSnapshotAndHandlesClearAndCorruption()
        {
            var store = new PlayerPrefsInputAdjustmentStore(TestStoreKey);
            Assert.That(store.Load(), Is.Null);

            var snapshot = new InputAdjustmentSnapshot
            {
                LookStick = new StickSettings(
                    0.12f,
                    0.94f,
                    DeadzoneShape.Axial,
                    2.2f,
                    2.5f,
                    1.75f,
                    true,
                    false,
                    new OuterBoostSettings(1.25f, 0.75f, 0.15f, 0.35f)
                ),
                MoveStick = new StickSettings(0.11f, 0.96f, DeadzoneShape.Radial, 1.3f, 1.1f, 1.2f),
                MouseLook = new PointerSettings(1.6f, 1.4f, false, true),
                LeftTrigger = new TriggerSettings(0.06f, 0.92f, 1.4f, 1.2f, false, 0.25f),
                RightTrigger = new TriggerSettings(0.09f, 0.99f, 1.8f, 0.9f, true, 0.35f),
                GlobalAdsMultiplier = 0.7f,
                UsePerContextAimMultipliers = true,
                AimContexts = new Dictionary<string, AimContextSettings>
                {
                    ["ADS"] = new(0.55f, 2.1f),
                    ["Scope"] = new(0.25f, null),
                },
                ButtonModes = new Dictionary<string, ButtonActivationMode>
                {
                    ["Player/Jump"] = ButtonActivationMode.Toggle,
                },
                VibrationEnabled = false,
                VibrationScale = 0.35f,
            };

            store.Save(snapshot);
            var loaded = new PlayerPrefsInputAdjustmentStore(TestStoreKey).Load();

            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.LookStick, Is.EqualTo(snapshot.LookStick));
            Assert.That(loaded.MoveStick, Is.EqualTo(snapshot.MoveStick));
            Assert.That(loaded.MouseLook, Is.EqualTo(snapshot.MouseLook));
            Assert.That(loaded.LeftTrigger, Is.EqualTo(snapshot.LeftTrigger));
            Assert.That(loaded.RightTrigger, Is.EqualTo(snapshot.RightTrigger));
            Assert.That(loaded.GlobalAdsMultiplier, Is.EqualTo(snapshot.GlobalAdsMultiplier).Within(Tolerance));
            Assert.That(loaded.UsePerContextAimMultipliers, Is.EqualTo(snapshot.UsePerContextAimMultipliers));
            Assert.That(loaded.AimContexts["ADS"], Is.EqualTo(new AimContextSettings(0.55f, 2.1f)));
            Assert.That(loaded.AimContexts["Scope"], Is.EqualTo(new AimContextSettings(0.25f, null)));
            Assert.That(loaded.ButtonModes["Player/Jump"], Is.EqualTo(ButtonActivationMode.Toggle));
            Assert.That(loaded.VibrationEnabled, Is.False);
            Assert.That(loaded.VibrationScale, Is.EqualTo(0.35f).Within(Tolerance));

            PlayerPrefs.SetString(TestStoreKey, "{invalid json");
            Assert.That(store.Load(), Is.Null);

            store.Clear();
            Assert.That(PlayerPrefs.HasKey(TestStoreKey), Is.False);
            Assert.Throws<ArgumentException>(() => new PlayerPrefsInputAdjustmentStore(" "));
            Assert.Throws<ArgumentNullException>(() => store.Save(null!));
        }

        [Test]
        public void GlobalDeadzoneConflict_LogsWarningWhenDefaultDeadzoneIsNarrower()
        {
            var settings = InputSystem.settings;
            if (settings == null)
                Assert.Ignore("InputSystem.settings が利用できません。");

            var originalMin = settings.defaultDeadzoneMin;
            var originalMax = settings.defaultDeadzoneMax;
            try
            {
                settings.defaultDeadzoneMin = 0.25f;
                settings.defaultDeadzoneMax = 0.90f;

                var logger = new RecordingLogger();
                using var master = new TestInputMaster();
                using var service = InputService.FromAsset(master.Asset).WithLogger(logger).Build();
                service.Adjustments.SetRole(master.Player.Move, InputAdjustmentRole.Move);

                Assert.That(logger.WarningCount, Is.EqualTo(1));
            }
            finally
            {
                settings.defaultDeadzoneMin = originalMin;
                settings.defaultDeadzoneMax = originalMax;
            }
        }

        private sealed class InMemoryAdjustmentStore : IInputAdjustmentStore
        {
            public InputAdjustmentSnapshot? SavedSnapshot { get; private set; }

            public InputAdjustmentSnapshot? Load() => SavedSnapshot;

            public void Save(InputAdjustmentSnapshot snapshot) => SavedSnapshot = snapshot;

            public void Clear() => SavedSnapshot = null;
        }

        private sealed class RecordingLogger : ILogger<InputService>
        {
            public int WarningCount { get; private set; }

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NoOpDisposable.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                if (logLevel == LogLevel.Warning)
                    WarningCount++;
            }
        }
    }
}
