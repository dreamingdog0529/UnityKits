using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Tests
{
    public sealed class FocusScopeManipulatorTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("FocusScopeManipulatorTestsHost");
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
        public void NavigationMove_WithoutWrapAround_StaysWithinScope()
        {
            var scope = new VisualElement();
            var outside = new Button { name = "outside", focusable = true };
            var first = new Button { name = "first", focusable = true };
            var second = new Button { name = "second", focusable = true };
            scope.Add(first);
            scope.Add(second);
            _root!.Add(scope);
            _root.Add(outside);

            var manipulator = new FocusScopeManipulator(wrapAround: false);
            scope.AddManipulator(manipulator);
            first.Focus();
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(first));

            Assert.That(manipulator.TryHandleNavigationMove(first, NavigationMoveEvent.Direction.Down), Is.True);
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(second));

            Assert.That(manipulator.TryHandleNavigationMove(second, NavigationMoveEvent.Direction.Down), Is.True);
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(second));

            Assert.That(manipulator.TryHandleNavigationMove(second, NavigationMoveEvent.Direction.Up), Is.True);
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(first));

            Assert.That(manipulator.TryHandleNavigationMove(first, NavigationMoveEvent.Direction.Up), Is.True);
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(first));
        }

        [Test]
        public void NavigationMove_WithWrapAround_LoopsInsideScope()
        {
            var scope = new VisualElement();
            var first = new Button { name = "first", focusable = true };
            var second = new Button { name = "second", focusable = true };
            scope.Add(first);
            scope.Add(second);
            _root!.Add(scope);

            var manipulator = new FocusScopeManipulator(wrapAround: true);
            scope.AddManipulator(manipulator);
            first.Focus();

            Assert.That(manipulator.TryHandleNavigationMove(first, NavigationMoveEvent.Direction.Up), Is.True);
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(second));

            Assert.That(manipulator.TryHandleNavigationMove(second, NavigationMoveEvent.Direction.Down), Is.True);
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(first));
        }

        [Test]
        public void ExplicitNavigation_MovesToConfiguredTarget_AndIgnoresOutsideScope()
        {
            var scope = new VisualElement();
            var a = new Button { name = "a", focusable = true };
            var b = new Button { name = "b", focusable = true };
            var c = new Button { name = "c", focusable = true };
            var outside = new Button { name = "outside", focusable = true };
            scope.Add(a);
            scope.Add(b);
            scope.Add(c);
            _root!.Add(scope);
            _root.Add(outside);

            a.SetExplicitNavigation(new ExplicitFocusNavigation { Right = c, Left = outside });
            var manipulator = new FocusScopeManipulator(wrapAround: false);
            scope.AddManipulator(manipulator);

            a.Focus();
            Assert.That(manipulator.TryHandleNavigationMove(a, NavigationMoveEvent.Direction.Right), Is.True);
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(c));

            a.Focus();
            Assert.That(manipulator.TryHandleNavigationMove(a, NavigationMoveEvent.Direction.Left), Is.True);
            Assert.That(_root.focusController?.focusedElement, Is.EqualTo(a));
        }
    }
}
