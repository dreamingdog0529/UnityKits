using System;
using System.Collections.Generic;
using System.Text.Json;

namespace UnityKits.Debug.Signals
{
    public sealed class SignalScopeBuilder
    {
        private readonly SignalHost _host;
        private readonly List<ISignalSection> _sections = new();
        private readonly List<ISignalNode> _nodes = new();

        internal SignalScopeBuilder(SignalHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        public SignalScopeBuilder AddSection(ISignalSection section)
        {
            if (section is null)
            {
                throw new ArgumentNullException(nameof(section));
            }

            _sections.Add(section);
            return this;
        }

        public SignalScopeBuilder AddSection(string name, Func<JsonElement> capture) =>
            AddSection(SignalSection.Create(name, capture));

        public SignalScopeBuilder AddSection<T>(string name, Func<T> capture, JsonSerializerOptions? options = null) =>
            AddSection(SignalSection.Create(name, capture, options));

        public SignalScopeBuilder AddNode(ISignalNode node)
        {
            if (node is null)
            {
                throw new ArgumentNullException(nameof(node));
            }

            _nodes.Add(node);
            return this;
        }

        public SignalScopeBuilder AddButton(
            string id,
            Action onInvoke,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        ) => AddNode(SignalNode.Button(id, onInvoke, label, isEnabled, parentId));

        public SignalScopeBuilder AddToggle(
            string id,
            Func<bool> getter,
            Action<bool> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        ) => AddNode(SignalNode.Toggle(id, getter, setter, label, isEnabled, parentId));

        public SignalScopeBuilder AddSlider(
            string id,
            double min,
            double max,
            Func<double> getter,
            Action<double> setter,
            double? step = null,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        ) => AddNode(SignalNode.Slider(id, min, max, getter, setter, step, label, isEnabled, parentId));

        public SignalScopeBuilder AddSlider(
            string id,
            SignalRange range,
            Func<double> getter,
            Action<double> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        ) => AddNode(SignalNode.Slider(id, range, getter, setter, label, isEnabled, parentId));

        public SignalScopeBuilder AddSelect(
            string id,
            IReadOnlyList<string> options,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        ) => AddNode(SignalNode.Select(id, options, getter, setter, label, isEnabled, parentId));

        public SignalScopeBuilder AddInput(
            string id,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        ) => AddNode(SignalNode.Input(id, getter, setter, label, isEnabled, parentId));

        public SignalScopeBuilder AddDialog(
            string id,
            Action onClose,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        ) => AddNode(SignalNode.Dialog(id, onClose, label, isEnabled, parentId));

        public IDisposable Build() => _host.RegisterMany(_sections, _nodes);
    }
}
