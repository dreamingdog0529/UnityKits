using System;
using Microsoft.Extensions.Logging;
using UnityEngine;

namespace UnityKits.Pathfinding.AStar
{
    public sealed class PathfindingWorldBuilder
    {
        private readonly NavigationVolumeAsset? _asset;
        private readonly Bounds? _emptyBounds;
        private readonly float _voxelSize;
        private PathfindingSettings? _settings;
        private ILogger<PathfindingWorld>? _logger;

        internal PathfindingWorldBuilder(NavigationVolumeAsset? asset)
        {
            _asset = asset;
        }

        internal PathfindingWorldBuilder(Bounds emptyBounds, float voxelSize)
        {
            _emptyBounds = emptyBounds;
            _voxelSize = voxelSize;
        }

        public PathfindingWorldBuilder WithSettings(PathfindingSettings? settings)
        {
            _settings = settings;
            return this;
        }

        public PathfindingWorldBuilder ConfigureSettings(Action<PathfindingSettings> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _settings ??= new PathfindingSettings();
            configure(_settings);
            return this;
        }

        public PathfindingWorldBuilder WithLogger(ILogger<PathfindingWorld>? logger)
        {
            _logger = logger;
            return this;
        }

        public PathfindingWorld Build()
        {
            var world = _emptyBounds.HasValue
                ? new PathfindingWorld(_emptyBounds.Value, _voxelSize, _settings)
                : new PathfindingWorld(_asset, _settings);
            if (_logger is not null)
            {
                world.Construct(_logger);
            }

            return world;
        }
    }
}
