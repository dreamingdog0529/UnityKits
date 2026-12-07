using System;
using System.Text.Json;

namespace UnityKits.Debug
{
    public static class DebugSection
    {
        public static IDebugSection Create(string name, Func<JsonElement> capture)
        {
            if (name is null)
                throw new ArgumentNullException(nameof(name));
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(name));
            if (capture is null)
                throw new ArgumentNullException(nameof(capture));

            return new DelegateDebugSection(name, capture);
        }

        public static IDebugSection Create<T>(string name, Func<T> capture, JsonSerializerOptions? options = null)
        {
            if (name is null)
                throw new ArgumentNullException(nameof(name));
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(name));
            if (capture is null)
                throw new ArgumentNullException(nameof(capture));

            return new DelegateDebugSection(name, () => JsonSerializer.SerializeToElement(capture(), options));
        }

        private sealed class DelegateDebugSection : IDebugSection
        {
            private readonly Func<JsonElement> _capture;

            public DelegateDebugSection(string name, Func<JsonElement> capture)
            {
                Name = name;
                _capture = capture;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => _capture();
        }
    }
}
