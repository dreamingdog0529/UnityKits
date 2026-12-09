using System.Collections;
using System.Threading;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityKits.UI.R3;
#if UNITY_EDITOR
using UnityEditor;
#endif
#if UNITYKITS_UI_NAVIGATION
using UnityKits.UI.Navigation;
#endif

namespace UnityKits.UI.Tests
{
    public sealed class UiPanelLifecyclePlayModeTests
    {
        [UnityTest]
        public IEnumerator PanelRenderer_BindReload_FiresOncePerVersionAndProvidesRoot()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            var host = new GameObject("PanelRendererBindReloadTest");
            try
            {
                var panelRenderer = host.AddComponent<PanelRenderer>();
                panelRenderer.panelSettings = settings;

                var reloadCount = 0;
                VisualElement? capturedRoot = null;
                using var binding = panelRenderer.BindReload(root =>
                {
                    reloadCount++;
                    capturedRoot = root;
                });

                yield return null;

                Assert.That(reloadCount, Is.EqualTo(1));
                Assert.That(capturedRoot, Is.Not.Null);
            }
            finally
            {
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(settings);
            }
        }

#if UNITYKITS_UI_NAVIGATION
        [UnityTest]
        public IEnumerator PanelScreenPresentation_WithPanelRenderer_AppliesStateOnReload()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            var host = new GameObject("PanelScreenPresentationPlayModeTest");
            try
            {
                var panelRenderer = host.AddComponent<PanelRenderer>();
                panelRenderer.panelSettings = settings;

                using var presentation = new PanelScreenPresentation(panelRenderer, hideWithDisplayNone: true);
                presentation.HideAsync(CancellationToken.None).GetAwaiter().GetResult();
                yield return null;

                Assert.That(presentation.Root.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(presentation.Root.ClassListContains(PanelScreenPresentation.HiddenClassName), Is.True);
                Assert.That(presentation.Root.AcceptsInput(), Is.False);

                presentation.ShowAsync(CancellationToken.None).GetAwaiter().GetResult();
                Assert.That(presentation.Root.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(presentation.Root.ClassListContains(PanelScreenPresentation.HiddenClassName), Is.False);
                Assert.That(presentation.Root.AcceptsInput(), Is.True);
            }
            finally
            {
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(settings);
            }
        }
#endif

#if UNITY_EDITOR
        [UnityTest]
        public IEnumerator VisualElementReference_BindWhileResolved_BindsAndDisposesAcrossReload()
        {
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                "Packages/com.dreamingdog0529.ui/Tests/PlayMode/PanelRendererTestFixture.uxml"
            );
            Assert.That(uxml, Is.Not.Null);

            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            var host = new GameObject("VisualElementReferenceBindTest");
            var subject = new Subject<string>();
            var resolvedCount = 0;
            var disposedCount = 0;
            string? lastButtonText = null;

            try
            {
                var panelRenderer = host.AddComponent<PanelRenderer>();
                panelRenderer.panelSettings = settings;
                panelRenderer.visualTreeAsset = uxml;

                using var reference = new VisualElementReference<Button>(panelRenderer, new AuthoringIdPath(101));
                using var binding = reference.BindWhileResolved(
                    (button, disposables) =>
                    {
                        resolvedCount++;
                        subject
                            .Subscribe(text =>
                            {
                                button.text = text;
                                lastButtonText = button.text;
                            })
                            .AddTo(disposables);
                        Disposable.Create(() => disposedCount++).AddTo(disposables);
                    }
                );

                yield return null;
                yield return null;

                Assert.That(resolvedCount, Is.GreaterThanOrEqualTo(1));
                subject.OnNext("Updated");
                Assert.That(lastButtonText, Is.EqualTo("Updated"));

                int beforeUnloadDisposed = disposedCount;
                panelRenderer.visualTreeAsset = null;
                yield return null;

                Assert.That(disposedCount, Is.GreaterThan(beforeUnloadDisposed));
                subject.OnNext("ShouldNotApply");
                Assert.That(lastButtonText, Is.EqualTo("Updated"));
            }
            finally
            {
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(settings);
            }
        }
#endif
    }
}
