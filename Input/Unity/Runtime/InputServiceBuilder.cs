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
        private ILogger<InputService>? _logger;
        private bool _ownsAsset;
        private bool _loadBindings;
        private List<InputActionMap>? _initialMaps;
        private List<string>? _initialMapNames;
        private List<InputActionMap>? _overlayMaps;
        private List<string>? _overlayMapNames;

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
            if (map is null)
                throw new ArgumentNullException(nameof(map));

            _initialMaps ??= new List<InputActionMap>(2);
            _initialMaps.Add(map);
            return this;
        }

        public InputServiceBuilder WithInitialMap(string mapName)
        {
            if (mapName is null)
                throw new ArgumentNullException(nameof(mapName));
            if (string.IsNullOrWhiteSpace(mapName))
                throw new ArgumentException("マップ名が空または空白のみです。", nameof(mapName));

            _initialMapNames ??= new List<string>(2);
            _initialMapNames.Add(mapName);
            return this;
        }

        public InputServiceBuilder WithOverlayMap(InputActionMap map)
        {
            if (map is null)
                throw new ArgumentNullException(nameof(map));

            _overlayMaps ??= new List<InputActionMap>(2);
            _overlayMaps.Add(map);
            return this;
        }

        public InputServiceBuilder WithOverlayMap(string mapName)
        {
            if (mapName is null)
                throw new ArgumentNullException(nameof(mapName));
            if (string.IsNullOrWhiteSpace(mapName))
                throw new ArgumentException("マップ名が空または空白のみです。", nameof(mapName));

            _overlayMapNames ??= new List<string>(2);
            _overlayMapNames.Add(mapName);
            return this;
        }

        public InputService Build()
        {
            var asset = _cloneTemplate ? UnityEngine.Object.Instantiate(_sourceAsset) : _sourceAsset;
            var service = new InputService(asset, _bindingStore, _ownsAsset, _logger);

            try
            {
                if (_loadBindings)
                    service.Bindings.Load();

                if (_initialMaps is not null || _initialMapNames is not null)
                {
                    var maps = new List<InputActionMap>((_initialMaps?.Count ?? 0) + (_initialMapNames?.Count ?? 0));

                    if (_initialMaps is not null)
                    {
                        for (var i = 0; i < _initialMaps.Count; i++)
                        {
                            var map = _initialMaps[i];
                            maps.Add(_cloneTemplate ? service.GetMap(map.name) : map);
                        }
                    }

                    if (_initialMapNames is not null)
                    {
                        for (var i = 0; i < _initialMapNames.Count; i++)
                        {
                            maps.Add(service.GetMap(_initialMapNames[i]));
                        }
                    }

                    service.SwitchMaps(maps.ToArray());
                }

                if (_overlayMaps is not null)
                {
                    for (var i = 0; i < _overlayMaps.Count; i++)
                    {
                        var map = _overlayMaps[i];
                        _ = _cloneTemplate ? service.EnableOverlayMap(map.name) : service.EnableOverlayMap(map);
                    }
                }

                if (_overlayMapNames is not null)
                {
                    for (var i = 0; i < _overlayMapNames.Count; i++)
                    {
                        _ = service.EnableOverlayMap(_overlayMapNames[i]);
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
    }
}
