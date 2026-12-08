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

                    var serviceBuilder = options.CloneTemplate
                        ? InputService.FromTemplate(options.SourceAsset)
                        : InputService.FromAsset(options.SourceAsset).OwnsAsset(options.OwnsAsset);

                    serviceBuilder.WithBindingStore(store).WithLogger(logger).LoadBindings(options.ShouldLoadBindings);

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
