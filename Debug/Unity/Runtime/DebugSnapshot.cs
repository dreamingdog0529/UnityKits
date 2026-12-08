using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.Debug
{
    public sealed class DebugSectionSnapshot
    {
        private DebugSectionSnapshot(string name, JsonElement? data, string? error, Exception? exception)
        {
            Name = name;
            Data = data;
            Error = error;
            Exception = exception;
        }

        public string Name { get; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? Data { get; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Error { get; }

        [JsonIgnore]
        public Exception? Exception { get; }

        public bool IsError => Error is not null;

        internal static DebugSectionSnapshot Success(string name, JsonElement data)
        {
            // Undefined をそのまま残すと JSON シリアライズ時に例外になるため null へ正規化する
            JsonElement? normalized = data.ValueKind == JsonValueKind.Undefined ? null : data;
            return new DebugSectionSnapshot(name, normalized, null, null);
        }

        internal static DebugSectionSnapshot Failure(string name, Exception exception) =>
            new(name, null, exception.Message, exception);
    }

    public sealed class DebugSnapshot
    {
        private static readonly JsonSerializerOptions _compactJsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
        };

        private static readonly JsonSerializerOptions _indentedJsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        private DebugSnapshot(
            IReadOnlyList<DebugSectionSnapshot> sections,
            IReadOnlyList<DebugControlSnapshot> controls
        )
        {
            Sections = sections;
            Controls = controls;
        }

        public IReadOnlyList<DebugSectionSnapshot> Sections { get; }

        public IReadOnlyList<DebugControlSnapshot> Controls { get; }

        public static DebugSnapshot Capture(IEnumerable<IDebugSection> sections, DebugControlRegistry? controls = null)
        {
            if (sections is null)
                throw new ArgumentNullException(nameof(sections));

            var capturedSections = CaptureSections(sections);
            var capturedControls = controls is null ? Array.Empty<DebugControlSnapshot>() : controls.CaptureSnapshots();
            return new DebugSnapshot(capturedSections, capturedControls);
        }

        public string ToJson(bool indented = false) =>
            JsonSerializer.Serialize(this, indented ? _indentedJsonOptions : _compactJsonOptions);

        private static IReadOnlyList<DebugSectionSnapshot> CaptureSections(IEnumerable<IDebugSection> sections)
        {
            List<DebugSectionSnapshot>? captured = null;
            if (sections is ICollection<IDebugSection> collection)
            {
                if (collection.Count == 0)
                    return Array.Empty<DebugSectionSnapshot>();

                captured = new List<DebugSectionSnapshot>(collection.Count);
            }
            else if (sections is IReadOnlyCollection<IDebugSection> readOnlyCollection)
            {
                if (readOnlyCollection.Count == 0)
                    return Array.Empty<DebugSectionSnapshot>();

                captured = new List<DebugSectionSnapshot>(readOnlyCollection.Count);
            }

            foreach (var section in sections)
            {
                if (section is null)
                    throw new ArgumentException("Sections must not contain null.", nameof(sections));

                captured ??= new List<DebugSectionSnapshot>();
                captured.Add(CaptureSection(section));
            }

            if (captured is null || captured.Count == 0)
                return Array.Empty<DebugSectionSnapshot>();

            captured.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
            return captured.AsReadOnly();
        }

        internal static DebugSectionSnapshot CaptureSection(IDebugSection section)
        {
            string name;
            try
            {
                name = section.Name;
            }
            catch (Exception exception)
            {
                return DebugSectionSnapshot.Failure(section.GetType().Name, exception);
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                return DebugSectionSnapshot.Failure(
                    section.GetType().Name,
                    new InvalidOperationException("Section name must not be null or whitespace.")
                );
            }

            try
            {
                return DebugSectionSnapshot.Success(name, section.CaptureSnapshot());
            }
            catch (Exception exception)
            {
                return DebugSectionSnapshot.Failure(name, exception);
            }
        }
    }
}
