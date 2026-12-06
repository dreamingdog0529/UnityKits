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

        public DebugSectionRegistry Sections { get; }

        public DebugControlRegistry Controls { get; }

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

            var registrations = new List<IDisposable>();
            try
            {
                registrations.Add(Sections.Register(section));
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

        public DebugSnapshot CaptureSnapshot() => DebugSnapshot.Capture(Sections.Sections, Controls);

        public DebugSectionSnapshot? CaptureSection(string name) => Sections.CaptureSection(name);

        public DebugControlResult Invoke(string id) => Controls.Invoke(id);

        public DebugControlResult SetValue(string id, JsonElement value) => Controls.SetValue(id, value);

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
