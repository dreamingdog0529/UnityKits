using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine.InputSystem;
using VContainer;

namespace UnityKits.Input.VContainer
{
    public static class InputVContainerExtensions
    {
        public static InputRegistrationBuilder RegisterInput(this IContainerBuilder builder, InputActionAsset template)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (template == null)
                throw new ArgumentNullException(nameof(template));

            var options = new InputRegistrationOptions(template, cloneTemplate: true);
            RegisterCore(builder, options);
            return new InputRegistrationBuilder(options);
        }

        public static InputRegistrationBuilder RegisterInputAsset(
            this IContainerBuilder builder,
            InputActionAsset asset,
            bool ownsAsset = false
        )
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (asset == null)
                throw new ArgumentNullException(nameof(asset));

            var options = new InputRegistrationOptions(asset, cloneTemplate: false, ownsAsset: ownsAsset);
            RegisterCore(builder, options);
            return new InputRegistrationBuilder(options);
        }

        public static InputSessionRegistrationBuilder RegisterInputSession(
            this IContainerBuilder builder,
            InputActionAsset template
        )
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (template == null)
                throw new ArgumentNullException(nameof(template));

            var options = new InputSessionRegistrationOptions(template);
            RegisterSessionCore(builder, options);
            return new InputSessionRegistrationBuilder(options);
        }

        private static void RegisterCore(IContainerBuilder builder, InputRegistrationOptions options)
        {
            builder.Register(
                resolver =>
                {
                    var logger = options.Logger;
                    if (
                        !options.HasExplicitLogger
                        && logger is null
                        && resolver.TryResolve(typeof(ILogger<InputService>), out var resolvedLogger)
                    )
                    {
                        logger = resolvedLogger as ILogger<InputService>;
                    }

                    var store = options.BindingStore;
                    if (
                        !options.HasExplicitBindingStore
                        && store is null
                        && resolver.TryResolve(typeof(IInputBindingStore), out var resolvedStore)
                    )
                    {
                        store = resolvedStore as IInputBindingStore;
                    }

                    var adjustmentStore = options.AdjustmentStore;
                    if (
                        !options.HasExplicitAdjustmentStore
                        && adjustmentStore is null
                        && resolver.TryResolve(typeof(IInputAdjustmentStore), out var resolvedAdjustmentStore)
                    )
                    {
                        adjustmentStore = resolvedAdjustmentStore as IInputAdjustmentStore;
                    }

                    var deviceFamilyResolver = options.DeviceFamilyResolver;
                    if (
                        !options.HasExplicitDeviceFamilyResolver
                        && deviceFamilyResolver is null
                        && resolver.TryResolve(typeof(IInputDeviceFamilyResolver), out var resolvedFamilyResolver)
                    )
                    {
                        deviceFamilyResolver = resolvedFamilyResolver as IInputDeviceFamilyResolver;
                    }

                    var hintFormatter = options.HintFormatter;
                    if (
                        !options.HasExplicitHintFormatter
                        && hintFormatter is null
                        && resolver.TryResolve(typeof(IInputHintFormatter), out var resolvedHintFormatter)
                    )
                    {
                        hintFormatter = resolvedHintFormatter as IInputHintFormatter;
                    }

                    var serviceBuilder = options.CloneTemplate
                        ? InputService.FromTemplate(options.SourceAsset)
                        : InputService.FromAsset(options.SourceAsset).OwnsAsset(options.OwnsAsset);

                    serviceBuilder
                        .WithBindingStore(store)
                        .WithAdjustmentStore(adjustmentStore)
                        .WithDeviceFamilyResolver(deviceFamilyResolver)
                        .WithHintFormatter(hintFormatter)
                        .WithLogger(logger)
                        .LoadBindings(options.ShouldLoadBindings)
                        .LoadAdjustments(options.ShouldLoadAdjustments);

                    if (options.DeviceMode.HasValue)
                        serviceBuilder.WithDeviceMode(options.DeviceMode.Value);

                    if (options.InitialDevices is { Length: > 0 } initialDevices)
                        serviceBuilder.WithInitialDevices(initialDevices);

                    if (options.HasDeviceSwitchThresholds)
                    {
                        serviceBuilder.WithDeviceSwitchThresholds(
                            options.StickSwitchThreshold,
                            options.PointerSwitchPixels,
                            options.DeviceSwitchCooldownSeconds
                        );
                    }

                    if (options.InitialMapNames is not null)
                    {
                        for (var i = 0; i < options.InitialMapNames.Count; i++)
                        {
                            serviceBuilder.WithInitialMap(options.InitialMapNames[i]);
                        }
                    }

                    if (options.OverlayMapNames is not null)
                    {
                        for (var i = 0; i < options.OverlayMapNames.Count; i++)
                        {
                            serviceBuilder.WithOverlayMap(options.OverlayMapNames[i]);
                        }
                    }

                    var service = serviceBuilder.Build();
                    try
                    {
                        options.ApplyConfiguration(service);
                        return service;
                    }
                    catch
                    {
                        service.Dispose();
                        throw;
                    }
                },
                Lifetime.Singleton
            );

            builder.Register(resolver => resolver.Resolve<InputService>().Bindings, Lifetime.Singleton);
            builder.Register(resolver => resolver.Resolve<InputService>().Devices, Lifetime.Singleton);
            builder.Register(resolver => resolver.Resolve<InputService>().Adjustments, Lifetime.Singleton);
            builder.Register(resolver => resolver.Resolve<InputService>().Hints, Lifetime.Singleton);
        }

        private static void RegisterSessionCore(IContainerBuilder builder, InputSessionRegistrationOptions options)
        {
            builder.Register(
                resolver =>
                {
                    var sessionBuilder = InputSession.FromTemplate(options.Template);

                    if (options.MaxPlayers.HasValue)
                        sessionBuilder.WithMaxPlayers(options.MaxPlayers.Value);

                    if (options.KeyboardMousePolicy.HasValue)
                        sessionBuilder.WithKeyboardMousePolicy(options.KeyboardMousePolicy.Value);

                    if (options.ReconnectPolicy.HasValue)
                        sessionBuilder.WithReconnectPolicy(options.ReconnectPolicy.Value);

                    if (options.BindingStoreFactory is not null)
                        sessionBuilder.WithBindingStoreFactory(options.BindingStoreFactory);

                    if (options.AdjustmentStoreFactory is not null)
                        sessionBuilder.WithAdjustmentStoreFactory(options.AdjustmentStoreFactory);

                    if (options.PlayerLoggerFactory is not null)
                        sessionBuilder.WithPlayerLoggerFactory(options.PlayerLoggerFactory);

                    IInputDeviceFamilyResolver? containerFamilyResolver = null;
                    if (resolver.TryResolve(typeof(IInputDeviceFamilyResolver), out var resolvedFamilyResolver))
                        containerFamilyResolver = resolvedFamilyResolver as IInputDeviceFamilyResolver;

                    IInputHintFormatter? containerHintFormatter = null;
                    if (resolver.TryResolve(typeof(IInputHintFormatter), out var resolvedHintFormatter))
                        containerHintFormatter = resolvedHintFormatter as IInputHintFormatter;

                    if (
                        containerFamilyResolver is not null
                        || containerHintFormatter is not null
                        || options.HasPlayerConfigurers
                    )
                    {
                        sessionBuilder.ConfigurePlayer(
                            (playerBuilder, playerIndex) =>
                            {
                                if (containerFamilyResolver is not null)
                                    playerBuilder.WithDeviceFamilyResolver(containerFamilyResolver);
                                if (containerHintFormatter is not null)
                                    playerBuilder.WithHintFormatter(containerHintFormatter);

                                options.ApplyPlayerConfiguration(playerBuilder, playerIndex);
                            }
                        );
                    }

                    var session = sessionBuilder.Build();
                    try
                    {
                        options.ApplyConfiguration(session);
                        return session;
                    }
                    catch
                    {
                        session.Dispose();
                        throw;
                    }
                },
                Lifetime.Singleton
            );
        }
    }

    public sealed class InputRegistrationBuilder
    {
        private readonly InputRegistrationOptions _options;

        internal InputRegistrationBuilder(InputRegistrationOptions options)
        {
            _options = options;
        }

        public InputRegistrationBuilder WithBindingStore(IInputBindingStore? bindingStore)
        {
            _options.BindingStore = bindingStore;
            _options.HasExplicitBindingStore = true;
            return this;
        }

        public InputRegistrationBuilder WithPlayerPrefsStore(string key = PlayerPrefsInputBindingStore.DefaultKey)
        {
            _options.BindingStore = new PlayerPrefsInputBindingStore(key);
            _options.HasExplicitBindingStore = true;
            return this;
        }

        public InputRegistrationBuilder WithAdjustmentStore(IInputAdjustmentStore? adjustmentStore)
        {
            _options.AdjustmentStore = adjustmentStore;
            _options.HasExplicitAdjustmentStore = true;
            return this;
        }

        public InputRegistrationBuilder WithPlayerPrefsAdjustmentStore(string? key = null)
        {
            _options.AdjustmentStore = new PlayerPrefsInputAdjustmentStore(
                key ?? PlayerPrefsInputAdjustmentStore.DefaultKey
            );
            _options.HasExplicitAdjustmentStore = true;
            return this;
        }

        public InputRegistrationBuilder LoadAdjustments(bool loadAdjustments = true)
        {
            _options.ShouldLoadAdjustments = loadAdjustments;
            return this;
        }

        public InputRegistrationBuilder WithDeviceMode(InputDeviceMode mode)
        {
            _options.DeviceMode = mode;
            return this;
        }

        public InputRegistrationBuilder WithInitialDevices(params InputDevice[] devices)
        {
            if (devices is null)
                throw new ArgumentNullException(nameof(devices));

            var copy = new InputDevice[devices.Length];
            for (var i = 0; i < devices.Length; i++)
            {
                copy[i] = devices[i] ?? throw new ArgumentNullException(nameof(devices));
            }

            _options.InitialDevices = copy;
            return this;
        }

        public InputRegistrationBuilder WithDeviceFamilyResolver(IInputDeviceFamilyResolver? resolver)
        {
            _options.DeviceFamilyResolver = resolver;
            _options.HasExplicitDeviceFamilyResolver = true;
            return this;
        }

        public InputRegistrationBuilder WithHintFormatter(IInputHintFormatter? formatter)
        {
            _options.HintFormatter = formatter;
            _options.HasExplicitHintFormatter = true;
            return this;
        }

        public InputRegistrationBuilder WithDeviceSwitchThresholds(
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

            _options.HasDeviceSwitchThresholds = true;
            _options.StickSwitchThreshold = stickThreshold;
            _options.PointerSwitchPixels = pointerPixels;
            _options.DeviceSwitchCooldownSeconds = cooldownSeconds;
            return this;
        }

        public InputRegistrationBuilder WithLogger(ILogger<InputService>? logger)
        {
            _options.Logger = logger;
            _options.HasExplicitLogger = true;
            return this;
        }

        public InputRegistrationBuilder LoadBindings(bool loadBindings = true)
        {
            _options.ShouldLoadBindings = loadBindings;
            return this;
        }

        public InputRegistrationBuilder WithInitialMap(string mapName)
        {
            if (mapName is null)
                throw new ArgumentNullException(nameof(mapName));
            if (string.IsNullOrWhiteSpace(mapName))
                throw new ArgumentException("マップ名が空または空白のみです。", nameof(mapName));

            _options.AddInitialMapName(mapName);
            return this;
        }

        public InputRegistrationBuilder WithOverlayMap(string mapName)
        {
            if (mapName is null)
                throw new ArgumentNullException(nameof(mapName));
            if (string.IsNullOrWhiteSpace(mapName))
                throw new ArgumentException("マップ名が空または空白のみです。", nameof(mapName));

            _options.AddOverlayMapName(mapName);
            return this;
        }

        public InputRegistrationBuilder Configure(Action<InputService> configure)
        {
            if (configure is null)
                throw new ArgumentNullException(nameof(configure));

            _options.AddConfigure(configure);
            return this;
        }
    }

    internal sealed class InputRegistrationOptions
    {
        private List<Action<InputService>>? _configurers;

        public InputRegistrationOptions(InputActionAsset sourceAsset, bool cloneTemplate, bool ownsAsset = false)
        {
            SourceAsset = sourceAsset;
            CloneTemplate = cloneTemplate;
            OwnsAsset = cloneTemplate || ownsAsset;
        }

        public InputActionAsset SourceAsset { get; }

        public bool CloneTemplate { get; }

        public bool OwnsAsset { get; }

        public IInputBindingStore? BindingStore { get; set; }

        public bool HasExplicitBindingStore { get; set; }

        public IInputAdjustmentStore? AdjustmentStore { get; set; }

        public bool HasExplicitAdjustmentStore { get; set; }

        public bool ShouldLoadAdjustments { get; set; }

        public InputDeviceMode? DeviceMode { get; set; }

        public InputDevice[]? InitialDevices { get; set; }

        public IInputDeviceFamilyResolver? DeviceFamilyResolver { get; set; }

        public bool HasExplicitDeviceFamilyResolver { get; set; }

        public IInputHintFormatter? HintFormatter { get; set; }

        public bool HasExplicitHintFormatter { get; set; }

        public bool HasDeviceSwitchThresholds { get; set; }

        public float StickSwitchThreshold { get; set; }

        public float PointerSwitchPixels { get; set; }

        public float DeviceSwitchCooldownSeconds { get; set; }

        public ILogger<InputService>? Logger { get; set; }

        public bool HasExplicitLogger { get; set; }

        public bool ShouldLoadBindings { get; set; }

        public List<string>? InitialMapNames { get; private set; }

        public List<string>? OverlayMapNames { get; private set; }

        public void AddInitialMapName(string mapName)
        {
            InitialMapNames ??= new List<string>(2);
            InitialMapNames.Add(mapName);
        }

        public void AddOverlayMapName(string mapName)
        {
            OverlayMapNames ??= new List<string>(2);
            OverlayMapNames.Add(mapName);
        }

        public void AddConfigure(Action<InputService> configure)
        {
            _configurers ??= new List<Action<InputService>>(2);
            _configurers.Add(configure);
        }

        public void ApplyConfiguration(InputService service)
        {
            if (_configurers is null)
                return;

            for (var i = 0; i < _configurers.Count; i++)
            {
                _configurers[i](service);
            }
        }
    }
}
