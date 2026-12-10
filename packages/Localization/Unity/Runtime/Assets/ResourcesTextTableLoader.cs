using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Localization
{
    public sealed class ResourcesTextTableLoader : ITextTableLoader
    {
        private readonly string _basePath;

        public ResourcesTextTableLoader(string basePath = "Localization")
        {
            _basePath = string.IsNullOrWhiteSpace(basePath) ? string.Empty : basePath.Trim().Trim('/');
        }

        public ValueTask<TextSourceTable?> LoadSourceTableAsync(
            string tableId,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(tableId))
            {
                return new ValueTask<TextSourceTable?>((TextSourceTable?)null);
            }

            var path = BuildPath(tableId);
            var asset = Resources.Load<TextSourceTable>(path);
            return new ValueTask<TextSourceTable?>(asset);
        }

        public ValueTask<TextTranslationTable?> LoadTranslationTableAsync(
            string tableId,
            LocaleCode locale,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(tableId) || locale.IsEmpty)
            {
                return new ValueTask<TextTranslationTable?>((TextTranslationTable?)null);
            }

            var nestedPath = BuildPath($"{tableId}/{locale.Value}");
            var asset = Resources.Load<TextTranslationTable>(nestedPath);
            if (asset == null)
            {
                var flatPath = BuildPath($"{tableId}.{locale.Value}");
                asset = Resources.Load<TextTranslationTable>(flatPath);
            }

            return new ValueTask<TextTranslationTable?>(asset);
        }

        public void ReleaseTable(string tableId, LocaleCode? locale = null) { }

        private string BuildPath(string relativePath)
        {
            return string.IsNullOrEmpty(_basePath) ? relativePath : $"{_basePath}/{relativePath}";
        }
    }
}
