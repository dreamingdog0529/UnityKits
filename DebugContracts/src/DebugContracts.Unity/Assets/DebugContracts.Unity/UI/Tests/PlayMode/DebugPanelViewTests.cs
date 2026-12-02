using System.Collections;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace UnityKits.DebugContracts.UI.Tests
{
    public sealed class DebugPanelViewTests
    {
        [UnityTest]
        public IEnumerator Show_DisplaysSectionsAndControls_AndWidgetsReachControls()
        {
            var button = new TestButton("test.button");
            var toggle = new TestToggle("test.toggle");
            var registry = new DebugRegistry<IDebugControl>();
            using var buttonRegistration = registry.Register(button);
            using var toggleRegistration = registry.Register(toggle);

            var model = new DebugPanelModel(new IDebugStateProvider[] { new StubProvider("sample", new SampleState { Message = "パネル表示" }) }, registry, NullLogger<DebugPanelModel>.Instance);

            var gameObject = new GameObject("DebugPanelViewTests", typeof(DebugPanelView));
            var view = gameObject.GetComponent<DebugPanelView>();
            view.Initialize(model);
            view.Show();
            yield return null;

            Assert.That(view.IsVisible, Is.True);
            Assert.That(view.DisplayedSectionText, Does.Contain("パネル表示"));
            Assert.That(view.DisplayedControlCount, Is.EqualTo(2));

            var buttonRow = FindDescendant(gameObject.transform, "Control_test.button");
            Assert.That(buttonRow, Is.Not.Null);
            buttonRow!.GetComponentInChildren<Button>().onClick.Invoke();
            Assert.That(button.Invocations, Is.EqualTo(1));

            yield return null;

            var toggleRow = FindDescendant(gameObject.transform, "Control_test.toggle");
            Assert.That(toggleRow, Is.Not.Null);
            toggleRow!.GetComponentInChildren<Toggle>().isOn = true;
            Assert.That(toggle.Value, Is.True);

            view.Toggle();
            Assert.That(view.IsVisible, Is.False);

            model.Dispose();
            UnityEngine.Object.Destroy(gameObject);
        }

        private static Transform? FindDescendant(Transform parent, string name)
        {
            foreach (Transform child in parent)
            {
                if (child.name == name)
                    return child;

                var found = FindDescendant(child, name);
                if (found != null)
                    return found;
            }

            return null;
        }

        private sealed class SampleState
        {
            public string Message { get; set; } = string.Empty;
        }

        private sealed class StubProvider : IDebugStateProvider
        {
            private readonly object _state;

            public StubProvider(string sectionName, object state)
            {
                SectionName = sectionName;
                _state = state;
            }

            public string SectionName { get; }

            public JsonElement CaptureState() => JsonSerializer.SerializeToElement(_state);
        }

        private sealed class TestButton : ButtonControlBase
        {
            public TestButton(string id)
                : base(id) { }

            public int Invocations { get; private set; }

            protected override DebugControlResult OnInvoke()
            {
                Invocations++;
                return DebugControlResult.Ok;
            }
        }

        private sealed class TestToggle : ToggleControlBase
        {
            public TestToggle(string id)
                : base(id) { }
        }
    }
}
