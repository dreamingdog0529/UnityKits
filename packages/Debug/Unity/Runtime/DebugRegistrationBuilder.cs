using System;
using System.Collections.Generic;
using System.Text.Json;

namespace UnityKits.Debug
{
    // 複数のセクションとコントロールを Fluent にまとめて登録し、一括解除できるビルダー
    public sealed class DebugRegistrationBuilder
    {
        private readonly DebugHub _hub;
        private readonly List<IDebugSection> _sections = new();
        private readonly List<DebugControl> _controls = new();

        internal DebugRegistrationBuilder(DebugHub hub)
        {
            _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        }

        public DebugRegistrationBuilder AddSection(IDebugSection section)
        {
            if (section is null)
                throw new ArgumentNullException(nameof(section));

            _sections.Add(section);
            return this;
        }

        public DebugRegistrationBuilder AddSection(string name, Func<JsonElement> capture) =>
            AddSection(DebugSection.Create(name, capture));

        public DebugRegistrationBuilder AddSection<T>(
            string name,
            Func<T> capture,
            JsonSerializerOptions? options = null
        ) => AddSection(DebugSection.Create(name, capture, options));

        public DebugRegistrationBuilder AddControl(DebugControl control)
        {
            if (control is null)
                throw new ArgumentNullException(nameof(control));

            _controls.Add(control);
            return this;
        }

        public DebugRegistrationBuilder AddButton(
            string id,
            Action onInvoke,
            string? label = null,
            Func<bool>? isInteractable = null
        ) => AddControl(new DebugButton(id, onInvoke, label, isInteractable));

        public DebugRegistrationBuilder AddToggle(
            string id,
            Func<bool> getter,
            Action<bool> setter,
            string? label = null,
            Func<bool>? isInteractable = null
        ) => AddControl(new DebugToggle(id, getter, setter, label, isInteractable));

        public DebugRegistrationBuilder AddSlider(
            string id,
            double min,
            double max,
            Func<double> getter,
            Action<double> setter,
            double? step = null,
            string? label = null,
            Func<bool>? isInteractable = null
        ) => AddControl(new DebugSlider(id, min, max, getter, setter, step, label, isInteractable));

        public DebugRegistrationBuilder AddSlider(
            string id,
            DebugRange range,
            Func<double> getter,
            Action<double> setter,
            string? label = null,
            Func<bool>? isInteractable = null
        ) => AddControl(new DebugSlider(id, range, getter, setter, label, isInteractable));

        public DebugRegistrationBuilder AddSelect(
            string id,
            IReadOnlyList<string> options,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isInteractable = null
        ) => AddControl(new DebugSelect(id, options, getter, setter, label, isInteractable));

        public DebugRegistrationBuilder AddInput(
            string id,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isInteractable = null
        ) => AddControl(new DebugInput(id, getter, setter, label, isInteractable));

        public IDisposable Build() => _hub.RegisterMany(_sections, _controls);
    }
}
