using System;
using System.Collections.Generic;

namespace UnityKits.Localization.Editor
{
    public enum ValidationIssueSeverity
    {
        Warning,
        Error,
    }

    public enum ValidationIssueKind
    {
        MissingTranslation,
        ExtraTranslationKey,
        DuplicateKey,
        InvalidIcuSyntax,
        PlaceholderMismatch,
        EmptyKey,
        InvalidLocaleCode,
    }

    public sealed class LocalizationValidationIssue
    {
        public LocalizationValidationIssue(
            ValidationIssueSeverity severity,
            ValidationIssueKind kind,
            string tableId,
            string localeCode,
            string key,
            string message
        )
        {
            Severity = severity;
            Kind = kind;
            TableId = tableId;
            LocaleCode = localeCode;
            Key = key;
            Message = message;
        }

        public ValidationIssueSeverity Severity { get; }

        public ValidationIssueKind Kind { get; }

        public string TableId { get; }

        public string LocaleCode { get; }

        public string Key { get; }

        public string Message { get; }

        public override string ToString()
        {
            return $"[{Severity}][{Kind}] ({TableId}/{LocaleCode}) '{Key}': {Message}";
        }
    }

    public sealed class LocalizationValidationReport
    {
        public LocalizationValidationReport(IReadOnlyList<LocalizationValidationIssue> issues)
        {
            Issues = issues ?? Array.Empty<LocalizationValidationIssue>();

            var errors = 0;
            var warnings = 0;
            for (var i = 0; i < Issues.Count; i++)
            {
                if (Issues[i].Severity == ValidationIssueSeverity.Error)
                {
                    errors++;
                }
                else
                {
                    warnings++;
                }
            }

            ErrorCount = errors;
            WarningCount = warnings;
        }

        public IReadOnlyList<LocalizationValidationIssue> Issues { get; }

        public int ErrorCount { get; }

        public int WarningCount { get; }

        public bool HasErrors => ErrorCount > 0;

        public bool HasWarnings => WarningCount > 0;

        public bool IsClean => Issues.Count == 0;
    }

    public static class LocalizationValidator
    {
        public static LocalizationValidationReport Validate(
            TextSourceTable sourceTable,
            IEnumerable<TextTranslationTable>? translationTables = null
        )
        {
            if (sourceTable == null)
            {
                throw new ArgumentNullException(nameof(sourceTable));
            }

            var issues = new List<LocalizationValidationIssue>();
            ValidateSourceAndTranslations(sourceTable, translationTables, issues);
            return new LocalizationValidationReport(issues);
        }

        public static LocalizationValidationReport ValidateAll(
            IEnumerable<TextSourceTable>? sourceTables,
            IEnumerable<TextTranslationTable>? translationTables
        )
        {
            var issues = new List<LocalizationValidationIssue>();
            var sources = new List<TextSourceTable>();
            if (sourceTables is not null)
            {
                foreach (var source in sourceTables)
                {
                    if (source != null)
                    {
                        sources.Add(source);
                    }
                }
            }

            var translations = new List<TextTranslationTable>();
            if (translationTables is not null)
            {
                foreach (var translation in translationTables)
                {
                    if (translation != null)
                    {
                        translations.Add(translation);
                    }
                }
            }

            var matchedTranslations = new HashSet<TextTranslationTable>();

            for (var i = 0; i < sources.Count; i++)
            {
                var source = sources[i];
                var group = new List<TextTranslationTable>();

                for (var j = 0; j < translations.Count; j++)
                {
                    var translation = translations[j];
                    var isMatch =
                        translation.SourceTable == source
                        || (
                            translation.SourceTable == null
                            && string.Equals(
                                translation.ResolvedTableId,
                                source.ResolvedTableId,
                                StringComparison.Ordinal
                            )
                        );

                    if (isMatch)
                    {
                        group.Add(translation);
                        matchedTranslations.Add(translation);
                    }
                }

                ValidateSourceAndTranslations(source, group, issues);
            }

            for (var i = 0; i < translations.Count; i++)
            {
                var orphan = translations[i];
                if (!matchedTranslations.Contains(orphan))
                {
                    ValidateStandaloneTranslation(orphan, issues);
                }
            }

            return new LocalizationValidationReport(issues);
        }

