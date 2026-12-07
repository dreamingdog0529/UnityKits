using Microsoft.Extensions.Logging;
using UnityEngine;

namespace UnityKits.Pathfinding.AStar
{
    public sealed class PathfindingHost : MonoBehaviour
    {
        [SerializeField]
        private NavigationVolumeAsset? _volumeAsset;

        [SerializeField]
        private PathfindingSettings _settings = new();

        [SerializeField]
        private bool _autoTick = true;

        private PathfindingWorld? _world;
        private ILogger<PathfindingWorld>? _logger;

        public NavigationVolumeAsset? VolumeAsset
        {
            get => _volumeAsset;
            set => _volumeAsset = value;
        }

        public PathfindingSettings Settings => _settings;

        public PathfindingWorld World
        {
            get
            {
                EnsureInitialized();
                return _world!;
            }
        }

        public bool HasWorld => _world is not null;

        public void Construct(ILogger<PathfindingWorld>? logger)
        {
            _logger = logger;
            _world?.Construct(logger);
        }

        public void InitializeFromAsset(NavigationVolumeAsset? asset)
        {
            _volumeAsset = asset;
            _world?.Dispose();
            _world = PathfindingWorld.FromAsset(_volumeAsset).WithSettings(_settings).WithLogger(_logger).Build();
        }

        private void EnsureInitialized()
        {
            if (_world is not null)
            {
                return;
            }

            _world = PathfindingWorld.FromAsset(_volumeAsset).WithSettings(_settings).WithLogger(_logger).Build();
        }

        private void Awake() => EnsureInitialized();

        private void Update()
        {
            if (_autoTick && _world is not null)
            {
                _world.Tick();
            }
        }

        private void FixedUpdate()
        {
            if (!_autoTick || _world is null)
            {
                return;
            }

            if (_world.PendingRequestCount > 0)
            {
                _world.Tick();
            }

            if (_world.Avoidance.ActiveAgentCount > 0)
            {
                _world.StepAvoidance(Time.fixedDeltaTime);
            }
        }

        private void OnDestroy()
        {
            _world?.Dispose();
            _world = null;
        }
    }
}
