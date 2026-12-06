using System;
using System.Collections;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityKits.UI.R3;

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
                var panelRenderer = host.AddComponent<PanelRenderer>();
                panelRenderer.panelSettings = settings;
                VisualElement? root = null;
                using var reload = panelRenderer.BindReload(r => root = r);
                yield return null;

                Assert.That(root, Is.Not.Null);
                var button = new Button { focusable = true };
                root!.Add(button);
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
        public IEnumerator UiInputBlockerAndFocusScope_WorkTogetherOnLivePanel()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            var host = new GameObject("UiToolkitFocusIntegrationHost");
            try
            {
                var panelRenderer = host.AddComponent<PanelRenderer>();
                panelRenderer.panelSettings = settings;
                VisualElement? root = null;
                using var reload = panelRenderer.BindReload(r => root = r);
                yield return null;

                Assert.That(root, Is.Not.Null);
                var panel = new VisualElement();
                var first = new Button { name = "first", focusable = true };
                var second = new Button { name = "second", focusable = true };
                panel.Add(first);
                panel.Add(second);
                panel.AddManipulator(new FocusScopeManipulator(wrapAround: true));
                root!.Add(panel);

                using var blocker = new UiInputBlocker(panel);
                yield return null;

                first.Focus();
                Assert.That(root.focusController?.focusedElement, Is.EqualTo(first));

                using (var move = NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Down))
                {
                    move.target = first;
                    first.SendEvent(move);
                }

                Assert.That(root.focusController?.focusedElement, Is.EqualTo(second));

                blocker.IsBlocked = true;
                Assert.That(root.focusController?.focusedElement, Is.Not.EqualTo(second));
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