        private static void ValidateSourceAndTranslations(
            TextSourceTable sourceTable,
            IEnumerable<TextTranslationTable>? translationTables,
            List<LocalizationValidationIssue> issues
        )
        {
            var tableId = sourceTable.ResolvedTableId;
            var sourceLocale = sourceTable.SourceLocale;

            if (!LocaleCode.TryParse(sourceLocale, out _))
            {
                issues.Add(
                    new LocalizationValidationIssue(
                        ValidationIssueSeverity.Error,
                        ValidationIssueKind.InvalidLocaleCode,
                        tableId,
                        sourceLocale,
                        string.Empty,
                        $"Invalid source locale code '{sourceLocale}'."
                    )
                );
            }

            var sourceEntries = new Dictionary<string, (TextSourceEntry Entry, IcuParseResult Parse)>(
                StringComparer.Ordinal
            );

            for (var i = 0; i < sourceTable.Entries.Count; i++)
            {
                var entry = sourceTable.Entries[i];
                if (entry is null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.Key))
                {
                    issues.Add(
                        new LocalizationValidationIssue(
                            ValidationIssueSeverity.Error,
                            ValidationIssueKind.EmptyKey,
                            tableId,
                            sourceLocale,
                            string.Empty,
                            $"Source entry at index {i} has an empty key."
                        )
                    );
                    continue;
                }

                if (sourceEntries.ContainsKey(entry.Key))
                {
                    issues.Add(
                        new LocalizationValidationIssue(
                            ValidationIssueSeverity.Error,
                            ValidationIssueKind.DuplicateKey,
                            tableId,
                            sourceLocale,
                            entry.Key,
                            $"Duplicate key '{entry.Key}' in source table '{tableId}'."
                        )
                    );
                    continue;
                }

                var parseResult = IcuPlaceholderExtractor.Parse(entry.Text);
                if (!parseResult.IsValid)
                {
                    issues.Add(
                        new LocalizationValidationIssue(
                            ValidationIssueSeverity.Error,
                            ValidationIssueKind.InvalidIcuSyntax,
                            tableId,
                            sourceLocale,
                            entry.Key,
                            $"Invalid ICU syntax in source text: {parseResult.ErrorMessage}"
                        )
                    );
                }

                sourceEntries[entry.Key] = (entry, parseResult);
            }

            if (translationTables is null)
            {
                return;
            }

            foreach (var translationTable in translationTables)
            {
                if (translationTable == null)
                {
                    continue;
                }

                ValidateTranslationAgainstSource(tableId, sourceEntries, translationTable, issues);
            }
        }

        private static void ValidateTranslationAgainstSource(
            string tableId,
            Dictionary<string, (TextSourceEntry Entry, IcuParseResult Parse)> sourceEntries,
            TextTranslationTable translationTable,
            List<LocalizationValidationIssue> issues
        )
        {
            var locale = translationTable.LocaleCode;
            if (!LocaleCode.TryParse(locale, out _))
            {
                issues.Add(
                    new LocalizationValidationIssue(
                        ValidationIssueSeverity.Error,
                        ValidationIssueKind.InvalidLocaleCode,
                        tableId,
                        locale,
                        string.Empty,
                        $"Invalid translation locale code '{locale}'."
                    )
                );
            }

            var seenKeys = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < translationTable.Entries.Count; i++)
            {
                var entry = translationTable.Entries[i];
                if (entry is null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.Key))
                {
                    issues.Add(
                        new LocalizationValidationIssue(
                            ValidationIssueSeverity.Error,
                            ValidationIssueKind.EmptyKey,
                            tableId,
                            locale,
                            string.Empty,
                            $"Translation entry at index {i} has an empty key."
                        )
                    );
                    continue;
                }

                if (!seenKeys.Add(entry.Key))
                {
                    issues.Add(
                        new LocalizationValidationIssue(
                            ValidationIssueSeverity.Error,
                            ValidationIssueKind.DuplicateKey,
                            tableId,
                            locale,
                            entry.Key,
                            $"Duplicate key '{entry.Key}' in translation table '{tableId}' ({locale})."
                        )
                    );
                    continue;
                }

