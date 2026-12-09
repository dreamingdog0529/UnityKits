using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.Debug.Signals
{
    public interface ISignalSection
    {
        string Name { get; }

        JsonElement CaptureSnapshot();
    }

    public static class SignalSection
    {
        public static ISignalSection Create(string name, Func<JsonElement> capture)
        {
            if (name is null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(name));
            }

            if (capture is null)
            {
                throw new ArgumentNullException(nameof(capture));
            }

            return new DelegateSection(name, capture);
        }

        public static ISignalSection Create<T>(string name, Func<T> capture, JsonSerializerOptions? options = null)
        {
            if (name is null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(name));
            }

            if (capture is null)
            {
                throw new ArgumentNullException(nameof(capture));
            }

            return new DelegateSection(name, () => JsonSerializer.SerializeToElement(capture(), options));
        }

        internal static SignalSectionSnapshot CaptureSafe(ISignalSection section)
        {
            try
            {
                var data = section.CaptureSnapshot();
                return new SignalSectionSnapshot(section.Name, data, error: null);
            }
            catch (Exception ex)
            {
                return new SignalSectionSnapshot(section.Name, data: null, error: ex.Message);
            }
        }

        private sealed class DelegateSection : ISignalSection
        {
            private readonly Func<JsonElement> _capture;

            public DelegateSection(string name, Func<JsonElement> capture)
            {
                Name = name;
                _capture = capture;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => _capture();
        }
    }

    public sealed class SignalSectionSnapshot
    {
        public SignalSectionSnapshot(string name, JsonElement? data = null, string? error = null)
        {
            if (name is null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(name));
            }

            Name = name;
            Data = data is { ValueKind: not JsonValueKind.Undefined } element ? element.Clone() : null;
            Error = error;
        }

        public string Name { get; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? Data { get; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Error { get; }

        [JsonIgnore]
        public bool IsError => Error is not null;
    }
}
