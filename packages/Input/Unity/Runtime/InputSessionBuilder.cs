using System;
using Microsoft.Extensions.Logging;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public sealed class InputSessionBuilder
    {
        public const int DefaultMaxPlayers = 4;

        private const int MinMaxPlayers = 1;

        private readonly InputActionAsset _template;
        private int _maxPlayers = DefaultMaxPlayers;
        private KeyboardMousePolicy _keyboardMousePolicy = KeyboardMousePolicy.SinglePlayerPair;
        private DeviceReconnectPolicy _reconnectPolicy = DeviceReconnectPolicy.ClaimNextUnpairedForLostPlayer;
        private Func<int, IInputBindingStore?>? _bindingStoreFactory;
        private Func<int, IInputAdjustmentStore?>? _adjustmentStoreFactory;
        private Func<int, ILogger<InputService>?>? _playerLoggerFactory;
        private Action<InputServiceBuilder, int>? _configurePlayer;

        internal InputSessionBuilder(InputActionAsset template)
        {
            _template = template ?? throw new ArgumentNullException(nameof(template));
        }

        public InputSessionBuilder WithMaxPlayers(int maxPlayers)
        {
            if (maxPlayers < MinMaxPlayers)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxPlayers),
                    maxPlayers,
                    "1 以上のプレイヤー数が必要です。"
                );
            }

            _maxPlayers = maxPlayers;
            return this;
        }

        public InputSessionBuilder WithKeyboardMousePolicy(KeyboardMousePolicy policy)
        {
            _keyboardMousePolicy = policy;
            return this;
        }

        public InputSessionBuilder WithReconnectPolicy(DeviceReconnectPolicy policy)
        {
            _reconnectPolicy = policy;
            return this;
        }

        public InputSessionBuilder WithBindingStoreFactory(Func<int, IInputBindingStore?>? factory)
        {
            _bindingStoreFactory = factory;
            return this;
        }

        public InputSessionBuilder WithAdjustmentStoreFactory(Func<int, IInputAdjustmentStore?>? factory)
        {
            _adjustmentStoreFactory = factory;
            return this;
        }

        public InputSessionBuilder WithPlayerLoggerFactory(Func<int, ILogger<InputService>?>? factory)
        {
            _playerLoggerFactory = factory;
            return this;
        }

        public InputSessionBuilder ConfigurePlayer(Action<InputServiceBuilder, int>? configure)
        {
            _configurePlayer = configure;
            return this;
        }

        public InputSession Build()
        {
            return new InputSession(
                _template,
                _maxPlayers,
                _keyboardMousePolicy,
                _reconnectPolicy,
                _bindingStoreFactory,
                _adjustmentStoreFactory,
                _playerLoggerFactory,
                _configurePlayer
            );
        }
    }
}