                if (!sourceEntries.TryGetValue(entry.Key, out var sourceInfo))
                {
                    issues.Add(
                        new LocalizationValidationIssue(
                            ValidationIssueSeverity.Warning,
                            ValidationIssueKind.ExtraTranslationKey,
                            tableId,
                            locale,
                            entry.Key,
                            $"Key '{entry.Key}' does not exist in source table '{tableId}'."
                        )
                    );
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.Text))
                {
                    if (!string.IsNullOrWhiteSpace(sourceInfo.Entry.Text))
                    {
                        issues.Add(
                            new LocalizationValidationIssue(
                                ValidationIssueSeverity.Warning,
                                ValidationIssueKind.MissingTranslation,
                                tableId,
                                locale,
                                entry.Key,
                                $"Key '{entry.Key}' is untranslated (empty text) for locale '{locale}'."
                            )
                        );
                    }

                    continue;
                }

                var translationParse = IcuPlaceholderExtractor.Parse(entry.Text);
                if (!translationParse.IsValid)
                {
                    issues.Add(
                        new LocalizationValidationIssue(
                            ValidationIssueSeverity.Error,
                            ValidationIssueKind.InvalidIcuSyntax,
                            tableId,
                            locale,
                            entry.Key,
                            $"Invalid ICU syntax in translation ({locale}): {translationParse.ErrorMessage}"
                        )
                    );
                    continue;
                }

                if (sourceInfo.Parse.IsValid)
                {
                    CheckPlaceholderParity(
                        tableId,
                        locale,
                        entry.Key,
                        sourceInfo.Parse.Placeholders,
                        translationParse.Placeholders,
                        issues
                    );
                }
            }

            foreach (var pair in sourceEntries)
            {
                if (!seenKeys.Contains(pair.Key))
                {
                    issues.Add(
                        new LocalizationValidationIssue(
                            ValidationIssueSeverity.Warning,
                            ValidationIssueKind.MissingTranslation,
                            tableId,
                            locale,
                            pair.Key,
                            $"Key '{pair.Key}' is missing from translation table ({locale})."
                        )
                    );
                }
            }
        }

        private static void ValidateStandaloneTranslation(
            TextTranslationTable translationTable,
            List<LocalizationValidationIssue> issues
        )
        {
            var tableId = translationTable.ResolvedTableId;
            var locale = translationTable.LocaleCode;

            if (!LocaleCode.TryParse(locale, out _))
            {
                issues.Add(
                    new LocalizationValidationIssue(
                        ValidationIssueSeverity.Error,
                        ValidationIssueKind.InvalidLocaleCode,
                        tableId,
                        locale,
                        string.Empty,
                        $"Invalid translation locale code '{locale}'."
                    )
                );
            }

            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < translationTable.Entries.Count; i++)
            {
                var entry = translationTable.Entries[i];
                if (entry is null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(entry.Key))
                {
                    issues.Add(
                        new LocalizationValidationIssue(
                            ValidationIssueSeverity.Error,
                            ValidationIssueKind.EmptyKey,
                            tableId,
                            locale,
                            string.Empty,
                            $"Translation entry at index {i} has an empty key."
                        )
                    );
                    continue;
                }

                if (!seenKeys.Add(entry.Key))
                {
                    issues.Add(
                        new LocalizationValidationIssue(
                            ValidationIssueSeverity.Error,
                            ValidationIssueKind.DuplicateKey,
                            tableId,
                            locale,
                            entry.Key,
                            $"Duplicate key '{entry.Key}' in translation table '{tableId}' ({locale})."
                        )
                    );
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(entry.Text))
                {
                    var parsed = IcuPlaceholderExtractor.Parse(entry.Text);
                    if (!parsed.IsValid)
                    {
                        issues.Add(
                            new LocalizationValidationIssue(
                                ValidationIssueSeverity.Error,
                                ValidationIssueKind.InvalidIcuSyntax,
                                tableId,
                                locale,
                                entry.Key,
                                $"Invalid ICU syntax in translation ({locale}): {parsed.ErrorMessage}"
                            )
                        );
                    }
                }
            }
        }

        private static void CheckPlaceholderParity(
            string tableId,
            string locale,
            string key,
            IReadOnlyList<string> sourcePlaceholders,
            IReadOnlyList<string> translationPlaceholders,
            List<LocalizationValidationIssue> issues
        )
        {
            var sourceSet = new HashSet<string>(sourcePlaceholders, StringComparer.Ordinal);
            var translationSet = new HashSet<string>(translationPlaceholders, StringComparer.Ordinal);

            if (sourceSet.SetEquals(translationSet))
            {
                return;
            }

            var missing = new List<string>();
            for (var i = 0; i < sourcePlaceholders.Count; i++)
            {
                if (!translationSet.Contains(sourcePlaceholders[i]))
                {
                    missing.Add(sourcePlaceholders[i]);
                }
            }

            var extra = new List<string>();
            for (var i = 0; i < translationPlaceholders.Count; i++)
            {
                if (!sourceSet.Contains(translationPlaceholders[i]))
                {
                    extra.Add(translationPlaceholders[i]);
                }
            }

            var parts = new List<string>(2);
            if (missing.Count > 0)
            {
                parts.Add($"missing [{string.Join(", ", missing)}]");
            }

            if (extra.Count > 0)
            {
                parts.Add($"unexpected [{string.Join(", ", extra)}]");
            }

            issues.Add(
                new LocalizationValidationIssue(
                    ValidationIssueSeverity.Error,
                    ValidationIssueKind.PlaceholderMismatch,
                    tableId,
                    locale,
                    key,
                    $"Placeholder mismatch between source and '{locale}': {string.Join("; ", parts)}."
                )
            );
        }
    }
}
