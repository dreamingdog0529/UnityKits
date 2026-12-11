using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public sealed class InputServiceBuilder
    {
        private readonly InputActionAsset _sourceAsset;
        private readonly bool _cloneTemplate;

        private IInputBindingStore? _bindingStore;
        private IInputAdjustmentStore? _adjustmentStore;
        private ILogger<InputService>? _logger;
        private bool _ownsAsset;
        private bool _loadBindings;
        private bool _loadAdjustments;
        private InputDeviceMode _deviceMode = InputDeviceMode.AnyDevice;
        private List<InputDevice>? _initialDevices;
        private IInputDeviceFamilyResolver? _deviceFamilyResolver;
        private IInputHintFormatter? _hintFormatter;
        private float _stickThreshold = InputServiceConfig.DefaultDeviceSwitchThreshold;
        private float _pointerPixels = InputServiceConfig.DefaultPointerSwitchDistancePixels;
        private float _cooldownSeconds = InputServiceConfig.DefaultDeviceSwitchCooldownSeconds;
        private bool _isSessionManaged;
        private List<(InputActionMap? Map, string? Name)>? _initialMaps;
        private List<(InputActionMap? Map, string? Name)>? _overlayMaps;

        internal InputServiceBuilder(InputActionAsset sourceAsset, bool cloneTemplate)
        {
            _sourceAsset = sourceAsset;
            _cloneTemplate = cloneTemplate;
            _ownsAsset = cloneTemplate;
        }

        public InputServiceBuilder WithBindingStore(IInputBindingStore? bindingStore)
        {
            _bindingStore = bindingStore;
            return this;
        }

        public InputServiceBuilder WithPlayerPrefsStore(string key = PlayerPrefsInputBindingStore.DefaultKey)
        {
            _bindingStore = new PlayerPrefsInputBindingStore(key);
            return this;
        }

        public InputServiceBuilder WithAdjustmentStore(IInputAdjustmentStore? adjustmentStore)
        {
            _adjustmentStore = adjustmentStore;
            return this;
        }

        public InputServiceBuilder WithPlayerPrefsAdjustmentStore(string? key = null)
        {
            _adjustmentStore = key is null
                ? new PlayerPrefsInputAdjustmentStore()
                : new PlayerPrefsInputAdjustmentStore(key);
            return this;
        }

        public InputServiceBuilder LoadAdjustments(bool loadAdjustments = true)
        {
            _loadAdjustments = loadAdjustments;
            return this;
        }

        public InputServiceBuilder WithDeviceMode(InputDeviceMode mode)
        {
            _deviceMode = mode;
            return this;
        }

        public InputServiceBuilder WithInitialDevices(ReadOnlySpan<InputDevice> devices)
        {
            _initialDevices ??= new List<InputDevice>(devices.Length);
            _initialDevices.Clear();
            for (var i = 0; i < devices.Length; i++)
            {
                var device = devices[i];
                if (device is null)
                    throw new ArgumentException("初期デバイス配列に null を含めることはできません。", nameof(devices));

                _initialDevices.Add(device);
            }

            return this;
        }

        public InputServiceBuilder WithDeviceFamilyResolver(IInputDeviceFamilyResolver? resolver)
        {
            _deviceFamilyResolver = resolver;
            return this;
        }

        public InputServiceBuilder WithHintFormatter(IInputHintFormatter? formatter)
        {
            _hintFormatter = formatter;
            return this;
        }

        public InputServiceBuilder WithDeviceSwitchThresholds(
            float stickThreshold,
            float pointerPixels,
            float cooldownSeconds
        )
        {
            if (float.IsNaN(stickThreshold) || float.IsInfinity(stickThreshold) || stickThreshold < 0f)
                throw new ArgumentOutOfRangeException(
                    nameof(stickThreshold),
                    stickThreshold,
                    "0 以上の有限値が必要です。"
                );
            if (float.IsNaN(pointerPixels) || float.IsInfinity(pointerPixels) || pointerPixels < 0f)
                throw new ArgumentOutOfRangeException(
                    nameof(pointerPixels),
                    pointerPixels,
                    "0 以上の有限値が必要です。"
                );
            if (float.IsNaN(cooldownSeconds) || float.IsInfinity(cooldownSeconds) || cooldownSeconds < 0f)
                throw new ArgumentOutOfRangeException(
                    nameof(cooldownSeconds),
                    cooldownSeconds,
                    "0 以上の有限値が必要です。"
                );

            _stickThreshold = stickThreshold;
            _pointerPixels = pointerPixels;
            _cooldownSeconds = cooldownSeconds;
            return this;
        }

        public InputServiceBuilder WithLogger(ILogger<InputService>? logger)
        {
            _logger = logger;
            return this;
        }

        public InputServiceBuilder OwnsAsset(bool ownsAsset = true)
        {
            if (_cloneTemplate && !ownsAsset)
                throw new InvalidOperationException("テンプレート複製時はアセット所有権を無効化できません。");

            _ownsAsset = ownsAsset;
            return this;
        }

        public InputServiceBuilder LoadBindings(bool loadBindings = true)
        {
            _loadBindings = loadBindings;
            return this;
        }

        public InputServiceBuilder WithInitialMap(InputActionMap map)
        {
            ValidateMap(map);

            _initialMaps ??= new List<(InputActionMap? Map, string? Name)>(2);
            _initialMaps.Add((map, null));
            return this;
        }

        public InputServiceBuilder WithInitialMap(string mapName)
        {
            if (mapName is null)
                throw new ArgumentNullException(nameof(mapName));
            if (string.IsNullOrWhiteSpace(mapName))
                throw new ArgumentException("マップ名が空または空白のみです。", nameof(mapName));

            _initialMaps ??= new List<(InputActionMap? Map, string? Name)>(2);
            _initialMaps.Add((null, mapName));
            return this;
        }

        public InputServiceBuilder WithOverlayMap(InputActionMap map)
        {
            ValidateMap(map);

            _overlayMaps ??= new List<(InputActionMap? Map, string? Name)>(2);
            _overlayMaps.Add((map, null));
            return this;
        }

        public InputServiceBuilder WithOverlayMap(string mapName)
        {
            if (mapName is null)
                throw new ArgumentNullException(nameof(mapName));
            if (string.IsNullOrWhiteSpace(mapName))
                throw new ArgumentException("マップ名が空または空白のみです。", nameof(mapName));

            _overlayMaps ??= new List<(InputActionMap? Map, string? Name)>(2);
            _overlayMaps.Add((null, mapName));
            return this;
        }

        internal InputServiceBuilder AsSessionManaged()
        {
            _isSessionManaged = true;
            return this;
        }

        public InputService Build()
        {
            var asset = _cloneTemplate ? UnityEngine.Object.Instantiate(_sourceAsset) : _sourceAsset;
            var config = new InputServiceConfig
            {
                BindingStore = _bindingStore,
                AdjustmentStore = _adjustmentStore,
                OwnsAsset = _ownsAsset,
                DeviceMode = _deviceMode,
                InitialDevices = _initialDevices,
                DeviceFamilyResolver = _deviceFamilyResolver,
                HintFormatter = _hintFormatter,
                DeviceSwitchStickThreshold = _stickThreshold,
                DeviceSwitchPointerPixels = _pointerPixels,
                DeviceSwitchCooldownSeconds = _cooldownSeconds,
                IsSessionManaged = _isSessionManaged,
            };

            InputService service;
            try
            {
                service = new InputService(asset, config, _logger);
            }
            catch
            {
                if (_ownsAsset && asset != null)
                {
                    if (UnityEngine.Application.isPlaying)
                        UnityEngine.Object.Destroy(asset);
                    else
                        UnityEngine.Object.DestroyImmediate(asset);
                }

                throw;
            }

            try
            {
                if (_loadBindings)
                    service.Bindings.Load();

                if (_loadAdjustments)
                    service.Adjustments.Load();

                if (_initialMaps is not null && _initialMaps.Count > 0)
                {
                    var maps = new InputActionMap[_initialMaps.Count];
                    for (var i = 0; i < _initialMaps.Count; i++)
                    {
                        var entry = _initialMaps[i];
                        maps[i] = entry.Map is not null
                            ? (_cloneTemplate ? service.GetMap(entry.Map.name) : entry.Map)
                            : service.GetMap(entry.Name!);
                    }

                    service.SwitchMaps(maps);
                }

                if (_overlayMaps is not null)
                {
                    for (var i = 0; i < _overlayMaps.Count; i++)
                    {
                        var entry = _overlayMaps[i];
                        _ = entry.Map is not null
                            ? (
                                _cloneTemplate
                                    ? service.EnableOverlayMap(entry.Map.name)
                                    : service.EnableOverlayMap(entry.Map)
                            )
                            : service.EnableOverlayMap(entry.Name!);
                    }
                }

                return service;
            }
            catch
            {
                service.Dispose();
                throw;
            }
        }

        private void ValidateMap(InputActionMap map)
        {
            if (map is null)
                throw new ArgumentNullException(nameof(map));
            if (!ReferenceEquals(map.asset, _sourceAsset))
                throw new ArgumentException(
                    "指定されたアクションマップはこのビルダーのアセットに属していません。",
                    nameof(map)
                );
        }
    }
}
