using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Localization
{
    public sealed partial class LocalizationService : ILocalizer, IDisposable
    {
        private sealed class TableSlot
        {
            public TableSlot(
                int generation,
                TextTableData? sourceData,
                Dictionary<LocaleCode, TextTableData> translations
            )
            {
                Generation = generation;
                SourceData = sourceData;
                Translations = translations;
                RefCount = 1;
            }

            public int Generation { get; }

            public int RefCount { get; set; }

            public TextTableData? SourceData { get; }

            public Dictionary<LocaleCode, TextTableData> Translations { get; set; }
        }

        private readonly ITextTableDataLoader _loader;
        private readonly bool _ownsLoader;
        private readonly IMessageFormatter _baseFormatter;
        private readonly PseudoLocalizationFormatter _pseudoFormatter;
        private readonly MissingKeyBehavior _missingKeyBehavior;
        private readonly bool _logMissingKeyWarning;
        private readonly Action<string> _logWarning;
        private readonly Action<string, Exception?> _logError;
        private readonly LocaleCode _fallbackLocale;
        private readonly List<LocaleCode> _supportedLocales;
        private readonly Dictionary<LocaleCode, LocaleCode> _explicitFallbacks;
        private readonly Dictionary<LocaleCode, string> _localeFontIds;
        private readonly string _defaultFontId;

        private readonly SemaphoreSlim _operationGate = new(1, 1);
        private readonly object _stateLock = new();
        private readonly Dictionary<string, TableSlot> _slots = new(StringComparer.Ordinal);
        private readonly HashSet<TextKey> _missingKeys = new();
        private readonly Dictionary<LocaleCode, (bool Found, ResolvedFontId Font)> _fontIdCache = new();

        private LocaleCode _currentLocale;
        private IReadOnlyList<LocaleCode> _currentFallbackChain;
        private bool _isPseudoLocalizationEnabled;
        private int _nextGeneration;
        private volatile bool _disposed;

        internal LocalizationService(
            LocalizationOptions options,
            ITextTableDataLoader loader,
            bool ownsLoader,
            IMessageFormatter formatter,
            bool pseudoLocalizationEnabled,
            LocaleCode initialLocale,
            Action<string> logWarning,
            Action<string, Exception?> logError
        )
        {
            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _ownsLoader = ownsLoader;
            _baseFormatter = formatter ?? throw new ArgumentNullException(nameof(formatter));
            _pseudoFormatter = new PseudoLocalizationFormatter(_baseFormatter);
            _logWarning = logWarning ?? throw new ArgumentNullException(nameof(logWarning));
            _logError = logError ?? throw new ArgumentNullException(nameof(logError));
            _missingKeyBehavior = options.MissingKeyBehavior;
            _logMissingKeyWarning = options.LogMissingKeyWarning;
            _isPseudoLocalizationEnabled = pseudoLocalizationEnabled;

            _supportedLocales = new List<LocaleCode>();
            _explicitFallbacks = new Dictionary<LocaleCode, LocaleCode>();
            for (var i = 0; i < options.SupportedLocales.Count; i++)
            {
                var def = options.SupportedLocales[i];
                if (def is null || !LocaleCode.TryParse(def.Code, out var code))
                {
                    continue;
                }

                if (!_supportedLocales.Contains(code))
                {
                    _supportedLocales.Add(code);
                }

                if (LocaleCode.TryParse(def.ExplicitFallbackCode, out var explicitFallback) && explicitFallback != code)
                {
                    _explicitFallbacks[code] = explicitFallback;
                }
            }

            if (!LocaleCode.TryParse(options.FallbackLocale, out _fallbackLocale))
            {
                _fallbackLocale = LocaleCode.Empty;
            }
            if (!initialLocale.IsEmpty)
            {
                _currentLocale = initialLocale;
            }
            else if (LocaleCode.TryParse(options.DefaultLocale, out var defaultLocale))
            {
                _currentLocale = defaultLocale;
            }
            else if (_supportedLocales.Count > 0)
            {
                _currentLocale = _supportedLocales[0];
            }
            else if (!_fallbackLocale.IsEmpty)
            {
                _currentLocale = _fallbackLocale;
            }
            else
            {
                _currentLocale = LocaleCode.Parse("en");
            }

            _localeFontIds = new Dictionary<LocaleCode, string>();
            foreach (var pair in options.LocaleFontIds)
            {
                if (string.IsNullOrEmpty(pair.Value) || !LocaleCode.TryParse(pair.Key, out var fontLocale))
                {
                    continue;
                }

                _localeFontIds[fontLocale] = pair.Value;
            }

            _defaultFontId = options.DefaultFontId ?? string.Empty;
            _currentFallbackChain = BuildFallbackChain(_currentLocale);
        }

        public static LocalizationBuilder Create(LocalizationOptions options)
        {
            return new LocalizationBuilder(options);
        }

        public LocaleCode CurrentLocale
        {
            get
            {
                lock (_stateLock)
                {
                    return _currentLocale;
                }
            }
        }

        public IReadOnlyList<LocaleCode> SupportedLocales => _supportedLocales;

        public bool IsPseudoLocalizationEnabled
        {
            get
            {
                lock (_stateLock)
                {
                    return _isPseudoLocalizationEnabled;
                }
            }
            set
            {
                LocaleCode localeToNotify;
                lock (_stateLock)
                {
                    ThrowIfDisposed();
                    if (_isPseudoLocalizationEnabled == value)
                    {
                        return;
                    }

                    _isPseudoLocalizationEnabled = value;
                    localeToNotify = _currentLocale;
                }

                LocaleChanged?.Invoke(localeToNotify);
            }
        }

        public IReadOnlyCollection<TextKey> RecordedMissingKeys
        {
            get
            {
                lock (_stateLock)
                {
                    return new List<TextKey>(_missingKeys);
                }
            }
        }

        public event Action<LocaleCode>? LocaleChanged;

        public void ClearRecordedMissingKeys()
        {
            lock (_stateLock)
            {
                _missingKeys.Clear();
            }
        }

        public IReadOnlyList<LocaleCode> BuildFallbackChain(LocaleCode locale)
        {
            var chain = new List<LocaleCode>();
            var visited = new HashSet<LocaleCode>();

            AppendChain(locale, chain, visited);
            if (!_fallbackLocale.IsEmpty)
            {
                AppendChain(_fallbackLocale, chain, visited);
            }

            return chain;
        }

        public async ValueTask<TextTableScope> LoadTableAsync(
            string tableId,
            CancellationToken cancellationToken = default
        )
        {
            if (string.IsNullOrWhiteSpace(tableId))
            {
                throw new ArgumentException("Table ID must not be null or whitespace.", nameof(tableId));
            }

            ThrowIfDisposed();

            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(true);
            try
            {
                ThrowIfDisposed();

                IReadOnlyList<LocaleCode> chain;
                lock (_stateLock)
                {
                    ThrowIfDisposed();
                    if (_slots.TryGetValue(tableId, out var existing))
                    {
                        existing.RefCount++;
                        return new TextTableScope(this, tableId, existing.Generation);
                    }

                    chain = _currentFallbackChain;
                }

                Task<TextTableData?>? sourceTask = null;
                var translationTasks = new List<(LocaleCode Locale, Task<TextTableData?> Task)>(chain.Count);

                try
                {
                    sourceTask = _loader.LoadSourceTableAsync(tableId, cancellationToken).AsTask();
                    for (var i = 0; i < chain.Count; i++)
                    {
                        var targetLocale = chain[i];
                        translationTasks.Add(
                            (
                                targetLocale,
                                _loader.LoadTranslationTableAsync(tableId, targetLocale, cancellationToken).AsTask()
                            )
                        );
                    }

                    var allTasks = new List<Task>(translationTasks.Count + 1) { sourceTask };
                    for (var i = 0; i < translationTasks.Count; i++)
                    {
                        allTasks.Add(translationTasks[i].Task);
                    }

                    await Task.WhenAll(allTasks).ConfigureAwait(true);

                    var loadedTranslations = new Dictionary<LocaleCode, TextTableData>();
                    for (var i = 0; i < translationTasks.Count; i++)
                    {
                        var tableData = translationTasks[i].Task.Result;
                        if (tableData is not null)
                        {
                            loadedTranslations[translationTasks[i].Locale] = tableData;
                        }
                    }

                    var sourceData = sourceTask.Result;

                    lock (_stateLock)
                    {
                        ThrowIfDisposed();
                        var generation = ++_nextGeneration;
                        _slots[tableId] = new TableSlot(generation, sourceData, loadedTranslations);
                        return new TextTableScope(this, tableId, generation);
                    }
                }
                catch
                {
                    await ReleaseStartedLoadTasksAsync(tableId, sourceTask, translationTasks).ConfigureAwait(true);
                    throw;
                }
            }
            finally
            {
                _operationGate.Release();
            }
        }

        public async ValueTask SetLocaleAsync(LocaleCode locale, CancellationToken cancellationToken = default)
        {
            if (locale.IsEmpty)
            {
                throw new ArgumentException("Locale must not be empty.", nameof(locale));
            }

            ThrowIfDisposed();

            LocaleCode? notifiedLocale = null;

            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(true);
            try
            {
                ThrowIfDisposed();

                List<(string TableId, TableSlot Slot)> activeSlots;
                lock (_stateLock)
                {
                    ThrowIfDisposed();
                    if (_currentLocale == locale)
                    {
                        return;
                    }

                    activeSlots = new List<(string, TableSlot)>(_slots.Count);
                    foreach (var pair in _slots)
                    {
                        activeSlots.Add((pair.Key, pair.Value));
                    }
                }

                var newChain = BuildFallbackChain(locale);
                var newChainSet = new HashSet<LocaleCode>(newChain);
                var pendingLoads = new List<(string TableId, LocaleCode Locale, Task<TextTableData?> Task)>();
                var newlyLoaded = new Dictionary<(string TableId, LocaleCode Locale), TextTableData>();
                var toRelease = new List<(string TableId, LocaleCode Locale)>();

                try
                {
                    for (var i = 0; i < activeSlots.Count; i++)
                    {
                        var (tableId, slot) = activeSlots[i];
                        for (var j = 0; j < newChain.Count; j++)
                        {
                            var targetLocale = newChain[j];
                            if (!slot.Translations.ContainsKey(targetLocale))
                            {
                                pendingLoads.Add(
                                    (
                                        tableId,
                                        targetLocale,
                                        _loader
                                            .LoadTranslationTableAsync(tableId, targetLocale, cancellationToken)
                                            .AsTask()
                                    )
                                );
                            }
                        }
                    }

                    if (pendingLoads.Count > 0)
                    {
                        var tasks = new Task[pendingLoads.Count];
                        for (var i = 0; i < pendingLoads.Count; i++)
                        {
                            tasks[i] = pendingLoads[i].Task;
                        }

                        await Task.WhenAll(tasks).ConfigureAwait(true);

                        for (var i = 0; i < pendingLoads.Count; i++)
                        {
                            var item = pendingLoads[i];
                            var tableData = item.Task.Result;
                            if (tableData is not null)
                            {
                                newlyLoaded[(item.TableId, item.Locale)] = tableData;
                            }
                        }
                    }

                    lock (_stateLock)
                    {
                        ThrowIfDisposed();

                        for (var i = 0; i < activeSlots.Count; i++)
                        {
                            var (tableId, slot) = activeSlots[i];
                            if (
                                !_slots.TryGetValue(tableId, out var currentSlot) || !ReferenceEquals(currentSlot, slot)
                            )
                            {
                                for (var j = 0; j < newChain.Count; j++)
                                {
                                    var orphanLocale = newChain[j];
                                    if (newlyLoaded.ContainsKey((tableId, orphanLocale)))
                                    {
                                        toRelease.Add((tableId, orphanLocale));
                                    }
                                }

                                continue;
                            }

                            var updatedTranslations = new Dictionary<LocaleCode, TextTableData>();
                            for (var j = 0; j < newChain.Count; j++)
                            {
                                var targetLocale = newChain[j];
                                if (slot.Translations.TryGetValue(targetLocale, out var existingData))
                                {
                                    updatedTranslations[targetLocale] = existingData;
                                }
                                else if (newlyLoaded.TryGetValue((tableId, targetLocale), out var newData))
                                {
                                    updatedTranslations[targetLocale] = newData;
                                }
                            }

                            foreach (var oldLocale in slot.Translations.Keys)
                            {
                                if (!newChainSet.Contains(oldLocale))
                                {
                                    toRelease.Add((tableId, oldLocale));
                                }
                            }

                            slot.Translations = updatedTranslations;
                        }

                        _currentLocale = locale;
                        _currentFallbackChain = newChain;
                        notifiedLocale = locale;
                    }
                }
                catch
                {
                    await ReleasePendingTranslationsAsync(pendingLoads).ConfigureAwait(true);
                    throw;
                }

                for (var i = 0; i < toRelease.Count; i++)
                {
                    _loader.ReleaseTable(toRelease[i].TableId, toRelease[i].Locale);
                }
            }
            finally
            {
                _operationGate.Release();
            }

            if (notifiedLocale.HasValue)
            {
                LocaleChanged?.Invoke(notifiedLocale.Value);
            }
        }

        public bool IsTableLoaded(string tableId)
        {
            if (string.IsNullOrWhiteSpace(tableId))
            {
                return false;
            }

            lock (_stateLock)
            {
                return _slots.ContainsKey(tableId);
            }
        }

        public IReadOnlyList<string> GetLoadedTableIds()
        {
            lock (_stateLock)
            {
                var ids = new List<string>(_slots.Keys);
                ids.Sort(StringComparer.Ordinal);
                return ids;
            }
        }

        public string Get(TextKey key)
        {
            return FormatInternal(key, TextArgs.Empty, hasArgs: false);
        }

        public bool TryGet(TextKey key, out string value)
        {
            if (key.IsEmpty)
            {
                value = string.Empty;
                return false;
            }

            if (
                !TryResolvePattern(
                    key,
                    out var pattern,
                    out var needsFormatting,
                    out var resolvedLocale,
                    out var pseudo
                )
            )
            {
                value = string.Empty;
                return false;
            }

            value = ApplyFormatting(resolvedLocale, pattern, TextArgs.Empty, needsFormatting, pseudo, hasArgs: false);
            return true;
        }

        public string Format(TextKey key, IReadOnlyDictionary<string, object?> args)
        {
            return FormatInternal(key, args ?? TextArgs.Empty, hasArgs: true);
        }

        public string Format(TextKey key, (string Key, object? Value) arg1)
        {
            return FormatInternal(key, TextArgs.From(arg1), hasArgs: true);
        }

        public string Format(TextKey key, (string Key, object? Value) arg1, (string Key, object? Value) arg2)
        {
            return FormatInternal(key, TextArgs.From(arg1, arg2), hasArgs: true);
        }

        public string Format(
            TextKey key,
            (string Key, object? Value) arg1,
            (string Key, object? Value) arg2,
            (string Key, object? Value) arg3
        )
        {
            return FormatInternal(key, TextArgs.From(arg1, arg2, arg3), hasArgs: true);
        }

        public string Format(
            TextKey key,
            (string Key, object? Value) arg1,
            (string Key, object? Value) arg2,
            (string Key, object? Value) arg3,
            (string Key, object? Value) arg4
        )
        {
            return FormatInternal(key, TextArgs.From(arg1, arg2, arg3, arg4), hasArgs: true);
        }

        public bool TryGetFontId(out ResolvedFontId font)
        {
            return TryGetFontId(CurrentLocale, out font);
        }

        public bool TryGetFontId(LocaleCode locale, out ResolvedFontId font)
        {
            lock (_stateLock)
            {
                if (_fontIdCache.TryGetValue(locale, out var cached))
                {
                    font = cached.Font;
                    return cached.Found;
                }
            }

            var resolved = ResolveFontIdUncached(locale);
            lock (_stateLock)
            {
                _fontIdCache[locale] = resolved;
            }

            font = resolved.Font;
            return resolved.Found;
        }

        public void Dispose()
        {
            List<(string TableId, List<LocaleCode> Locales, bool HasSource)> toRelease;
            lock (_stateLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                toRelease = new List<(string, List<LocaleCode>, bool)>(_slots.Count);
                foreach (var pair in _slots)
                {
                    toRelease.Add(
                        (
                            pair.Key,
                            new List<LocaleCode>(pair.Value.Translations.Keys),
                            pair.Value.SourceData is not null
                        )
                    );
                }

                _slots.Clear();
            }

            for (var i = 0; i < toRelease.Count; i++)
            {
                var item = toRelease[i];
                for (var j = 0; j < item.Locales.Count; j++)
                {
                    _loader.ReleaseTable(item.TableId, item.Locales[j]);
                }

                if (item.HasSource)
                {
                    _loader.ReleaseTable(item.TableId, null);
                }
            }

            if (_ownsLoader && _loader is IDisposable disposableLoader)
            {
                disposableLoader.Dispose();
            }

            LocaleChanged = null;
            // _operationGate は待機中非同期操作の finally.Release() との競合で ObjectDisposedException を防ぐため明示破棄しない（WaitHandle 未参照のため非マネージド資源なし）
        }

        internal void ReleaseScope(string tableId, int generation)
        {
            List<LocaleCode>? localesToRelease = null;
            var releaseSource = false;

            lock (_stateLock)
            {
                if (_disposed || !_slots.TryGetValue(tableId, out var slot) || slot.Generation != generation)
                {
                    return;
                }

                slot.RefCount--;
                if (slot.RefCount > 0)
                {
                    return;
                }

                _slots.Remove(tableId);
                localesToRelease = new List<LocaleCode>(slot.Translations.Keys);
                releaseSource = slot.SourceData is not null;
            }

            if (localesToRelease is not null)
            {
                for (var i = 0; i < localesToRelease.Count; i++)
                {
                    _loader.ReleaseTable(tableId, localesToRelease[i]);
                }
            }

            if (releaseSource)
            {
                _loader.ReleaseTable(tableId, null);
            }
        }

        private async ValueTask ReleaseStartedLoadTasksAsync(
            string tableId,
            Task<TextTableData?>? sourceTask,
            List<(LocaleCode Locale, Task<TextTableData?> Task)> translationTasks
        )
        {
            var pending = new List<Task>(translationTasks.Count + 1);
            if (sourceTask is not null && !sourceTask.IsCompleted)
            {
                pending.Add(sourceTask);
            }

            for (var i = 0; i < translationTasks.Count; i++)
            {
                if (!translationTasks[i].Task.IsCompleted)
                {
                    pending.Add(translationTasks[i].Task);
                }
            }

            if (pending.Count > 0)
            {
                try
                {
                    await Task.WhenAll(pending).ConfigureAwait(true);
                }
                catch
                {
                    // 元の例外を優先するためクリーンアップ待機中の例外は握りつぶす
                }
            }

            for (var i = 0; i < translationTasks.Count; i++)
            {
                var item = translationTasks[i];
                if (item.Task.IsCompletedSuccessfully && item.Task.Result is not null)
                {
                    _loader.ReleaseTable(tableId, item.Locale);
                }
            }

            if (sourceTask is not null && sourceTask.IsCompletedSuccessfully && sourceTask.Result is not null)
            {
                _loader.ReleaseTable(tableId, null);
            }
        }

        private async ValueTask ReleasePendingTranslationsAsync(
            List<(string TableId, LocaleCode Locale, Task<TextTableData?> Task)> pendingLoads
        )
        {
            var incomplete = new List<Task>();
            for (var i = 0; i < pendingLoads.Count; i++)
            {
                if (!pendingLoads[i].Task.IsCompleted)
                {
                    incomplete.Add(pendingLoads[i].Task);
                }
            }

            if (incomplete.Count > 0)
            {
                try
                {
                    await Task.WhenAll(incomplete).ConfigureAwait(true);
                }
                catch
                {
                    // 元の例外を優先するためクリーンアップ待機中の例外は握りつぶす
                }
            }

            for (var i = 0; i < pendingLoads.Count; i++)
            {
                var item = pendingLoads[i];
                if (item.Task.IsCompletedSuccessfully && item.Task.Result is not null)
                {
                    _loader.ReleaseTable(item.TableId, item.Locale);
                }
            }
        }

        private (bool Found, ResolvedFontId Font) ResolveFontIdUncached(LocaleCode locale)
        {
            var chain = BuildFallbackChain(locale);
            for (var i = 0; i < chain.Count; i++)
            {
                var candidate = chain[i];
                if (_localeFontIds.TryGetValue(candidate, out var fontId) && !string.IsNullOrEmpty(fontId))
                {
                    return (true, new ResolvedFontId(candidate, fontId));
                }
            }

            if (!string.IsNullOrEmpty(_defaultFontId))
            {
                return (true, new ResolvedFontId(LocaleCode.Empty, _defaultFontId));
            }

            return (false, default);
        }

        private string FormatInternal(TextKey key, IReadOnlyDictionary<string, object?> args, bool hasArgs)
        {
            if (key.IsEmpty)
            {
                return string.Empty;
            }

            if (
                TryResolvePattern(key, out var pattern, out var needsFormatting, out var resolvedLocale, out var pseudo)
            )
            {
                return ApplyFormatting(resolvedLocale, pattern, args, needsFormatting, pseudo, hasArgs);
            }

            return HandleMissingKey(key);
        }

        private bool TryResolvePattern(
            TextKey key,
            out string pattern,
            out bool needsFormatting,
            out LocaleCode resolvedLocale,
            out bool pseudo
        )
        {
            lock (_stateLock)
            {
                pseudo = _isPseudoLocalizationEnabled;
                resolvedLocale = _currentLocale;

                if (!_slots.TryGetValue(key.TableId, out var slot))
                {
                    pattern = string.Empty;
                    needsFormatting = false;
                    return false;
                }

                for (var i = 0; i < _currentFallbackChain.Count; i++)
                {
                    var candidateLocale = _currentFallbackChain[i];
                    if (
                        slot.Translations.TryGetValue(candidateLocale, out var tableData)
                        && tableData.TryGet(key.Key, out pattern, out needsFormatting)
                    )
                    {
                        resolvedLocale = candidateLocale;
                        return true;
                    }

                    if (
                        slot.SourceData is not null
                        && slot.SourceData.Locale == candidateLocale
                        && slot.SourceData.TryGet(key.Key, out pattern, out needsFormatting)
                    )
                    {
                        resolvedLocale = candidateLocale;
                        return true;
                    }
                }

                if (
                    _missingKeyBehavior == MissingKeyBehavior.FallbackToSource
                    && slot.SourceData is not null
                    && slot.SourceData.TryGet(key.Key, out pattern, out needsFormatting)
                )
                {
                    resolvedLocale = !slot.SourceData.Locale.IsEmpty ? slot.SourceData.Locale : _currentLocale;
                    return true;
                }

                pattern = string.Empty;
                needsFormatting = false;
                return false;
            }
        }

        private string ApplyFormatting(
            LocaleCode locale,
            string pattern,
            IReadOnlyDictionary<string, object?> args,
            bool needsFormatting,
            bool pseudo,
            bool hasArgs
        )
        {
            if (!hasArgs && !needsFormatting)
            {
                return pseudo ? PseudoLocalizationFormatter.Pseudolocalize(pattern) : pattern;
            }

            var formatter = pseudo ? (IMessageFormatter)_pseudoFormatter : _baseFormatter;
            try
            {
                return formatter.Format(locale, pattern, args);
            }
            catch (Exception ex)
            {
                _logError($"[UnityKits.Localization] Formatting failed for locale '{locale}': {ex.Message}", ex);
                return pattern;
            }
        }

        private string HandleMissingKey(TextKey key)
        {
            bool isNewlyRecorded;
            bool tableLoaded;
            lock (_stateLock)
            {
                isNewlyRecorded = _missingKeys.Add(key);
                tableLoaded = _slots.ContainsKey(key.TableId);
            }

            if (_logMissingKeyWarning && isNewlyRecorded)
            {
                var reason = tableLoaded ? "missing key" : "table not loaded";
                _logWarning(
                    $"[UnityKits.Localization] Failed to resolve '{key}' for locale '{CurrentLocale}' ({reason})."
                );
            }

            return _missingKeyBehavior switch
            {
                MissingKeyBehavior.ReturnKey => key.Key,
                MissingKeyBehavior.ReturnBracketedKey => $"[{key.TableId}.{key.Key}]",
                _ => $"[{key.TableId}.{key.Key}]",
            };
        }

        private void AppendChain(LocaleCode start, List<LocaleCode> chain, HashSet<LocaleCode> visited)
        {
            var current = start;
            while (!current.IsEmpty)
            {
                if (visited.Add(current))
                {
                    chain.Add(current);
                }

                if (_explicitFallbacks.TryGetValue(current, out var explicitNext) && !visited.Contains(explicitNext))
                {
                    current = explicitNext;
                    continue;
                }

                if (!current.TryGetParent(out current))
                {
                    break;
                }
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(LocalizationService));
            }
        }
    }
}
