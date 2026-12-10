using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace UnityKits.Localization.Godot
{
    /// <summary>
    /// Godot の <c>res://</c>（PCK 内を含む）および <c>user://</c> から JSON ローカライズテーブルを読み込む <see cref="ITextTableDataLoader"/> 実装です。
    /// </summary>
    /// <remarks>
    /// Godot 標準の <see cref="TranslationServer"/> には一切登録・同期せず、Pure C# の <see cref="LocalizationService"/> を唯一の真実として扱います。
    /// 複数ベースパスを指定した場合は先頭から順に探索し、最初に見つかったファイルを採用します（例: <c>user://</c> 優先 → <c>res://</c> フォールバック）。
    /// </remarks>
    public sealed class GodotJsonTextTableLoader : ITextTableDataLoader
    {
        private const string ResScheme = "res://";
        private const string UserScheme = "user://";

        private static readonly JsonDocumentOptions _jsonDocumentOptions = new()
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        };

        private readonly string[] _basePaths;

        /// <summary>
        /// 単一のベースパスを指定してローダーを生成します。
        /// </summary>
        /// <param name="basePath">JSON テーブルを探索する <c>res://</c> または <c>user://</c> ベースパス。</param>
        /// <exception cref="ArgumentException">ベースパスが空、不正なスキーム、またはパストラバーサルを含む場合。</exception>
        public GodotJsonTextTableLoader(string basePath)
            : this(new[] { basePath }) { }

        /// <summary>
        /// 優先順位付きの複数ベースパスを指定してローダーを生成します。
        /// </summary>
        /// <param name="basePaths">優先順に探索する <c>res://</c> または <c>user://</c> ベースパス群。</param>
        /// <exception cref="ArgumentNullException"><paramref name="basePaths"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="basePaths"/> が空、またはいずれかのベースパスが不正な場合。</exception>
        public GodotJsonTextTableLoader(params string[] basePaths)
        {
            ArgumentNullException.ThrowIfNull(basePaths);
            if (basePaths.Length == 0)
            {
                throw new ArgumentException("At least one base path must be specified.", nameof(basePaths));
            }

            _basePaths = new string[basePaths.Length];
            for (var i = 0; i < basePaths.Length; i++)
            {
                _basePaths[i] = ValidateAndNormalizeBasePath(basePaths[i], nameof(basePaths));
            }
        }

        /// <summary>
        /// 正規化済みの探索ベースパス一覧を優先順に取得します。
        /// </summary>
        public IReadOnlyList<string> BasePaths => _basePaths;

        /// <inheritdoc />
        public ValueTask<TextTableData?> LoadSourceTableAsync(
            string tableId,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var normalizedTableId = ValidateTableId(tableId);

            for (var i = 0; i < _basePaths.Length; i++)
            {
                var path = CombinePath(_basePaths[i], $"{normalizedTableId}.json");
                if (TryReadJsonBytes(path, out var jsonBytes))
                {
                    var table = ParseTable(normalizedTableId, LocaleCode.Empty, jsonBytes, isSourceTable: true);
                    return new ValueTask<TextTableData?>(table);
                }
            }

            return new ValueTask<TextTableData?>((TextTableData?)null);
        }

        /// <inheritdoc />
        public ValueTask<TextTableData?> LoadTranslationTableAsync(
            string tableId,
            LocaleCode locale,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var normalizedTableId = ValidateTableId(tableId);
            if (locale.IsEmpty)
            {
                return new ValueTask<TextTableData?>((TextTableData?)null);
            }

            var localeValue = locale.Value;
            for (var i = 0; i < _basePaths.Length; i++)
            {
                var basePath = _basePaths[i];
                var dotPath = CombinePath(basePath, $"{normalizedTableId}.{localeValue}.json");
                if (TryReadJsonBytes(dotPath, out var jsonBytes))
                {
                    var table = ParseTable(normalizedTableId, locale, jsonBytes, isSourceTable: false);
                    return new ValueTask<TextTableData?>(table);
                }

                var nestedPath = CombinePath(basePath, $"{normalizedTableId}/{localeValue}.json");
                if (TryReadJsonBytes(nestedPath, out jsonBytes))
                {
                    var table = ParseTable(normalizedTableId, locale, jsonBytes, isSourceTable: false);
                    return new ValueTask<TextTableData?>(table);
                }
            }

            return new ValueTask<TextTableData?>((TextTableData?)null);
        }

        /// <inheritdoc />
        public void ReleaseTable(string tableId, LocaleCode? locale = null)
        {
            // ファイルハンドルは読み込み完了時に都度解放するため解放処理は不要。
        }

        internal static string ValidateAndNormalizeBasePath(string path, string paramName)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Base path must not be null or whitespace.", paramName);
            }

            RejectControlCharacters(path, paramName);

            string scheme;
            string remainder;
            if (path.StartsWith(ResScheme, StringComparison.Ordinal))
            {
                scheme = ResScheme;
                remainder = path[ResScheme.Length..];
            }
            else if (path.StartsWith(UserScheme, StringComparison.Ordinal))
            {
                scheme = UserScheme;
                remainder = path[UserScheme.Length..];
            }
            else
            {
                throw new ArgumentException(
                    $"Only '{ResScheme}' and '{UserScheme}' schemes are supported: '{path}'.",
                    paramName
                );
            }

            if (remainder.Contains('\\', StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Path must use '/' separators and must not contain '\\': '{path}'.",
                    paramName
                );
            }

            if (remainder.Length == 0)
            {
                return scheme;
            }

            if (remainder.StartsWith('/'))
            {
                throw new ArgumentException($"Path must not start with '/' after scheme: '{path}'.", paramName);
            }

            var trimmed = remainder.TrimEnd('/');
            if (trimmed.Length == 0)
            {
                return scheme;
            }

            var segments = trimmed.Split('/');
            for (var i = 0; i < segments.Length; i++)
            {
                ValidateSegment(segments[i], paramName);
            }

            return scheme + string.Join('/', segments);
        }

        internal static string ValidateGodotResourcePath(string path, string paramName)
        {
            var normalized = ValidateAndNormalizeBasePath(path, paramName);
            if (normalized is ResScheme or UserScheme)
            {
                throw new ArgumentException("Resource path must point to a file, not a scheme root.", paramName);
            }

            return normalized;
        }

        private static string ValidateTableId(string tableId)
        {
            if (string.IsNullOrWhiteSpace(tableId))
            {
                throw new ArgumentException("Table ID must not be null or whitespace.", nameof(tableId));
            }

            RejectControlCharacters(tableId, nameof(tableId));

            if (
                tableId.Contains("://", StringComparison.Ordinal)
                || tableId.Contains('\\', StringComparison.Ordinal)
                || tableId.StartsWith('/')
                || tableId.EndsWith('/')
            )
            {
                throw new ArgumentException($"Invalid table ID: '{tableId}'.", nameof(tableId));
            }

            var segments = tableId.Split('/');
            for (var i = 0; i < segments.Length; i++)
            {
                ValidateSegment(segments[i], nameof(tableId));
            }

            return tableId;
        }

        private static void RejectControlCharacters(string value, string paramName)
        {
            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsControl(value[i]))
                {
                    throw new ArgumentException("Path must not contain control characters.", paramName);
                }
            }
        }

        private static void ValidateSegment(string segment, string paramName)
        {
            if (string.IsNullOrWhiteSpace(segment))
            {
                throw new ArgumentException("Path must not contain empty or whitespace segments.", paramName);
            }

            if (char.IsWhiteSpace(segment[0]) || char.IsWhiteSpace(segment[^1]))
            {
                throw new ArgumentException("Path segment must not have leading or trailing whitespace.", paramName);
            }

            if (segment is "." or "..")
            {
                throw new ArgumentException("Path traversal segments ('.' or '..') are not allowed.", paramName);
            }

            for (var i = 0; i < segment.Length; i++)
            {
                var ch = segment[i];
                if (ch is ':' or '<' or '>' or '"' or '|' or '?' or '*')
                {
                    throw new ArgumentException($"Path segment contains unsupported character '{ch}'.", paramName);
                }
            }
        }

        private static string CombinePath(string normalizedBasePath, string relativePath)
        {
            return normalizedBasePath is ResScheme or UserScheme
                ? normalizedBasePath + relativePath
                : $"{normalizedBasePath}/{relativePath}";
        }

        private static bool TryReadJsonBytes(string path, out byte[] jsonBytes)
        {
            if (!FileAccess.FileExists(path))
            {
                jsonBytes = Array.Empty<byte>();
                return false;
            }

            using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            if (file is null)
            {
                jsonBytes = Array.Empty<byte>();
                return false;
            }

            var length = (long)file.GetLength();
            jsonBytes = length > 0 ? file.GetBuffer(length) : Array.Empty<byte>();
            return true;
        }

        private static TextTableData ParseTable(
            string tableId,
            LocaleCode defaultLocale,
            byte[] jsonBytes,
            bool isSourceTable
        )
        {
            var offset =
                jsonBytes.Length >= 3 && jsonBytes[0] == 0xEF && jsonBytes[1] == 0xBB && jsonBytes[2] == 0xBF ? 3 : 0;
            if (IsAsciiWhitespaceOnly(jsonBytes, offset))
            {
                return TextTableData.FromEntries(tableId, defaultLocale, Array.Empty<KeyValuePair<string, string>>());
            }

            using var document = JsonDocument.Parse(
                new ReadOnlyMemory<byte>(jsonBytes, offset, jsonBytes.Length - offset),
                _jsonDocumentOptions
            );
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException($"Localization table '{tableId}' JSON root must be an object.");
            }

            var hasStructuredEntries =
                TryGetPropertyIgnoreCase(root, "Entries", out var entriesElement)
                && entriesElement.ValueKind is JsonValueKind.Array or JsonValueKind.Object or JsonValueKind.Null;
            var resolvedLocale = defaultLocale;

            if (hasStructuredEntries && isSourceTable)
            {
                resolvedLocale = TryReadLocaleMetadata(root, defaultLocale);
            }

            var entries = new List<KeyValuePair<string, string>>();
            if (hasStructuredEntries)
            {
                ParseEntriesElement(tableId, entriesElement, entries);
            }
            else
            {
                ParseFlatObject(tableId, root, entries);
            }

            return TextTableData.FromEntries(tableId, resolvedLocale, entries, skipEmptyValues: !isSourceTable);
        }

        private static bool IsAsciiWhitespaceOnly(byte[] bytes, int offset)
        {
            for (var i = offset; i < bytes.Length; i++)
            {
                var b = bytes[i];
                if (b is not (0x20 or 0x09 or 0x0A or 0x0D))
                {
                    return false;
                }
            }

            return true;
        }

        private static LocaleCode TryReadLocaleMetadata(JsonElement root, LocaleCode fallback)
        {
            if (
                TryGetStringPropertyIgnoreCase(root, "SourceLocale", out var sourceLocaleText)
                && LocaleCode.TryParse(sourceLocaleText, out var parsedSource)
            )
            {
                return parsedSource;
            }

            if (
                TryGetStringPropertyIgnoreCase(root, "LocaleCode", out var localeCodeText)
                && LocaleCode.TryParse(localeCodeText, out var parsedLocaleCode)
            )
            {
                return parsedLocaleCode;
            }

            if (
                TryGetStringPropertyIgnoreCase(root, "Locale", out var localeText)
                && LocaleCode.TryParse(localeText, out var parsedLocale)
            )
            {
                return parsedLocale;
            }

            return fallback;
        }

        private static void ParseEntriesElement(
            string tableId,
            JsonElement entriesElement,
            List<KeyValuePair<string, string>> destination
        )
        {
            switch (entriesElement.ValueKind)
            {
                case JsonValueKind.Null:
                    return;

                case JsonValueKind.Array:
                    foreach (var item in entriesElement.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Null)
                        {
                            continue;
                        }

                        if (item.ValueKind != JsonValueKind.Object)
                        {
                            throw new JsonException(
                                $"Localization table '{tableId}' Entries array elements must be JSON objects."
                            );
                        }

                        if (!TryGetStringPropertyIgnoreCase(item, "Key", out var key) || string.IsNullOrWhiteSpace(key))
                        {
                            continue;
                        }

                        var text = TryGetStringPropertyIgnoreCase(item, "Text", out var textValue)
                            ? textValue
                            : string.Empty;
                        destination.Add(new KeyValuePair<string, string>(key, text));
                    }

                    return;

                case JsonValueKind.Object:
                    ParseFlatObject(tableId, entriesElement, destination);
                    return;

                default:
                    throw new JsonException(
                        $"Localization table '{tableId}' Entries property must be an array or an object."
                    );
            }
        }

        private static void ParseFlatObject(
            string tableId,
            JsonElement objectElement,
            List<KeyValuePair<string, string>> destination
        )
        {
            foreach (var property in objectElement.EnumerateObject())
            {
                if (string.IsNullOrEmpty(property.Name) || property.Value.ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    throw new JsonException(
                        $"Localization table '{tableId}' entry '{property.Name}' must have a string value."
                    );
                }

                destination.Add(
                    new KeyValuePair<string, string>(property.Name, property.Value.GetString() ?? string.Empty)
                );
            }
        }

        private static bool TryGetPropertyIgnoreCase(JsonElement element, string propertyName, out JsonElement value)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }

            value = default;
            return false;
        }

        private static bool TryGetStringPropertyIgnoreCase(JsonElement element, string propertyName, out string value)
        {
            if (
                TryGetPropertyIgnoreCase(element, propertyName, out var propValue)
                && propValue.ValueKind == JsonValueKind.String
            )
            {
                value = propValue.GetString() ?? string.Empty;
                return true;
            }

            value = string.Empty;
            return false;
        }
    }
}
