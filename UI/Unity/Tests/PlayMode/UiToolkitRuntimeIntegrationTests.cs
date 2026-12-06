using System;
using System.Collections;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace UnityKits.UI.Tests
{
    public sealed class UiToolkitRuntimeIntegrationTests
    {
        [UnityTest]
        public IEnumerator ClickedAsObservable_FirstAsyncCompletesWithoutHangingWhenElementDetached()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            var host = new GameObject("UiToolkitRuntimeIntegrationHost");
            try
            {
                var document = host.AddComponent<UIDocument>();
                document.panelSettings = settings;
                var button = new Button { focusable = true };
                document.rootVisualElement.Add(button);
                yield return null;

                var waitTask = button.ClickedAsObservable().FirstAsync();
                Assert.That(waitTask.IsCompleted, Is.False);

                button.RemoveFromHierarchy();
                yield return null;

                Assert.That(waitTask.IsCompleted, Is.True);
                Assert.That(waitTask.IsFaulted, Is.True);
                Assert.That(waitTask.Exception?.InnerException, Is.InstanceOf<InvalidOperationException>());
            }
            finally
            {
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(settings);
            }
        }

        [UnityTest]
        public IEnumerator UiGroupAndFocusScope_WorkTogetherOnLivePanel()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            var host = new GameObject("UiToolkitFocusIntegrationHost");
            try
            {
                var document = host.AddComponent<UIDocument>();
                document.panelSettings = settings;

                var panel = new VisualElement();
                var first = new Button { name = "first", focusable = true };
                var second = new Button { name = "second", focusable = true };
                panel.Add(first);
                panel.Add(second);
                panel.AddManipulator(new FocusScopeManipulator(wrapAround: true));
                document.rootVisualElement.Add(panel);

                using var group = new UiGroup(panel);
                yield return null;

                first.Focus();
                Assert.That(document.rootVisualElement.focusController?.focusedElement, Is.EqualTo(first));

                using (var move = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Down))
                {
                    move.target = first;
                    first.SendEvent(move);
                }

                Assert.That(document.rootVisualElement.focusController?.focusedElement, Is.EqualTo(second));

                group.IsInputBlocked = true;
                Assert.That(document.rootVisualElement.focusController?.focusedElement, Is.Not.EqualTo(second));
                Assert.That(second.AcceptsInput(), Is.False);
            }
            finally
            {
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(settings);
            }
        }
    }
}
