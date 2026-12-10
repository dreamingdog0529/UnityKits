using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace UnityKits.Localization.Editor
{
    public enum CodeGenStatus
    {
        Generated,
        SkippedUnchanged,
        SkippedKeysUnchanged,
        Failed,
    }

    public sealed class KeyCollisionError
    {
        public KeyCollisionError(string firstKey, string secondKey, string memberPath, string reason)
        {
            FirstKey = firstKey;
            SecondKey = secondKey;
            MemberPath = memberPath;
            Reason = reason;
        }

        public string FirstKey { get; }

        public string SecondKey { get; }

        public string MemberPath { get; }

        public string Reason { get; }

        public override string ToString()
        {
            return $"[{MemberPath}] {Reason} ('{FirstKey}' vs '{SecondKey}')";
        }
    }

    public sealed class TextKeyCodeGenResult
    {
        private TextKeyCodeGenResult(
            CodeGenStatus status,
            string generatedSource,
            string outputPath,
            string keysSignature,
            IReadOnlyList<KeyCollisionError> errors
        )
        {
            Status = status;
            GeneratedSource = generatedSource;
            OutputPath = outputPath;
            KeysSignature = keysSignature;
            Errors = errors;
        }

        public bool IsSuccess => Status != CodeGenStatus.Failed;

        public CodeGenStatus Status { get; }

        public string GeneratedSource { get; }

        public string OutputPath { get; }

        public string KeysSignature { get; }

        public IReadOnlyList<KeyCollisionError> Errors { get; }

        public static TextKeyCodeGenResult Success(
            CodeGenStatus status,
            string generatedSource,
            string outputPath,
            string keysSignature
        )
        {
            return new TextKeyCodeGenResult(
                status,
                generatedSource,
                outputPath,
                keysSignature,
                Array.Empty<KeyCollisionError>()
            );
        }

        public static TextKeyCodeGenResult Failure(string outputPath, IReadOnlyList<KeyCollisionError> errors)
        {
            return new TextKeyCodeGenResult(CodeGenStatus.Failed, string.Empty, outputPath, string.Empty, errors);
        }
    }

    public static class TextKeyCodeGenerator
    {
        private const string DefaultNamespace = "Localization.Generated";
        private const string DefaultOutputFolder = "Assets/Localization/Generated";
        private const string KeysSignaturePrefix = "// <keys-signature>";
        private const string KeysSignatureSuffix = "</keys-signature>";

        private sealed class KeyTreeNode
        {
            public KeyTreeNode(string name, string fullPath, string? sourceKeyForClass)
            {
                Name = name;
                FullPath = fullPath;
                SourceKeyForClass = sourceKeyForClass;
            }

            public string Name { get; }

            public string FullPath { get; }

            public string? SourceKeyForClass { get; }

            public SortedDictionary<string, KeyLeaf> Fields { get; } = new(StringComparer.Ordinal);

            public SortedDictionary<string, KeyTreeNode> Children { get; } = new(StringComparer.Ordinal);
        }

        private sealed class KeyLeaf
        {
            public KeyLeaf(string identifier, string rawKey, string text, string comment)
            {
                Identifier = identifier;
                RawKey = rawKey;
                Text = text;
                Comment = comment;
            }

            public string Identifier { get; }

            public string RawKey { get; }

            public string Text { get; }

            public string Comment { get; }
        }

        public static string ResolveNamespace(TextSourceTable table, LocalizationSettings? settings = null)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            var candidate =
                !string.IsNullOrWhiteSpace(table.GeneratedNamespace) ? table.GeneratedNamespace
                : settings != null && !string.IsNullOrWhiteSpace(settings.DefaultGeneratedNamespace)
                    ? settings.DefaultGeneratedNamespace
                : DefaultNamespace;

            var sanitized = KeyIdentifierSanitizer.SanitizeNamespace(candidate);
            return string.IsNullOrEmpty(sanitized) ? DefaultNamespace : sanitized;
        }

        public static string ResolveClassName(TextSourceTable table)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            if (!string.IsNullOrWhiteSpace(table.GeneratedClassName))
            {
                var explicitName = KeyIdentifierSanitizer.SanitizeIdentifier(table.GeneratedClassName);
                if (!string.IsNullOrEmpty(explicitName))
                {
                    return explicitName;
                }
            }

            var baseName = KeyIdentifierSanitizer.SanitizeIdentifier(table.ResolvedTableId);
            if (string.IsNullOrEmpty(baseName))
            {
                return "TextKeys";
            }

            return baseName.EndsWith("Keys", StringComparison.Ordinal) ? baseName : baseName + "Keys";
        }

        public static string ResolveOutputPath(TextSourceTable table, LocalizationSettings? settings = null)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            var folder =
                !string.IsNullOrWhiteSpace(table.GeneratedOutputFolder) ? table.GeneratedOutputFolder.Trim()
                : settings != null && !string.IsNullOrWhiteSpace(settings.DefaultGeneratedOutputFolder)
                    ? settings.DefaultGeneratedOutputFolder.Trim()
                : DefaultOutputFolder;

            var className = ResolveClassName(table);
            var cleanClassName = className.TrimStart('@');
            return Path.Combine(folder, cleanClassName + ".g.cs").Replace('\\', '/');
        }

        public static TextKeyCodeGenResult GenerateSource(TextSourceTable table, LocalizationSettings? settings = null)
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            var tableId = table.ResolvedTableId;
            var namespaceName = ResolveNamespace(table, settings);
            var className = ResolveClassName(table);
            var outputPath = ResolveOutputPath(table, settings);

            return GenerateSource(tableId, namespaceName, className, table.Entries, outputPath);
        }

        public static TextKeyCodeGenResult GenerateSource(
            string tableId,
            string namespaceName,
            string className,
            IReadOnlyList<TextSourceEntry> entries,
            string outputPath = ""
        )
        {
            var errors = new List<KeyCollisionError>();

            if (string.IsNullOrWhiteSpace(tableId))
            {
                errors.Add(
                    new KeyCollisionError(
                        string.Empty,
                        string.Empty,
                        className,
                        "TableId must not be null or whitespace."
                    )
                );
                return TextKeyCodeGenResult.Failure(outputPath, errors);
            }

            var sanitizedNamespace = KeyIdentifierSanitizer.SanitizeNamespace(namespaceName);
            if (string.IsNullOrEmpty(sanitizedNamespace))
            {
                sanitizedNamespace = DefaultNamespace;
            }

            var sanitizedClassName = KeyIdentifierSanitizer.SanitizeIdentifier(className);
            if (string.IsNullOrEmpty(sanitizedClassName))
            {
                errors.Add(
                    new KeyCollisionError(
                        string.Empty,
                        string.Empty,
                        className,
                        "Generated class name is invalid after sanitization."
                    )
                );
                return TextKeyCodeGenResult.Failure(outputPath, errors);
            }

            var root = new KeyTreeNode(sanitizedClassName, sanitizedClassName, null);
            var rawKeys = new HashSet<string>(StringComparer.Ordinal);
            var sortedKeys = new List<string>(entries?.Count ?? 0);

            if (entries is not null)
            {
                for (var i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    if (entry is null)
                    {
                        continue;
                    }

                    var rawKey = entry.Key;
                    if (string.IsNullOrWhiteSpace(rawKey))
                    {
                        errors.Add(
                            new KeyCollisionError(
                                rawKey ?? string.Empty,
                                string.Empty,
                                sanitizedClassName,
                                $"Entry at index {i} has an empty or whitespace key."
                            )
                        );
                        continue;
                    }

                    if (!rawKeys.Add(rawKey))
                    {
                        errors.Add(
                            new KeyCollisionError(
                                rawKey,
                                rawKey,
                                sanitizedClassName,
                                $"Duplicate key '{rawKey}' found in source table."
                            )
                        );
                        continue;
                    }

                    sortedKeys.Add(rawKey);
                    InsertKeyIntoTree(root, rawKey, entry.Text, entry.Comment, errors);
                }
            }

            if (errors.Count > 0)
            {
                return TextKeyCodeGenResult.Failure(outputPath, errors);
            }

            sortedKeys.Sort(StringComparer.Ordinal);
            var keysSignature = ComputeKeysSignature(sanitizedNamespace, sanitizedClassName, tableId, sortedKeys);
            var source = EmitSource(sanitizedNamespace, sanitizedClassName, tableId, keysSignature, root);

            return TextKeyCodeGenResult.Success(CodeGenStatus.Generated, source, outputPath, keysSignature);
        }

        public static TextKeyCodeGenResult GenerateAndWrite(
            TextSourceTable table,
            LocalizationSettings? settings = null,
            string? outputPathOverride = null,
            bool? skipWhenKeysUnchangedOverride = null
        )
        {
            if (table == null)
            {
                throw new ArgumentNullException(nameof(table));
            }

            var usingResolvedAssetPath = string.IsNullOrWhiteSpace(outputPathOverride);
            var outputPath = usingResolvedAssetPath ? ResolveOutputPath(table, settings) : outputPathOverride!;
            if (usingResolvedAssetPath && !IsPathInsideAssets(outputPath))
            {
                return TextKeyCodeGenResult.Failure(
                    outputPath,
                    new[]
                    {
                        new KeyCollisionError(
                            string.Empty,
                            string.Empty,
                            ResolveClassName(table),
                            $"Output path '{outputPath}' must resolve inside the project Assets directory."
                        ),
                    }
                );
            }

            var skipWhenKeysUnchanged = skipWhenKeysUnchangedOverride
                ?? (settings == null || settings.SkipCodeGenWhenKeysUnchanged);

            var generated = GenerateSource(
                table.ResolvedTableId,
                ResolveNamespace(table, settings),
                ResolveClassName(table),
                table.Entries,
                outputPath
            );

            if (!generated.IsSuccess)
            {
                return generated;
            }

            if (File.Exists(outputPath))
            {
                var existingContent = File.ReadAllText(outputPath, Encoding.UTF8);
                if (string.Equals(existingContent, generated.GeneratedSource, StringComparison.Ordinal))
                {
                    return TextKeyCodeGenResult.Success(
                        CodeGenStatus.SkippedUnchanged,
                        generated.GeneratedSource,
                        outputPath,
                        generated.KeysSignature
                    );
                }

                if (skipWhenKeysUnchanged)
                {
                    var existingSignature = ExtractKeysSignature(existingContent);
                    if (
                        !string.IsNullOrEmpty(existingSignature)
                        && string.Equals(existingSignature, generated.KeysSignature, StringComparison.Ordinal)
                    )
                    {
                        return TextKeyCodeGenResult.Success(
                            CodeGenStatus.SkippedKeysUnchanged,
                            generated.GeneratedSource,
                            outputPath,
                            generated.KeysSignature
                        );
                    }
                }
            }

            var directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(
                outputPath,
                generated.GeneratedSource,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)
            );

            return TextKeyCodeGenResult.Success(
                CodeGenStatus.Generated,
                generated.GeneratedSource,
                outputPath,
                generated.KeysSignature
            );
        }

        public static bool IsPathInsideAssets(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            try
            {
                var assetsRoot = Path.GetFullPath(UnityEngine.Application.dataPath);
                if (!assetsRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                {
                    assetsRoot += Path.DirectorySeparatorChar;
                }

                var fullPath = Path.GetFullPath(path);
                return fullPath.StartsWith(assetsRoot, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static string EscapeXmlComment(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(text.Length);
            var previousWasSpace = false;

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                switch (c)
                {
                    case '&':
                        builder.Append("&amp;");
                        previousWasSpace = false;
                        break;
                    case '<':
                        builder.Append("&lt;");
                        previousWasSpace = false;
                        break;
                    case '>':
                        builder.Append("&gt;");
                        previousWasSpace = false;
                        break;
                    case '\r':
                    case '\n':
                        if (!previousWasSpace)
                        {
                            builder.Append(' ');
                            previousWasSpace = true;
                        }
                        break;
                    default:
                        builder.Append(c);
                        previousWasSpace = c == ' ';
                        break;
                }
            }

            return builder.ToString().Trim();
        }

        public static string? ExtractKeysSignature(string? source)
        {
            if (string.IsNullOrEmpty(source))
            {
                return null;
            }

            var startIndex = source.IndexOf(KeysSignaturePrefix, StringComparison.Ordinal);
            if (startIndex < 0)
            {
                return null;
            }

            var valueStart = startIndex + KeysSignaturePrefix.Length;
            var endIndex = source.IndexOf(KeysSignatureSuffix, valueStart, StringComparison.Ordinal);
            if (endIndex < 0)
            {
                return null;
            }

            return source.Substring(valueStart, endIndex - valueStart).Trim();
        }

        private static void InsertKeyIntoTree(
            KeyTreeNode root,
            string rawKey,
            string text,
            string comment,
            List<KeyCollisionError> errors
        )
        {
            var segments = KeyIdentifierSanitizer.SplitDotSegments(rawKey);
            if (segments.Length == 0)
            {
                errors.Add(
                    new KeyCollisionError(rawKey, string.Empty, root.FullPath, $"Key '{rawKey}' has no valid segments.")
                );
                return;
            }

            var current = root;
            for (var i = 0; i < segments.Length; i++)
            {
                var segment = segments[i];
                var identifier = KeyIdentifierSanitizer.SanitizeIdentifier(segment);
                if (string.IsNullOrEmpty(identifier))
                {
                    errors.Add(
                        new KeyCollisionError(
                            rawKey,
                            string.Empty,
                            current.FullPath,
                            $"Segment '{segment}' in key '{rawKey}' cannot be converted to a valid C# identifier."
                        )
                    );
                    return;
                }

                var isLeaf = i == segments.Length - 1;
                var memberPath = current.FullPath + "." + identifier;

                if (ReferenceEquals(current, root) && string.Equals(identifier, "TableId", StringComparison.Ordinal))
                {
                    errors.Add(
                        new KeyCollisionError(
                            rawKey,
                            "TableId",
                            memberPath,
                            $"Key '{rawKey}' collides with the reserved 'TableId' constant."
                        )
                    );
                    return;
                }

                if (string.Equals(identifier, current.Name, StringComparison.Ordinal))
                {
                    errors.Add(
                        new KeyCollisionError(
                            rawKey,
                            current.SourceKeyForClass ?? current.Name,
                            memberPath,
                            $"Member '{identifier}' cannot have the same name as its enclosing class '{current.Name}'."
                        )
                    );
                    return;
                }

                if (isLeaf)
                {
                    if (current.Fields.TryGetValue(identifier, out var existingField))
                    {
                        errors.Add(
                            new KeyCollisionError(
                                existingField.RawKey,
                                rawKey,
                                memberPath,
                                $"Sanitized identifier collision: '{existingField.RawKey}' and '{rawKey}' both map to '{identifier}'."
                            )
                        );
                        return;
                    }

                    if (current.Children.TryGetValue(identifier, out var existingChild))
                    {
                        errors.Add(
                            new KeyCollisionError(
                                existingChild.SourceKeyForClass ?? existingChild.FullPath,
                                rawKey,
                                memberPath,
                                $"Class/field collision: '{rawKey}' collides with nested class '{identifier}' created by '{existingChild.SourceKeyForClass}'."
                            )
                        );
                        return;
                    }

                    current.Fields[identifier] = new KeyLeaf(identifier, rawKey, text, comment);
                }
                else
                {
                    if (current.Fields.TryGetValue(identifier, out var existingField))
                    {
                        errors.Add(
                            new KeyCollisionError(
                                existingField.RawKey,
                                rawKey,
                                memberPath,
                                $"Class/field collision: nested class '{identifier}' required by '{rawKey}' collides with field '{existingField.RawKey}'."
                            )
                        );
                        return;
                    }

                    if (!current.Children.TryGetValue(identifier, out var child))
                    {
                        child = new KeyTreeNode(identifier, memberPath, rawKey);
                        current.Children[identifier] = child;
                    }

                    current = child;
                }
            }
        }

        private static string ComputeKeysSignature(
            string namespaceName,
            string className,
            string tableId,
            List<string> sortedKeys
        )
        {
            var payload = new StringBuilder();
            payload.Append(namespaceName).Append('\0');
            payload.Append(className).Append('\0');
            payload.Append(tableId).Append('\0');
            for (var i = 0; i < sortedKeys.Count; i++)
            {
                payload.Append(sortedKeys[i]).Append('\0');
            }

            using var sha256 = SHA256.Create();
            var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(payload.ToString()));
            var hex = new StringBuilder(hashBytes.Length * 2);
            for (var i = 0; i < hashBytes.Length; i++)
            {
                hex.Append(hashBytes[i].ToString("x2"));
            }

            return hex.ToString();
        }

        private static string EmitSource(
            string namespaceName,
            string className,
            string tableId,
            string keysSignature,
            KeyTreeNode root
        )
        {
            var builder = new StringBuilder(1024);
            builder.Append("// <auto-generated />\n");
            builder.Append(KeysSignaturePrefix).Append(keysSignature).Append(KeysSignatureSuffix).Append('\n');
            builder.Append("#nullable enable\n\n");
            builder.Append("using UnityKits.Localization;\n\n");
            builder.Append("namespace ").Append(namespaceName).Append('\n');
            builder.Append("{\n");
            builder.Append("    public static class ").Append(className).Append('\n');
            builder.Append("    {\n");
            builder
                .Append("        public const string TableId = \"")
                .Append(EscapeStringLiteral(tableId))
                .Append("\";\n");

            var hasMembers = root.Fields.Count > 0 || root.Children.Count > 0;
            if (hasMembers)
            {
                builder.Append('\n');
                EmitNodeMembers(builder, root, className, indentLevel: 2, tableIdShadowed: false);
            }

            builder.Append("    }\n");
            builder.Append("}\n");
            return builder.ToString();
        }

        private static void EmitNodeMembers(
            StringBuilder builder,
            KeyTreeNode node,
            string rootClassName,
            int indentLevel,
            bool tableIdShadowed
        )
        {
            var indent = new string(' ', indentLevel * 4);
            var isShadowedHere =
                tableIdShadowed || node.Fields.ContainsKey("TableId") || node.Children.ContainsKey("TableId");
            var tableIdExpression = isShadowedHere ? rootClassName + ".TableId" : "TableId";

            var firstMember = true;

            foreach (var pair in node.Fields)
            {
                var field = pair.Value;
                if (!firstMember)
                {
                    builder.Append('\n');
                }

                firstMember = false;

                var summary = BuildXmlSummary(field.Text, field.Comment);
                if (!string.IsNullOrEmpty(summary))
                {
                    builder.Append(indent).Append("/// <summary>").Append(summary).Append("</summary>\n");
                }

                builder
                    .Append(indent)
                    .Append("public static readonly TextKey ")
                    .Append(field.Identifier)
                    .Append(" = new TextKey(")
                    .Append(tableIdExpression)
                    .Append(", \"")
                    .Append(EscapeStringLiteral(field.RawKey))
                    .Append("\");\n");
            }

            foreach (var pair in node.Children)
            {
                var child = pair.Value;
                if (!firstMember)
                {
                    builder.Append('\n');
                }

                firstMember = false;

                builder.Append(indent).Append("public static class ").Append(child.Name).Append('\n');
                builder.Append(indent).Append("{\n");
                EmitNodeMembers(builder, child, rootClassName, indentLevel + 1, isShadowedHere);
                builder.Append(indent).Append("}\n");
            }
        }

        private static string BuildXmlSummary(string text, string comment)
        {
            var escapedText = EscapeXmlComment(text);
            var escapedComment = EscapeXmlComment(comment);

            if (string.IsNullOrEmpty(escapedText))
            {
                return escapedComment;
            }

            if (string.IsNullOrEmpty(escapedComment))
            {
                return escapedText;
            }

            return $"{escapedText} ({escapedComment})";
        }

        private static string EscapeStringLiteral(string value)
        {
            var builder = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                switch (c)
                {
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        builder.Append(c);
                        break;
                }
            }

            return builder.ToString();
        }
    }
}
