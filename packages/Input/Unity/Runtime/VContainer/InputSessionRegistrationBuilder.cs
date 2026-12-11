using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine.InputSystem;

namespace UnityKits.Input.VContainer
{
    public sealed class InputSessionRegistrationBuilder
    {
        private const int MinMaxPlayers = 1;

        private readonly InputSessionRegistrationOptions _options;

        internal InputSessionRegistrationBuilder(InputSessionRegistrationOptions options)
        {
            _options = options;
        }

        public InputSessionRegistrationBuilder WithMaxPlayers(int maxPlayers)
        {
            if (maxPlayers < MinMaxPlayers)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxPlayers),
                    maxPlayers,
                    "1 以上のプレイヤー数が必要です。"
                );
            }

            _options.MaxPlayers = maxPlayers;
            return this;
        }

        public InputSessionRegistrationBuilder WithKeyboardMousePolicy(KeyboardMousePolicy policy)
        {
            _options.KeyboardMousePolicy = policy;
            return this;
        }

        public InputSessionRegistrationBuilder WithReconnectPolicy(DeviceReconnectPolicy policy)
        {
            _options.ReconnectPolicy = policy;
            return this;
        }

        public InputSessionRegistrationBuilder WithBindingStoreFactory(Func<int, IInputBindingStore?>? factory)
        {
            _options.BindingStoreFactory = factory;
            return this;
        }

        public InputSessionRegistrationBuilder WithAdjustmentStoreFactory(Func<int, IInputAdjustmentStore?>? factory)
        {
            _options.AdjustmentStoreFactory = factory;
            return this;
        }

        public InputSessionRegistrationBuilder WithPlayerLoggerFactory(Func<int, ILogger<InputService>?>? factory)
        {
            _options.PlayerLoggerFactory = factory;
            return this;
        }

        public InputSessionRegistrationBuilder ConfigurePlayer(Action<InputServiceBuilder, int> configure)
        {
            if (configure is null)
                throw new ArgumentNullException(nameof(configure));

            _options.AddPlayerConfigure(configure);
            return this;
        }

        public InputSessionRegistrationBuilder Configure(Action<InputSession> configure)
        {
            if (configure is null)
                throw new ArgumentNullException(nameof(configure));

            _options.AddConfigure(configure);
            return this;
        }
    }

    internal sealed class InputSessionRegistrationOptions
    {
        private List<Action<InputServiceBuilder, int>>? _playerConfigurers;
        private List<Action<InputSession>>? _configurers;

        public InputSessionRegistrationOptions(InputActionAsset template)
        {
            Template = template;
        }

        public InputActionAsset Template { get; }

        public int? MaxPlayers { get; set; }

        public KeyboardMousePolicy? KeyboardMousePolicy { get; set; }

        public DeviceReconnectPolicy? ReconnectPolicy { get; set; }

        public Func<int, IInputBindingStore?>? BindingStoreFactory { get; set; }

        public Func<int, IInputAdjustmentStore?>? AdjustmentStoreFactory { get; set; }

        public Func<int, ILogger<InputService>?>? PlayerLoggerFactory { get; set; }

        public bool HasPlayerConfigurers => _playerConfigurers is { Count: > 0 };

        public void AddPlayerConfigure(Action<InputServiceBuilder, int> configure)
        {
            _playerConfigurers ??= new List<Action<InputServiceBuilder, int>>(2);
            _playerConfigurers.Add(configure);
        }

        public void AddConfigure(Action<InputSession> configure)
        {
            _configurers ??= new List<Action<InputSession>>(2);
            _configurers.Add(configure);
        }

        public void ApplyPlayerConfiguration(InputServiceBuilder builder, int playerIndex)
        {
            if (_playerConfigurers is null)
                return;

            for (var i = 0; i < _playerConfigurers.Count; i++)
            {
                _playerConfigurers[i](builder, playerIndex);
            }
        }

        public void ApplyConfiguration(InputSession session)
        {
            if (_configurers is null)
                return;

            for (var i = 0; i < _configurers.Count; i++)
            {
                _configurers[i](session);
            }
        }
    }
}
