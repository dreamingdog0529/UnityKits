using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using R3;

namespace UnityKits.Debug.UI
{
    public sealed class DebugPanelModel : IDisposable
    {
        private readonly Func<IReadOnlyList<IDebugSection>> _sectionProvider;
        private readonly DebugControlRegistry? _controls;
        private readonly ILogger<DebugPanelModel> _logger;
        private readonly ReactiveProperty<DebugSnapshot> _snapshot;
        private bool _disposed;

        public DebugPanelModel(DebugHub hub, ILogger<DebugPanelModel>? logger = null)
            : this(hub is null ? throw new ArgumentNullException(nameof(hub)) : hub.Sections, hub.Controls, logger) { }

        public DebugPanelModel(DebugSectionRegistry sections, DebugControlRegistry? controls = null, ILogger<DebugPanelModel>? logger = null)
        {
            if (sections is null)
                throw new ArgumentNullException(nameof(sections));

            _sectionProvider = () => sections.Sections;
            _controls = controls;
            _logger = logger ?? NullLogger<DebugPanelModel>.Instance;
            _snapshot = new ReactiveProperty<DebugSnapshot>(DebugSnapshot.Capture(Array.Empty<IDebugSection>()));
        }

        public DebugPanelModel(IEnumerable<IDebugSection> sections, DebugControlRegistry? controls = null, ILogger<DebugPanelModel>? logger = null)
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

            _sectionProvider = () => sectionList;
            _controls = controls;
            _logger = logger ?? NullLogger<DebugPanelModel>.Instance;
            _snapshot = new ReactiveProperty<DebugSnapshot>(DebugSnapshot.Capture(Array.Empty<IDebugSection>()));
        }

        public ReadOnlyReactiveProperty<DebugSnapshot> Snapshot => _snapshot;

        public DebugSnapshot Refresh()
        {
            ThrowIfDisposed();

            var snapshot = DebugSnapshot.Capture(_sectionProvider(), _controls);
            for (var i = 0; i < snapshot.Sections.Count; i++)
            {
                var section = snapshot.Sections[i];
                if (section.IsError)
                {
                    _logger.LogError(section.Exception, "Failed to capture debug section '{SectionName}'.", section.Name);
                }
            }

            _snapshot.Value = snapshot;
            return snapshot;
        }

        public DebugControlResult Invoke(string id)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));
            ThrowIfDisposed();

            if (_controls is null)
                return DebugControlResult.Fail(DebugControlError.NotFound, $"Control '{id}' is not registered.");

            var result = _controls.Invoke(id);
            if (result.Error == DebugControlError.OperationFailed)
            {
                _logger.LogError(result.Exception, "Failed to invoke debug control '{ControlId}'.", id);
            }

            return result;
        }

        public DebugControlResult SetValue(string id, JsonElement value)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));
            ThrowIfDisposed();

            if (_controls is null)
                return DebugControlResult.Fail(DebugControlError.NotFound, $"Control '{id}' is not registered.");

            var result = _controls.SetValue(id, value);
            if (result.Error == DebugControlError.OperationFailed)
            {
                _logger.LogError(result.Exception, "Failed to set value for debug control '{ControlId}'.", id);
            }

            return result;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _snapshot.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(DebugPanelModel));
        }
    }
}
