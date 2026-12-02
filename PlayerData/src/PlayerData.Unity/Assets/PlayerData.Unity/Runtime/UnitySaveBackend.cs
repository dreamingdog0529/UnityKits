#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.PlayerData.Persistence;

namespace UnityKits.PlayerData.Unity
{
    public sealed class UnitySaveBackend : ISaveBackend
    {
        private readonly ISaveBackend _inner;

        public UnitySaveBackend(ILogger<DirectorySaveBackend> logger, string relativeFolder = "PlayerData", int? slot = null)
        {
            if (string.IsNullOrWhiteSpace(relativeFolder))
                throw new ArgumentException("relativeFolder must be non-empty.", nameof(relativeFolder));

            RootDirectory = Path.Combine(Application.persistentDataPath, relativeFolder);
            Slot = slot;
            _inner = slot is int s ? new SlotSaveBackend(RootDirectory, s, logger) : new DirectorySaveBackend(RootDirectory, logger);
        }

        public string RootDirectory { get; }

        public int? Slot { get; }

        public static UnitySaveBackend Create(ILogger<DirectorySaveBackend> logger, string relativeFolder = "PlayerData", int? slot = null) => new(logger, relativeFolder, slot);

        public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) => _inner.ReadAsync(cancellationToken);

        public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) => _inner.WriteAsync(bundle, cancellationToken);
    }
}
