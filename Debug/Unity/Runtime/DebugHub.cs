using System;
using System.Collections.Generic;
using System.Text.Json;

namespace UnityKits.Debug
{
    // セクションとコントロールの動的登録・スナップショット取得・操作ディスパッチを 1 つの入口へまとめるハブ
    public sealed class DebugHub
    {
        public DebugHub()
            : this(new DebugSectionRegistry(), new DebugControlRegistry()) { }

        public DebugHub(DebugSectionRegistry sections, DebugControlRegistry controls)
        {
            Sections = sections ?? throw new ArgumentNullException(nameof(sections));
            Controls = controls ?? throw new ArgumentNullException(nameof(controls));
        }

        public event Action<DebugSnapshot>? SnapshotCaptured;

        public event Action<DebugControlExecution>? ControlExecuted
        {
            add => Controls.ControlExecuted += value;
            remove => Controls.ControlExecuted -= value;
        }

        public event Action? Changed
        {
            add
            {
                Sections.Changed += value;
                Controls.Changed += value;
            }
            remove
            {
                Sections.Changed -= value;
                Controls.Changed -= value;
            }
        }

        public DebugSectionRegistry Sections { get; }

        public DebugControlRegistry Controls { get; }

        public DebugRegistrationBuilder Scope() => new(this);

        public IDisposable RegisterSection(IDebugSection section) => Sections.Register(section);

        public IDisposable RegisterControl(DebugControl control) => Controls.Register(control);

        public IDisposable Register(IDebugSection section, params DebugControl[] controls)
        {
            if (controls is null)
                throw new ArgumentNullException(nameof(controls));

            return Register(section, (IEnumerable<DebugControl>)controls);
        }

        public IDisposable Register(IDebugSection section, IEnumerable<DebugControl> controls)
        {
            if (section is null)
                throw new ArgumentNullException(nameof(section));
            if (controls is null)
                throw new ArgumentNullException(nameof(controls));

            return RegisterMany(new[] { section }, controls);
        }

        public DebugSnapshot CaptureSnapshot()
        {
            var snapshot = DebugSnapshot.Capture(Sections.Sections, Controls);
            SnapshotCaptured?.Invoke(snapshot);
            return snapshot;
        }

        public string CaptureJson(bool indented = false) => CaptureSnapshot().ToJson(indented);

        public DebugSectionSnapshot? CaptureSection(string name) => Sections.CaptureSection(name);

        public DebugControlResult Invoke(string id) => Controls.Invoke(id);

        public DebugControlResult SetValue(string id, JsonElement value) => Controls.SetValue(id, value);

        public DebugControlResult SetValue<T>(string id, T value) => Controls.SetValue(id, value);

        internal IDisposable RegisterMany(IEnumerable<IDebugSection> sections, IEnumerable<DebugControl> controls)
        {
            var registrations = new List<IDisposable>();
            try
            {
                foreach (var section in sections)
                {
                    if (section is null)
                        throw new ArgumentException("Sections must not contain null.", nameof(sections));

                    registrations.Add(Sections.Register(section));
                }

                foreach (var control in controls)
                {
                    if (control is null)
                        throw new ArgumentException("Controls must not contain null.", nameof(controls));

                    registrations.Add(Controls.Register(control));
                }

                return new CompositeRegistration(registrations);
            }
            catch
            {
                DisposeReverse(registrations);
                throw;
            }
        }

        private static void DisposeReverse(List<IDisposable> registrations)
        {
            for (var i = registrations.Count - 1; i >= 0; i--)
            {
                registrations[i].Dispose();
            }
        }

        private sealed class CompositeRegistration : IDisposable
        {
            private List<IDisposable>? _registrations;

            public CompositeRegistration(List<IDisposable> registrations)
            {
                _registrations = registrations;
            }

            public void Dispose()
            {
                var registrations = _registrations;
                if (registrations is null)
                    return;

                _registrations = null;
                DisposeReverse(registrations);
            }
        }
    }
}
