using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using R3;

namespace UnityKits.Debug.UI
{
    public sealed class DebugPanelSection
    {
        public DebugPanelSection(string name, string text)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Text = text ?? throw new ArgumentNullException(nameof(text));
        }

        public string Name { get; }

        public string Text { get; }
    }

    public sealed class DebugPanelModel : IDisposable
    {
        // パネルは人が読む面のため、日本語を \uXXXX へエスケープせずそのまま出す
        private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        private readonly IReadOnlyList<IDebugSectionProvider> _providers;
        private readonly IDebugRegistry<IDebugControl> _controlRegistry;
        private readonly ILogger<DebugPanelModel> _logger;
        private readonly Subject<Unit> _changed = new();
        private bool _disposed;

        public DebugPanelModel(IEnumerable<IDebugSectionProvider> providers, IDebugRegistry<IDebugControl> controlRegistry, ILogger<DebugPanelModel> logger)
        {
            if (providers is null)
                throw new ArgumentNullException(nameof(providers));

            _providers = new List<IDebugSectionProvider>(providers);
            _controlRegistry = controlRegistry ?? throw new ArgumentNullException(nameof(controlRegistry));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            Sections = Array.Empty<DebugPanelSection>();
            Controls = Array.Empty<DebugControlSnapshot>();
        }

        public IReadOnlyList<DebugPanelSection> Sections { get; private set; }

        public IReadOnlyList<DebugControlSnapshot> Controls { get; private set; }

        public Observable<Unit> Changed => _changed;

        public void Refresh()
        {
            var sections = new List<DebugPanelSection>(_providers.Count);
            foreach (var provider in _providers)
            {
                sections.Add(CaptureSection(provider));
            }

            Sections = sections;

            var controls = new List<DebugControlSnapshot>();
            foreach (var control in _controlRegistry.Items)
            {
                controls.Add(control.CaptureSnapshot());
            }

            Controls = controls;
            _changed.OnNext(Unit.Default);
        }

        public DebugControlResult InvokeControl(string id) => Execute(id, static control => control.TryInvoke());

        public DebugControlResult SetControlValue(string id, JsonElement value) => Execute(id, control => control.TrySetValue(value));

        public DebugControlResult CloseControl(string id) => Execute(id, static control => control.TryClose());

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _changed.Dispose();
        }

        private DebugPanelSection CaptureSection(IDebugSectionProvider provider)
        {
            try
            {
                var state = provider.CaptureSnapshot();
                var text = state.ValueKind == JsonValueKind.Undefined ? string.Empty : JsonSerializer.Serialize(state, SerializerOptions);
                return new DebugPanelSection(provider.SectionName, text);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "デバッグ状態の取得に失敗しました (セクション: {SectionName})", provider.SectionName);
                var errorText = JsonSerializer.Serialize(new SectionError(exception.Message), SerializerOptions);
                return new DebugPanelSection(provider.SectionName, errorText);
            }
        }

        private DebugControlResult Execute(string id, Func<IDebugControl, DebugControlResult> operation)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            if (!_controlRegistry.TryGet(id, out var control))
                return DebugControlResult.Fail(DebugControlResult.OperationFailed, $"Control '{id}' is not registered.");

            return operation(control);
        }

        private sealed class SectionError
        {
            public SectionError(string error)
            {
                Error = error;
            }

            public string Error { get; }
        }
    }
}
