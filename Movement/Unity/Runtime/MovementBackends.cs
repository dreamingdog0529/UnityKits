using System;
using System.Collections.Generic;

namespace UnityKits.Movement.Physics
{
    public static class MovementBackends
    {
        public const string PhysX = "PhysX";

        private static readonly object _sync = new object();
        private static readonly Dictionary<string, Func<MovementBackendContext, IMovementBackend>> _factories = new Dictionary<string, Func<MovementBackendContext, IMovementBackend>>(StringComparer.Ordinal);
        private static string _defaultId = PhysX;
        private static string[] _cachedIds;

        static MovementBackends()
        {
            Register(PhysX, static context => new PhysXMovementBackend(context));
        }

        public static string DefaultId
        {
            get
            {
                lock (_sync)
                {
                    return _defaultId;
                }
            }
            set
            {
                ValidateId(value, nameof(value));
                lock (_sync)
                {
                    _defaultId = value;
                }
            }
        }

        public static IReadOnlyCollection<string> RegisteredIds
        {
            get
            {
                lock (_sync)
                {
                    if (_cachedIds == null)
                    {
                        _cachedIds = new string[_factories.Count];
                        _factories.Keys.CopyTo(_cachedIds, 0);
                    }

                    return _cachedIds;
                }
            }
        }

        public static void Register(string id, Func<MovementBackendContext, IMovementBackend> factory)
        {
            ValidateId(id, nameof(id));
            if (factory == null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            lock (_sync)
            {
                _factories[id] = factory;
                _cachedIds = null;
            }
        }

        public static bool Unregister(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            lock (_sync)
            {
                if (!_factories.Remove(id))
                {
                    return false;
                }

                _cachedIds = null;
                return true;
            }
        }

        public static bool IsRegistered(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            lock (_sync)
            {
                return _factories.ContainsKey(id);
            }
        }

        internal static IMovementBackend Create(string requestedId, MovementBackendContext context)
        {
            string effectiveId;
            Func<MovementBackendContext, IMovementBackend> factory;
            string[] registeredSnapshot = null;

            lock (_sync)
            {
                effectiveId = string.IsNullOrEmpty(requestedId) ? _defaultId : requestedId;
                if (!_factories.TryGetValue(effectiveId, out factory))
                {
                    registeredSnapshot = new string[_factories.Count];
                    _factories.Keys.CopyTo(registeredSnapshot, 0);
                }
            }

            if (factory == null)
            {
                var registeredList = registeredSnapshot.Length > 0 ? string.Join(", ", registeredSnapshot) : "(none)";
                throw new InvalidOperationException($"Movement backend '{effectiveId}' is not registered. Registered backends: {registeredList}. Ensure the corresponding backend package is installed or register it via MovementBackends.Register.");
            }

            return factory(context) ?? throw new InvalidOperationException($"The backend factory for '{effectiveId}' returned null.");
        }

        private static void ValidateId(string id, string paramName)
        {
            if (id == null)
            {
                throw new ArgumentNullException(paramName);
            }

            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Backend id must not be empty or whitespace.", paramName);
            }
        }
    }
}
