using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.AssetLoading;

namespace UnityKits.Localization.AssetLoading
{
    public sealed class AssetLoadingTextTableLoader : ITextTableLoader, IDisposable
    {
        public const string DefaultSourceAddressTemplate = "Localization/{TableId}";
        public const string DefaultTranslationAddressTemplate = "Localization/{TableId}/{Locale}";

        private readonly IAssetLoader _assetLoader;
        private readonly string _sourceAddressTemplate;
        private readonly string _translationAddressTemplate;
        private readonly Func<Exception, bool> _isMissingAssetException;
        private readonly object _gate = new();
        private readonly Dictionary<string, AssetLease<TextSourceTable>> _sourceLeases = new(StringComparer.Ordinal);
        private readonly Dictionary<
            (string TableId, LocaleCode Locale),
            AssetLease<TextTranslationTable>
        > _translationLeases = new();
        private bool _disposed;

        public AssetLoadingTextTableLoader(
            IAssetLoader assetLoader,
            string sourceAddressTemplate = DefaultSourceAddressTemplate,
            string translationAddressTemplate = DefaultTranslationAddressTemplate,
            Func<Exception, bool>? isMissingAssetException = null
        )
        {
            _assetLoader = assetLoader ?? throw new ArgumentNullException(nameof(assetLoader));
            if (string.IsNullOrWhiteSpace(sourceAddressTemplate))
            {
                throw new ArgumentException(
                    "Source address template must not be empty or whitespace.",
                    nameof(sourceAddressTemplate)
                );
            }

            if (string.IsNullOrWhiteSpace(translationAddressTemplate))
            {
                throw new ArgumentException(
                    "Translation address template must not be empty or whitespace.",
                    nameof(translationAddressTemplate)
                );
            }

            _sourceAddressTemplate = sourceAddressTemplate;
            _translationAddressTemplate = translationAddressTemplate;
            _isMissingAssetException = isMissingAssetException ?? DefaultIsMissingAssetException;
        }

        public async ValueTask<TextSourceTable?> LoadSourceTableAsync(
            string tableId,
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(tableId))
            {
                return null;
            }

            var address = ResolveSourceAddress(tableId);
            AssetLease<TextSourceTable> lease;
            try
            {
                lease = await _assetLoader.LoadAsync<TextSourceTable>(address, cancellationToken).ConfigureAwait(true);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && _isMissingAssetException(ex))
            {
                return null;
            }

            AssetLease<TextSourceTable>? replacedLease = null;
            var disposedDuringLoad = false;

            lock (_gate)
            {
                if (_disposed)
                {
                    disposedDuringLoad = true;
                }
                else
                {
                    if (_sourceLeases.TryGetValue(tableId, out var existing))
                    {
                        replacedLease = existing;
                    }

                    _sourceLeases[tableId] = lease;
                }
            }

            if (disposedDuringLoad)
            {
                lease.Dispose();
                throw new ObjectDisposedException(nameof(AssetLoadingTextTableLoader));
            }

            replacedLease?.Dispose();
            return lease.Asset;
        }

        public async ValueTask<TextTranslationTable?> LoadTranslationTableAsync(
            string tableId,
            LocaleCode locale,
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(tableId) || locale.IsEmpty)
            {
                return null;
            }

            var address = ResolveTranslationAddress(tableId, locale);
            AssetLease<TextTranslationTable> lease;
            try
            {
                lease = await _assetLoader
                    .LoadAsync<TextTranslationTable>(address, cancellationToken)
                    .ConfigureAwait(true);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && _isMissingAssetException(ex))
            {
                return null;
            }

            AssetLease<TextTranslationTable>? replacedLease = null;
            var disposedDuringLoad = false;
            var key = (tableId, locale);

            lock (_gate)
            {
                if (_disposed)
                {
                    disposedDuringLoad = true;
                }
                else
                {
                    if (_translationLeases.TryGetValue(key, out var existing))
                    {
                        replacedLease = existing;
                    }

                    _translationLeases[key] = lease;
                }
            }

            if (disposedDuringLoad)
            {
                lease.Dispose();
                throw new ObjectDisposedException(nameof(AssetLoadingTextTableLoader));
            }

            replacedLease?.Dispose();
            return lease.Asset;
        }

        private static bool DefaultIsMissingAssetException(Exception ex)
        {
            if (ex is KeyNotFoundException)
            {
                return true;
            }

            var typeName = ex.GetType().Name;
            if (string.Equals(typeName, "InvalidKeyException", StringComparison.Ordinal))
            {
                return true;
            }

            return ex.InnerException is not null && DefaultIsMissingAssetException(ex.InnerException);
        }

        public void ReleaseTable(string tableId, LocaleCode? locale = null)
        {
            if (string.IsNullOrWhiteSpace(tableId))
            {
                return;
            }

            IDisposable? leaseToDispose = null;
            lock (_gate)
            {
                if (locale.HasValue)
                {
                    var key = (tableId, locale.Value);
                    if (_translationLeases.TryGetValue(key, out var translationLease))
                    {
                        _translationLeases.Remove(key);
                        leaseToDispose = translationLease;
                    }
                }
                else if (_sourceLeases.TryGetValue(tableId, out var sourceLease))
                {
                    _sourceLeases.Remove(tableId);
                    leaseToDispose = sourceLease;
                }
            }

            leaseToDispose?.Dispose();
        }

        public void Dispose()
        {
            List<IDisposable>? leasesToDispose = null;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                var count = _sourceLeases.Count + _translationLeases.Count;
                if (count > 0)
                {
                    leasesToDispose = new List<IDisposable>(count);
                    foreach (var lease in _sourceLeases.Values)
                    {
                        leasesToDispose.Add(lease);
                    }

                    foreach (var lease in _translationLeases.Values)
                    {
                        leasesToDispose.Add(lease);
                    }

                    _sourceLeases.Clear();
                    _translationLeases.Clear();
                }
            }

            if (leasesToDispose is null)
            {
                return;
            }

            for (var i = 0; i < leasesToDispose.Count; i++)
            {
                leasesToDispose[i].Dispose();
            }
        }

        private string ResolveSourceAddress(string tableId)
        {
            return _sourceAddressTemplate.Replace("{TableId}", tableId, StringComparison.Ordinal);
        }

        private string ResolveTranslationAddress(string tableId, LocaleCode locale)
        {
            return _translationAddressTemplate
                .Replace("{TableId}", tableId, StringComparison.Ordinal)
                .Replace("{Locale}", locale.Value, StringComparison.Ordinal);
        }

        private void ThrowIfDisposed()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(AssetLoadingTextTableLoader));
                }
            }
        }
    }
}
