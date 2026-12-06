using System.Collections;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using VContainer;
using VContainer.Unity;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace UnityKits.UI.Tests
{
    public sealed class UiDocumentScopeTests
    {
        [UnityTest]
        public IEnumerator UiDocumentScope_RegistersDocumentAndRootElement_AndInjectsPresenter()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            var host = new GameObject("UiDocumentScopeTest");
            host.SetActive(false);
            try
            {
                var document = host.AddComponent<UIDocument>();
                document.panelSettings = settings;
                var scope = host.AddComponent<TestScreenScope>();
                host.SetActive(true);
                yield return null;

                Assert.That(scope.Document, Is.SameAs(document));
                Assert.That(scope.RootVisualElement, Is.Not.Null);

                var presenter = scope.Container.Resolve<TestPresenter>();
                Assert.That(presenter.Document, Is.SameAs(document));
                Assert.That(presenter.Root, Is.SameAs(document.rootVisualElement));
                Assert.That(presenter.Scope, Is.SameAs(scope));
                Assert.That(presenter.Initialized, Is.True);
            }
            finally
            {
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(settings);
            }
        }

        [UnityTest]
        public IEnumerator UiDocumentScope_ResolvesParentFromAncestorLifetimeScope()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            var parentObject = new GameObject("ParentScope", typeof(ParentTestScope));
            var childObject = new GameObject("ChildScope");
            childObject.SetActive(false);
            try
            {
                childObject.transform.SetParent(parentObject.transform, false);
                var document = childObject.AddComponent<UIDocument>();
                document.panelSettings = settings;
                var childScope = childObject.AddComponent<ChildDependentScope>();
                childObject.SetActive(true);
                yield return null;

                var service = childScope.Container.Resolve<ParentService>();
                Assert.That(service.Tag, Is.EqualTo("from-parent"));
            }
            finally
            {
                UnityEngine.Object.Destroy(parentObject);
                UnityEngine.Object.Destroy(settings);
            }
        }

        [UnityTest]
        public IEnumerator UiDocumentScope_RegistersPanelRendererAndRootElement()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            var host = new GameObject("UiDocumentScopePanelRendererTest");
            host.SetActive(false);
            try
            {
                var panelRenderer = host.AddComponent<PanelRenderer>();
                panelRenderer.panelSettings = settings;
                var scope = host.AddComponent<PanelRendererScreenScope>();
                host.SetActive(true);
                yield return null;

                Assert.That(scope.PanelRenderer, Is.SameAs(panelRenderer));
                Assert.That(scope.PanelComponent, Is.SameAs(panelRenderer));
                Assert.That(scope.RootVisualElement, Is.Not.Null);

                var presenter = scope.Container.Resolve<PanelRendererTestPresenter>();
                Assert.That(presenter.PanelRenderer, Is.SameAs(panelRenderer));
                Assert.That(presenter.PanelComponent, Is.SameAs(panelRenderer));
                Assert.That(presenter.Root, Is.SameAs(scope.RootVisualElement));
                Assert.That(presenter.Initialized, Is.True);
            }
            finally
            {
                UnityEngine.Object.Destroy(host);
                UnityEngine.Object.Destroy(settings);
            }
        }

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

                // VisualTreeAsset を外すと Unloaded が発火し購読が自動解放される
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

        private sealed class PanelRendererTestPresenter : IInitializable
        {
            public PanelRendererTestPresenter(
                PanelRenderer panelRenderer,
                IPanelComponent panelComponent,
                VisualElement root
            )
            {
                PanelRenderer = panelRenderer;
                PanelComponent = panelComponent;
                Root = root;
            }

            public PanelRenderer PanelRenderer { get; }

            public IPanelComponent PanelComponent { get; }

            public VisualElement Root { get; }

            public bool Initialized { get; private set; }

            public void Initialize() => Initialized = true;
        }

        private sealed class PanelRendererScreenScope : UiDocumentScope
        {
            protected override void ConfigureScope(IContainerBuilder builder)
            {
                builder.RegisterEntryPoint<PanelRendererTestPresenter>().AsSelf();
            }
        }

        private sealed class TestPresenter : IInitializable
        {
            public TestPresenter(UIDocument document, VisualElement root, UiDocumentScope scope)
            {
                Document = document;
                Root = root;
                Scope = scope;
            }

            public UIDocument Document { get; }

            public VisualElement Root { get; }

            public UiDocumentScope Scope { get; }

            public bool Initialized { get; private set; }

            public void Initialize() => Initialized = true;
        }

        private sealed class TestScreenScope : UiDocumentScope
        {
            protected override void ConfigureScope(IContainerBuilder builder)
            {
                builder.RegisterEntryPoint<TestPresenter>().AsSelf();
            }
        }

        private sealed class ParentService
        {
            public string Tag => "from-parent";
        }

        private sealed class ParentTestScope : LifetimeScope
        {
            protected override void Configure(IContainerBuilder builder)
            {
                builder.Register<ParentService>(Lifetime.Singleton);
            }
        }

        private sealed class ChildDependentScope : UiDocumentScope { }
    }
}
