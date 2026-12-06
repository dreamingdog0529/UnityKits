using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using VContainer;
using VContainer.Unity;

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
