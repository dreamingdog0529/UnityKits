using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Input
{
    public sealed class PlayerPrefsInputAdjustmentStore : IInputAdjustmentStore
    {
        public const string DefaultKey = "UnityKits.Input.Adjustments";

        private readonly string _key;

        public PlayerPrefsInputAdjustmentStore()
            : this(DefaultKey) { }

        public PlayerPrefsInputAdjustmentStore(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("キーが空または空白のみです。", nameof(key));

            _key = key;
        }

        public InputAdjustmentSnapshot? Load()
        {
            if (!PlayerPrefs.HasKey(_key))
                return null;

            var json = PlayerPrefs.GetString(_key);
            if (string.IsNullOrWhiteSpace(json))
                return null;

            try
            {
                var dto = JsonUtility.FromJson<SnapshotDto>(json);
                return dto?.ToSnapshot();
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        public void Save(InputAdjustmentSnapshot snapshot)
        {
            if (snapshot is null)
                throw new ArgumentNullException(nameof(snapshot));

            var dto = SnapshotDto.FromSnapshot(snapshot);
            var json = JsonUtility.ToJson(dto);
            PlayerPrefs.SetString(_key, json);
            PlayerPrefs.Save();
        }

        public void Clear()
        {
            PlayerPrefs.DeleteKey(_key);
            PlayerPrefs.Save();
        }

        [Serializable]
        private sealed class SnapshotDto
        {
            public StickDto lookStick = new();
            public StickDto moveStick = new();
            public PointerDto mouseLook = new();
            public TriggerDto leftTrigger = new();
            public TriggerDto rightTrigger = new();
            public float globalAdsMultiplier = AimContextSettings.DefaultSensitivityMultiplier;
            public bool usePerContextAimMultipliers;
            public List<AimContextEntryDto> aimContexts = new();
            public List<ButtonModeEntryDto> buttonModes = new();
            public bool vibrationEnabled = true;
            public float vibrationScale = 1.0f;

            public static SnapshotDto FromSnapshot(InputAdjustmentSnapshot snapshot)
            {
                var dto = new SnapshotDto
                {
                    lookStick = StickDto.FromSettings(snapshot.LookStick),
                    moveStick = StickDto.FromSettings(snapshot.MoveStick),
                    mouseLook = PointerDto.FromSettings(snapshot.MouseLook),
                    leftTrigger = TriggerDto.FromSettings(snapshot.LeftTrigger),
                    rightTrigger = TriggerDto.FromSettings(snapshot.RightTrigger),
                    globalAdsMultiplier = snapshot.GlobalAdsMultiplier,
                    usePerContextAimMultipliers = snapshot.UsePerContextAimMultipliers,
                    vibrationEnabled = snapshot.VibrationEnabled,
                    vibrationScale = snapshot.VibrationScale,
                };

                if (snapshot.AimContexts is not null)
                {
                    foreach (var pair in snapshot.AimContexts)
                    {
                        dto.aimContexts.Add(
                            new AimContextEntryDto
                            {
                                name = pair.Key,
                                sensitivityMultiplier = pair.Value.SensitivityMultiplier,
                                hasStickResponseCurveOverride = pair.Value.StickResponseCurveOverride.HasValue,
                                stickResponseCurveOverride = pair.Value.StickResponseCurveOverride ?? 0f,
                            }
                        );
                    }
                }

                if (snapshot.ButtonModes is not null)
                {
                    foreach (var pair in snapshot.ButtonModes)
                    {
                        dto.buttonModes.Add(new ButtonModeEntryDto { actionKey = pair.Key, mode = (int)pair.Value });
                    }
                }

                return dto;
            }

            public InputAdjustmentSnapshot ToSnapshot()
            {
                var aimContextMap = new Dictionary<string, AimContextSettings>(StringComparer.Ordinal);
                if (aimContexts is not null)
                {
                    for (var i = 0; i < aimContexts.Count; i++)
                    {
                        var entry = aimContexts[i];
                        if (entry is null || string.IsNullOrWhiteSpace(entry.name))
                            continue;

                        float? curveOverride = entry.hasStickResponseCurveOverride
                            ? entry.stickResponseCurveOverride
                            : null;
                        aimContextMap[entry.name] = new AimContextSettings(entry.sensitivityMultiplier, curveOverride);
                    }
                }

                var buttonModeMap = new Dictionary<string, ButtonActivationMode>(StringComparer.Ordinal);
                if (buttonModes is not null)
                {
                    for (var i = 0; i < buttonModes.Count; i++)
                    {
                        var entry = buttonModes[i];
                        if (entry is null || string.IsNullOrWhiteSpace(entry.actionKey))
                            continue;

                        var mode = (ButtonActivationMode)entry.mode;
                        if (mode == ButtonActivationMode.Hold || mode == ButtonActivationMode.Toggle)
                            buttonModeMap[entry.actionKey] = mode;
                    }
                }

                return new InputAdjustmentSnapshot
                {
                    LookStick = lookStick?.ToSettings() ?? StickSettings.LookDefault,
                    MoveStick = moveStick?.ToSettings() ?? StickSettings.MoveDefault,
                    MouseLook = mouseLook?.ToSettings() ?? PointerSettings.Default,
                    LeftTrigger = leftTrigger?.ToSettings() ?? TriggerSettings.Default,
                    RightTrigger = rightTrigger?.ToSettings() ?? TriggerSettings.Default,
                    GlobalAdsMultiplier = globalAdsMultiplier,
                    UsePerContextAimMultipliers = usePerContextAimMultipliers,
                    AimContexts = aimContextMap,
                    ButtonModes = buttonModeMap,
                    VibrationEnabled = vibrationEnabled,
                    VibrationScale = vibrationScale,
                };
            }
        }

        [Serializable]
        private sealed class StickDto
        {
            public float innerDeadzone;
            public float outerDeadzone;
            public int deadzoneShape;
            public float responseCurve;
            public float sensitivityX;
            public float sensitivityY;
            public bool invertX;
            public bool invertY;
            public OuterBoostDto outerBoost = new();

            public static StickDto FromSettings(StickSettings settings) =>
                new()
                {
                    innerDeadzone = settings.InnerDeadzone,
                    outerDeadzone = settings.OuterDeadzone,
                    deadzoneShape = (int)settings.DeadzoneShape,
                    responseCurve = settings.ResponseCurve,
                    sensitivityX = settings.SensitivityX,
                    sensitivityY = settings.SensitivityY,
                    invertX = settings.InvertX,
                    invertY = settings.InvertY,
                    outerBoost = OuterBoostDto.FromSettings(settings.OuterBoost),
                };

            public StickSettings ToSettings()
            {
                var shape = (DeadzoneShape)deadzoneShape;
                if (shape != DeadzoneShape.Radial && shape != DeadzoneShape.Axial)
                    shape = DeadzoneShape.Radial;

                return new StickSettings(
                    innerDeadzone,
                    outerDeadzone,
                    shape,
                    responseCurve,
                    sensitivityX,
                    sensitivityY,
                    invertX,
                    invertY,
                    outerBoost?.ToSettings() ?? OuterBoostSettings.None
                );
            }
        }

        [Serializable]
        private sealed class OuterBoostDto
        {
            public float extraSensitivityX;
            public float extraSensitivityY;
            public float rampUpDelaySeconds;
            public float rampUpDurationSeconds;

            public static OuterBoostDto FromSettings(OuterBoostSettings settings) =>
                new()
                {
                    extraSensitivityX = settings.ExtraSensitivityX,
                    extraSensitivityY = settings.ExtraSensitivityY,
                    rampUpDelaySeconds = settings.RampUpDelaySeconds,
                    rampUpDurationSeconds = settings.RampUpDurationSeconds,
                };

            public OuterBoostSettings ToSettings() =>
                new(extraSensitivityX, extraSensitivityY, rampUpDelaySeconds, rampUpDurationSeconds);
        }

        [Serializable]
        private sealed class PointerDto
        {
            public float sensitivityX;
            public float sensitivityY;
            public bool invertX;
            public bool invertY;

            public static PointerDto FromSettings(PointerSettings settings) =>
                new()
                {
                    sensitivityX = settings.SensitivityX,
                    sensitivityY = settings.SensitivityY,
                    invertX = settings.InvertX,
                    invertY = settings.InvertY,
                };

            public PointerSettings ToSettings() => new(sensitivityX, sensitivityY, invertX, invertY);
        }

        [Serializable]
        private sealed class TriggerDto
        {
            public float innerDeadzone;
            public float outerDeadzone;
            public float responseCurve;
            public float sensitivity;
            public bool invert;
            public float pressThreshold;

            public static TriggerDto FromSettings(TriggerSettings settings) =>
                new()
                {
                    innerDeadzone = settings.InnerDeadzone,
                    outerDeadzone = settings.OuterDeadzone,
                    responseCurve = settings.ResponseCurve,
                    sensitivity = settings.Sensitivity,
                    invert = settings.Invert,
                    pressThreshold = settings.PressThreshold,
                };

            public TriggerSettings ToSettings() =>
                new(innerDeadzone, outerDeadzone, responseCurve, sensitivity, invert, pressThreshold);
        }

        [Serializable]
        private sealed class AimContextEntryDto
        {
            public string name = string.Empty;
            public float sensitivityMultiplier;
            public bool hasStickResponseCurveOverride;
            public float stickResponseCurveOverride;
        }

        [Serializable]
        private sealed class ButtonModeEntryDto
        {
            public string actionKey = string.Empty;
            public int mode;
        }
    }
}
