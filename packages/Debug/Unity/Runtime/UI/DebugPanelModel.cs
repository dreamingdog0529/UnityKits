using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnityKits.Debug.UI
{
    public sealed class DebugPanelModel
    {
        private readonly Func<DebugSnapshot> _snapshotProvider;
        private readonly DebugControlRegistry? _controls;
        private readonly ILogger<DebugPanelModel> _logger;
        private DebugSnapshot _snapshot;
        private string? _sectionFilter;
        private string? _controlFilter;

        public DebugPanelModel(DebugHub hub, ILogger<DebugPanelModel>? logger = null)
        {
            if (hub is null)
                throw new ArgumentNullException(nameof(hub));

            _snapshotProvider = hub.CaptureSnapshot;
            _controls = hub.Controls;
            _logger = logger ?? NullLogger<DebugPanelModel>.Instance;
            _snapshot = DebugSnapshot.Capture(Array.Empty<IDebugSection>());
        }

        public DebugPanelModel(
            DebugSectionRegistry sections,
            DebugControlRegistry? controls = null,
            ILogger<DebugPanelModel>? logger = null
        )
        {
            if (sections is null)
                throw new ArgumentNullException(nameof(sections));

            _snapshotProvider = () => DebugSnapshot.Capture(sections.Sections, controls);
            _controls = controls;
            _logger = logger ?? NullLogger<DebugPanelModel>.Instance;
            _snapshot = DebugSnapshot.Capture(Array.Empty<IDebugSection>());
        }

        public DebugPanelModel(
            IEnumerable<IDebugSection> sections,
            DebugControlRegistry? controls = null,
            ILogger<DebugPanelModel>? logger = null
        )
        {
            if (sections is null)
                throw new ArgumentNullException(nameof(sections));

            var sectionList = new List<IDebugSection>();
            foreach (var section in sections)
            {
                if (section is null)
                    throw new ArgumentException("Sections must not contain null.", nameof(sections));

                sectionList.Add(section);
            }

            _snapshotProvider = () => DebugSnapshot.Capture(sectionList, controls);
            _controls = controls;
            _logger = logger ?? NullLogger<DebugPanelModel>.Instance;
            _snapshot = DebugSnapshot.Capture(Array.Empty<IDebugSection>());
        }

        public event Action<DebugSnapshot>? SnapshotChanged;

        public event Action<DebugControlResult>? ResultReceived;

        public DebugSnapshot Snapshot => _snapshot;

        public DebugControlResult? LastResult { get; private set; }

        public string? SectionFilter => _sectionFilter;

        public string? ControlFilter => _controlFilter;

        public void SetSectionFilter(string? filter)
        {
            var normalized = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
            if (string.Equals(_sectionFilter, normalized, StringComparison.Ordinal))
                return;

            _sectionFilter = normalized;
            SnapshotChanged?.Invoke(_snapshot);
        }

        public void SetControlFilter(string? filter)
        {
            var normalized = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
            if (string.Equals(_controlFilter, normalized, StringComparison.Ordinal))
                return;

            _controlFilter = normalized;
            SnapshotChanged?.Invoke(_snapshot);
        }

        public IReadOnlyList<DebugSectionSnapshot> GetFilteredSections()
        {
            var all = _snapshot.Sections;
            if (string.IsNullOrEmpty(_sectionFilter) || all.Count == 0)
                return all;

            var filtered = new List<DebugSectionSnapshot>(all.Count);
            for (var i = 0; i < all.Count; i++)
            {
                if (all[i].Name.IndexOf(_sectionFilter, StringComparison.OrdinalIgnoreCase) >= 0)
                    filtered.Add(all[i]);
            }

            return filtered.AsReadOnly();
        }

        public IReadOnlyList<DebugControlSnapshot> GetFilteredControls()
        {
            var all = _snapshot.Controls;
            if (string.IsNullOrEmpty(_controlFilter) || all.Count == 0)
                return all;

            var filtered = new List<DebugControlSnapshot>(all.Count);
            for (var i = 0; i < all.Count; i++)
            {
                var control = all[i];
                if (
                    control.Id.IndexOf(_controlFilter, StringComparison.OrdinalIgnoreCase) >= 0
                    || control.Label.IndexOf(_controlFilter, StringComparison.OrdinalIgnoreCase) >= 0
                )
                {
                    filtered.Add(control);
                }
            }

            return filtered.AsReadOnly();
        }

        public DebugSnapshot Refresh()
        {
            var snapshot = _snapshotProvider();
            for (var i = 0; i < snapshot.Sections.Count; i++)
            {
                var section = snapshot.Sections[i];
                if (section.IsError)
                {
                    _logger.LogError(
                        section.Exception,
                        "Failed to capture debug section '{SectionName}'.",
                        section.Name
                    );
                }
            }

            _snapshot = snapshot;
            SnapshotChanged?.Invoke(snapshot);
            return snapshot;
        }

        public DebugControlResult Invoke(string id)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            var result = _controls is null
                ? DebugControlResult.Fail(DebugControlError.NotFound, $"Control '{id}' is not registered.")
                : _controls.Invoke(id);

            if (result.Error == DebugControlError.OperationFailed)
            {
                _logger.LogError(result.Exception, "Failed to invoke debug control '{ControlId}'.", id);
            }

            LastResult = result;
            ResultReceived?.Invoke(result);
            return result;
        }

        public DebugControlResult SetValue(string id, JsonElement value)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            var result = _controls is null
                ? DebugControlResult.Fail(DebugControlError.NotFound, $"Control '{id}' is not registered.")
                : _controls.SetValue(id, value);

            if (result.Error == DebugControlError.OperationFailed)
            {
                _logger.LogError(result.Exception, "Failed to set value for debug control '{ControlId}'.", id);
            }

            LastResult = result;
            ResultReceived?.Invoke(result);
            return result;
        }

        public DebugControlResult SetValue<T>(string id, T value)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            JsonElement element;
            try
            {
                element = JsonSerializer.SerializeToElement(value);
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException or NotSupportedException)
            {
                var result = DebugControlResult.Fail(DebugControlError.InvalidValue, ex.Message);
                _logger.LogWarning(ex, "Failed to serialize value for debug control '{ControlId}'.", id);
                LastResult = result;
                ResultReceived?.Invoke(result);
                return result;
            }

            return SetValue(id, element);
        }
    }
}
