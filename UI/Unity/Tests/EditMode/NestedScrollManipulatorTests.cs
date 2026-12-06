using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Tests
{
    public sealed class NestedScrollManipulatorTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("NestedScrollManipulatorTestsHost");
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
        public void WheelAtEdge_ForwardsScrollToParentScrollView()
        {
            var parent = new ScrollView(ScrollViewMode.Vertical);
            parent.verticalScroller.lowValue = 0f;
            parent.verticalScroller.highValue = 500f;
            parent.scrollOffset = new Vector2(0f, 100f);

            var child = new ScrollView(ScrollViewMode.Vertical);
            child.verticalScroller.lowValue = 0f;
            child.verticalScroller.highValue = 100f;
            child.verticalScroller.value = 100f;
            child.AddManipulator(new NestedScrollManipulator());

            parent.Add(child);
            _root!.Add(parent);

            using (var wheelDown = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, delta = new Vector2(0f, 2f) }))
            {
                wheelDown.target = child;
                child.SendEvent(wheelDown);
            }

            Assert.That(parent.scrollOffset.y, Is.GreaterThan(100f));
        }

        [Test]
        public void WheelAwayFromEdge_DoesNotForwardToParent()
        {
            var parent = new ScrollView(ScrollViewMode.Vertical);
            parent.verticalScroller.lowValue = 0f;
            parent.verticalScroller.highValue = 500f;
            parent.scrollOffset = new Vector2(0f, 100f);

            var child = new ScrollView(ScrollViewMode.Vertical);
            child.verticalScroller.lowValue = 0f;
            child.verticalScroller.highValue = 100f;
            child.verticalScroller.value = 50f;
            child.AddManipulator(new NestedScrollManipulator());

            parent.Add(child);
            _root!.Add(parent);

            using (var wheelDown = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, delta = new Vector2(0f, 2f) }))
            {
                wheelDown.target = child;
                child.SendEvent(wheelDown);
            }

            Assert.That(parent.scrollOffset.y, Is.EqualTo(100f));
        }
    }
}
