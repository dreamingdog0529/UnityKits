using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.UI
{
    public sealed class DebugPanelModel
    {
        private static readonly Action<ILogger, string, string, Exception?> _logSectionError = LoggerMessage.Define<
            string,
            string
        >(
            LogLevel.Error,
            new EventId(1, nameof(DebugPanelModel)),
            "Failed to capture debug section '{SectionName}': {Error}"
        );

        private static readonly Action<ILogger, string, string, Exception?> _logCommandFailure = LoggerMessage.Define<
            string,
            string
        >(
            LogLevel.Error,
            new EventId(2, nameof(DebugPanelModel)),
            "Failed to execute debug node '{NodeId}': {Message}"
        );

        private readonly SignalHost _host;
        private readonly ILogger<DebugPanelModel> _logger;
        private SignalStateSnapshot _snapshot;
        private string? _sectionFilter;
        private string? _nodeFilter;

        public DebugPanelModel(SignalHost host, ILogger<DebugPanelModel>? logger = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _logger = logger ?? NullLogger<DebugPanelModel>.Instance;
            _snapshot = new SignalStateSnapshot(
                0,
                DateTimeOffset.MinValue,
                Array.Empty<SignalSectionSnapshot>(),
                Array.Empty<SignalNodeSnapshot>()
            );
        }

        public event Action<SignalStateSnapshot>? SnapshotChanged;

        public event Action<SignalCommandResult>? ResultReceived;

        public SignalStateSnapshot Snapshot => _snapshot;

        public SignalCommandResult? LastResult { get; private set; }

        public string? SectionFilter => _sectionFilter;

        public string? NodeFilter => _nodeFilter;

        public void SetSectionFilter(string? filter)
        {
            var normalized = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
            if (string.Equals(_sectionFilter, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _sectionFilter = normalized;
            SnapshotChanged?.Invoke(_snapshot);
        }

        public void SetNodeFilter(string? filter)
        {
            var normalized = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
            if (string.Equals(_nodeFilter, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _nodeFilter = normalized;
            SnapshotChanged?.Invoke(_snapshot);
        }

        public IReadOnlyList<SignalSectionSnapshot> GetFilteredSections()
        {
            var all = _snapshot.Sections;
            if (string.IsNullOrEmpty(_sectionFilter) || all.Count == 0)
            {
                return all;
            }

            var filtered = new List<SignalSectionSnapshot>(all.Count);
            for (var i = 0; i < all.Count; i++)
            {
                if (all[i].Name.IndexOf(_sectionFilter, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    filtered.Add(all[i]);
                }
            }

            return filtered.AsReadOnly();
        }

        public IReadOnlyList<SignalNodeSnapshot> GetFilteredNodes()
        {
            var all = _snapshot.Nodes;
            if (string.IsNullOrEmpty(_nodeFilter) || all.Count == 0)
            {
                return all;
            }

            var filtered = new List<SignalNodeSnapshot>(all.Count);
            for (var i = 0; i < all.Count; i++)
            {
                var node = all[i];
                if (
                    node.Id.IndexOf(_nodeFilter, StringComparison.OrdinalIgnoreCase) >= 0
                    || node.Label.IndexOf(_nodeFilter, StringComparison.OrdinalIgnoreCase) >= 0
                )
                {
                    filtered.Add(node);
                }
            }

            return filtered.AsReadOnly();
        }

        public SignalStateSnapshot Refresh()
        {
            var snapshot = _host.CaptureSnapshot();
            for (var i = 0; i < snapshot.Sections.Count; i++)
            {
                var section = snapshot.Sections[i];
                if (section.IsError)
                {
                    _logSectionError(_logger, section.Name, section.Error ?? string.Empty, null);
                }
            }

            _snapshot = snapshot;
            SnapshotChanged?.Invoke(snapshot);
            return snapshot;
        }

        public SignalCommandResult Invoke(string nodeId)
        {
            if (nodeId is null)
            {
                throw new ArgumentNullException(nameof(nodeId));
            }

            var result = _host.Invoke(nodeId);
            RecordResult(nodeId, result);
            return result;
        }

        public SignalCommandResult SetValue(string nodeId, SignalValue value)
        {
            if (nodeId is null)
            {
                throw new ArgumentNullException(nameof(nodeId));
            }

            var result = _host.SetValue(nodeId, value);
            RecordResult(nodeId, result);
            return result;
        }

        public SignalCommandResult Close(string nodeId)
        {
            if (nodeId is null)
            {
                throw new ArgumentNullException(nameof(nodeId));
            }

            var result = _host.Close(nodeId);
            RecordResult(nodeId, result);
            return result;
        }

        private void RecordResult(string nodeId, SignalCommandResult result)
        {
            if (result.Status == SignalCommandStatus.Failed)
            {
                _logCommandFailure(_logger, nodeId, result.Result.Message ?? result.Result.ErrorCode ?? "Failed", null);
            }

            LastResult = result;
            ResultReceived?.Invoke(result);
        }
    }
}
