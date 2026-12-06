using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Tests
{
    public sealed class ToggleGroupControllerTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("ToggleGroupControllerTestsHost");
            var document = _host.AddComponent<UIDocument>();
            document.panelSettings = _panelSettings;
            _root = document.rootVisualElement;
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null)
            {
                UnityEngine.Object.DestroyImmediate(_host);
                _host = null;
            }

            if (_panelSettings != null)
            {
                UnityEngine.Object.DestroyImmediate(_panelSettings);
                _panelSettings = null;
            }

            _root = null;
        }

        [Test]
        public void SelectAndToggle_EnforcesMutualExclusion()
        {
            var a = new Toggle();
            var b = new Toggle();
            _root!.Add(a);
            _root.Add(b);

            using var group = new ToggleGroupController(allowEmptySelection: false);
            group.Add(a);
            group.Add(b);

            a.value = true;
            Assert.That(group.SelectedToggle.CurrentValue, Is.SameAs(a));
            Assert.That(a.value, Is.True);
            Assert.That(b.value, Is.False);

            b.value = true;
            Assert.That(group.SelectedToggle.CurrentValue, Is.SameAs(b));
            Assert.That(a.value, Is.False);
            Assert.That(b.value, Is.True);

            // AllowEmptySelection = false のため現在選択中のトグルをオフにできない
            b.value = false;
            Assert.That(group.SelectedToggle.CurrentValue, Is.SameAs(b));
            Assert.That(b.value, Is.True);
            Assert.That(group.ClearSelection(), Is.False);
        }

        [Test]
        public void AllowEmptySelection_AllowsTurningOffAndClearSelection()
        {
            var a = new Toggle();
            _root!.Add(a);

            using var group = new ToggleGroupController(allowEmptySelection: true);
            group.Add(a);

            Assert.That(group.Select(a), Is.True);
            Assert.That(group.SelectedToggle.CurrentValue, Is.SameAs(a));

            a.value = false;
            Assert.That(group.SelectedToggle.CurrentValue, Is.Null);

            group.Select(a);
            Assert.That(group.ClearSelection(), Is.True);
            Assert.That(group.SelectedToggle.CurrentValue, Is.Null);
            Assert.That(a.value, Is.False);
        }

        [Test]
        public void Remove_ClearsSelectionWhenSelectedMemberRemoved()
        {
            var a = new Toggle();
            _root!.Add(a);

            using var group = new ToggleGroupController();
            group.Add(a);
            group.Select(a);

            Assert.That(group.Remove(a), Is.True);
            Assert.That(group.SelectedToggle.CurrentValue, Is.Null);
            Assert.That(group.Members, Is.Empty);
        }
    }
}
