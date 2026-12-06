using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using VContainer;
using VContainer.Unity;

namespace UnityKits.UI
{
    public class UiDocumentScope : LifetimeScope
    {
        private static readonly Stack<List<GameObject>> _rootListPool = new();
        private static readonly Stack<List<LifetimeScope>> _scopeListPool = new();

        [SerializeField]
        private UIDocument? _document;

        public UIDocument? Document => _document != null ? _document : (_document = GetComponent<UIDocument>());

        public VisualElement? RootVisualElement => Document != null ? Document.rootVisualElement : null;

        protected override void Awake()
        {
            if (autoRun && Document != null && Document.rootVisualElement is null)
                return;

            base.Awake();
        }

        private void Start()
        {
            if (autoRun && Container is null)
                Build();
        }

        protected sealed override void Configure(IContainerBuilder builder)
        {
            builder.Register<UiDocumentScope>(_ => this, Lifetime.Scoped);

            var document = Document;
            if (document != null)
            {
                builder.RegisterInstance(document);
                builder.Register<VisualElement>(resolver => resolver.Resolve<UIDocument>().rootVisualElement, Lifetime.Scoped);
            }

            ConfigureScope(builder);
        }

        protected virtual void ConfigureScope(IContainerBuilder builder) { }

        protected override LifetimeScope? FindParent()
        {
            var ancestor = transform.parent;
            while (ancestor != null)
            {
                if (ancestor.TryGetComponent(out LifetimeScope scope))
                    return scope;

                ancestor = ancestor.parent;
            }

            var roots = RentList(_rootListPool);
            var scopes = RentList(_scopeListPool);
            try
            {
                gameObject.scene.GetRootGameObjects(roots);
                for (var i = 0; i < roots.Count; i++)
                {
                    scopes.Clear();
                    roots[i].GetComponentsInChildren(true, scopes);
                    for (var j = 0; j < scopes.Count; j++)
                    {
                        var scope = scopes[j];
                        if (scope != this && scope is not UiDocumentScope)
                            return scope;
                    }
                }
            }
            finally
            {
                ReturnList(_scopeListPool, scopes);
                ReturnList(_rootListPool, roots);
            }

            return null;
        }

        private static List<T> RentList<T>(Stack<List<T>> pool)
        {
            return pool.Count > 0 ? pool.Pop() : new List<T>();
        }

        private static void ReturnList<T>(Stack<List<T>> pool, List<T> list)
        {
            list.Clear();
            pool.Push(list);
        }
    }
}
