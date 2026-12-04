using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class CanonicalInvocation
    {
        public CanonicalInvocation(Digest semanticDigest, Digest argumentDigest)
        {
            if (semanticDigest.IsDefault)
            {
                throw new ArgumentException("Semantic digest must be non-default.", nameof(semanticDigest));
            }

            if (argumentDigest.IsDefault)
            {
                throw new ArgumentException("Argument digest must be non-default.", nameof(argumentDigest));
            }

            SemanticDigest = semanticDigest;
            ArgumentDigest = argumentDigest;
        }

        public Digest SemanticDigest { get; }

        public Digest ArgumentDigest { get; }
    }

    public static class InvocationCanonicalizer
    {
        private const char FieldSeparator = '\u001f';
        private const char RecordSeparator = '\u001e';

        public static CanonicalInvocation Canonicalize(CapabilityId capability, ResolvedTarget target, InvocationPayload payload, ArgumentSchema schema, byte[] redactionKey, string version = ContractGrammar.DefaultVersion)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("Capability must be non-default.", nameof(capability));
            }

            var validatedVersion = ContractGrammar.ValidateVersion(version, nameof(version));

            if (target.IsDefault)
            {
                throw new ArgumentException("Target must be non-default.", nameof(target));
            }

            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }

            if (schema == null)
            {
                throw new ArgumentNullException(nameof(schema));
            }

            if (redactionKey == null || redactionKey.Length == 0)
            {
                throw new ArgumentException("A non-empty redaction key is required.", nameof(redactionKey));
            }

            ValidatePayload(payload, schema);

            var argumentsSection = BuildArgumentsSection(payload, schema, redactionKey);
            var argumentDigest = Sha256Digest(argumentsSection);

            var builder = new StringBuilder();
            builder.Append("capability").Append(FieldSeparator);
            AppendFramed(builder, capability.Value);
            builder.Append(FieldSeparator).Append(validatedVersion).Append(RecordSeparator);
            builder.Append("target").Append(FieldSeparator);
            if (target.HasAuthorKey)
            {
                builder.Append("key").Append(FieldSeparator);
                AppendFramed(builder, target.AuthorKey!);
            }
            else
            {
                builder.Append("node").Append(FieldSeparator);
                AppendFramed(builder, target.Node.Value);
            }

            builder.Append(RecordSeparator);
            builder.Append("arguments").Append(FieldSeparator).Append(argumentDigest.ToHex());

            var semanticDigest = Sha256Digest(builder.ToString());
            return new CanonicalInvocation(semanticDigest, argumentDigest);
        }

        public static RecordedArguments Project(CapabilityId capability, InvocationPayload payload, ArgumentSchema schema, byte[] redactionKey, string version = ContractGrammar.DefaultVersion)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("Capability must be non-default.", nameof(capability));
            }

            var validatedVersion = ContractGrammar.ValidateVersion(version, nameof(version));

            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }

            if (schema == null)
            {
                throw new ArgumentNullException(nameof(schema));
            }

            if (redactionKey == null || redactionKey.Length == 0)
            {
                throw new ArgumentException("A non-empty redaction key is required.", nameof(redactionKey));
            }

            ValidatePayload(payload, schema);

            var names = SortedNames(payload);
            var fields = new RecordedArgument[names.Count];
            for (var index = 0; index < names.Count; index++)
            {
                var name = names[index];
                payload.TryGetValue(name, out var value);
                schema.TryGetField(name, out var declared);
                if (declared.Sensitivity == Sensitivity.Sensitive && value.Kind != FieldValueKind.Null)
                {
                    var capabilityId = capability.Value;
                    var reference = new SecretReference(capabilityId.Length.ToString(CultureInfo.InvariantCulture) + ":" + capabilityId + "@" + validatedVersion + "/" + name.Length.ToString(CultureInfo.InvariantCulture) + ":" + name);
                    fields[index] = RecordedArgument.OfSecret(name, reference, HmacDigest(redactionKey, CanonicalRendering(value)));
                }
                else
                {
                    fields[index] = RecordedArgument.OfValue(name, value);
                }
            }

            return new RecordedArguments(ImmutableArray.CreateRange(fields));
        }

        public static Digest DigestOf(RecordedArguments recorded)
        {
            if (recorded == null)
            {
                throw new ArgumentNullException(nameof(recorded));
            }

            var builder = new StringBuilder();
            for (var index = 0; index < recorded.Fields.Length; index++)
            {
                var field = recorded.Fields[index];
                if (field.IsSecret)
                {
                    AppendSensitiveContribution(builder, field.Name, field.SecretValueDigest.ToHex());
                }
                else
                {
                    AppendValueContribution(builder, field.Name, field.Value);
                }
            }

            return Sha256Digest(builder.ToString());
        }

        public static Digest SensitiveValueDigest(byte[] redactionKey, FieldValue value)
        {
            if (redactionKey == null)
            {
                throw new ArgumentNullException(nameof(redactionKey));
            }

            if (value.IsDefault)
            {
                throw new ArgumentException("A sensitive digest requires a non-default value.", nameof(value));
            }

            return HmacDigest(redactionKey, CanonicalRendering(value));
        }

        // フィールド1つ分の正規の寄与はここだけが出す。射影とライブのダイジェストの通り道が離れてずれないため
        private static void AppendSensitiveContribution(StringBuilder builder, string name, string keyedDigestHex)
        {
            AppendFramed(builder, name);
            builder.Append(FieldSeparator).Append("sensitive").Append(FieldSeparator).Append(keyedDigestHex).Append(RecordSeparator);
        }

        private static void AppendValueContribution(StringBuilder builder, string name, FieldValue value)
        {
            AppendFramed(builder, name);
            builder.Append(FieldSeparator).Append(FieldKindTag(value.Kind)).Append(FieldSeparator);
            AppendFramed(builder, CanonicalRendering(value));
            builder.Append(RecordSeparator);
        }

        private static string CanonicalRendering(FieldValue value) => value.Kind == FieldValueKind.Float ? BitConverter.DoubleToInt64Bits(value.AsFloat).ToString("x16", CultureInfo.InvariantCulture) : value.ToString();

        private static void ValidatePayload(InvocationPayload payload, ArgumentSchema schema)
        {
            foreach (var field in payload.Fields)
            {
                if (!schema.TryGetField(field.Name, out var declared))
                {
                    throw new ArgumentException($"Payload field '{field.Name}' is not declared by the argument schema.", nameof(payload));
                }

                if (field.Value.Kind != FieldValueKind.Null && !Matches(declared.Type, field.Value.Kind))
                {
                    throw new ArgumentException($"Payload field '{field.Name}' has kind {field.Value.Kind}; schema declares {declared.Type}.", nameof(payload));
                }
            }

            foreach (var declared in schema.Fields)
            {
                if (declared.Required && !payload.TryGetValue(declared.Name, out _))
                {
                    throw new ArgumentException($"Required argument '{declared.Name}' is missing.", nameof(payload));
                }
            }
        }

        private static bool Matches(FieldType declared, FieldValueKind actual)
        {
            switch (declared)
            {
                case FieldType.String:
                    return actual == FieldValueKind.String;
                case FieldType.Integer:
                    return actual == FieldValueKind.Integer;
                case FieldType.Boolean:
                    return actual == FieldValueKind.Boolean;
                case FieldType.Float:
                    return actual == FieldValueKind.Float;
                default:
                    return false;
            }
        }

        private static List<string> SortedNames(InvocationPayload payload)
        {
            var names = new List<string>();
            foreach (var field in payload.Fields)
            {
                names.Add(field.Name);
            }

            names.Sort(StringComparer.Ordinal);
            return names;
        }

        private static string BuildArgumentsSection(InvocationPayload payload, ArgumentSchema schema, byte[] redactionKey)
        {
            var names = SortedNames(payload);

            var builder = new StringBuilder();
            foreach (var name in names)
            {
                payload.TryGetValue(name, out var value);
                schema.TryGetField(name, out var declared);
                if (declared.Sensitivity == Sensitivity.Sensitive && value.Kind != FieldValueKind.Null)
                {
                    AppendSensitiveContribution(builder, name, HmacDigest(redactionKey, CanonicalRendering(value)).ToHex());
                }
                else
                {
                    AppendValueContribution(builder, name, value);
                }
            }

            return builder.ToString();
        }

        private static void AppendFramed(StringBuilder builder, string text)
        {
            builder.Append(text.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(text);
        }

        private static string FieldKindTag(FieldValueKind kind)
        {
            switch (kind)
            {
                case FieldValueKind.String:
                    return "s";
                case FieldValueKind.Integer:
                    return "i";
                case FieldValueKind.Boolean:
                    return "b";
                case FieldValueKind.Float:
                    return "f";
                default:
                    return "n";
            }
        }

        private static Digest Sha256Digest(string material)
        {
            using var sha = SHA256.Create();
            return Digest.From(sha.ComputeHash(Encoding.UTF8.GetBytes(material)));
        }

        private static Digest HmacDigest(byte[] key, string material)
        {
            using var hmac = new HMACSHA256(key);
            return Digest.From(hmac.ComputeHash(Encoding.UTF8.GetBytes(material)));
        }
    }
}
