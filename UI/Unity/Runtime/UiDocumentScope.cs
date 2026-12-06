using System;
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

#if UNITY_6000_5_OR_NEWER
        [SerializeField]
        private PanelRenderer? _panelRenderer;

        private VisualElement? _panelRendererRoot;
        private int _panelRendererUiVersion = -1;
        private bool _panelRendererCallbackRegistered;

        public PanelRenderer? PanelRenderer => _panelRenderer != null ? _panelRenderer : (_panelRenderer = GetComponent<PanelRenderer>());

        public IPanelComponent? PanelComponent => (IPanelComponent?)Document ?? PanelRenderer;
#endif

        public UIDocument? Document => _document != null ? _document : (_document = GetComponent<UIDocument>());

        public VisualElement? RootVisualElement
        {
            get
            {
                if (Document != null)
                    return Document.rootVisualElement;
#if UNITY_6000_5_OR_NEWER
                if (PanelRenderer != null)
                    return _panelRendererRoot;
#endif
                return null;
            }
        }

        protected override void Awake()
        {
#if UNITY_6000_5_OR_NEWER
            if (Document == null && PanelRenderer != null)
                EnsurePanelRendererCallbackRegistered();
#endif

            bool hasHost = Document != null;
#if UNITY_6000_5_OR_NEWER
            hasHost |= PanelRenderer != null;
#endif
            if (autoRun && hasHost && RootVisualElement is null)
                return;

            base.Awake();
        }

        private void Start()
        {
            if (autoRun && Container is null && RootVisualElement is not null)
                Build();
        }

        protected override void OnDestroy()
        {
#if UNITY_6000_5_OR_NEWER
            UnregisterPanelRendererCallback();
#endif
            base.OnDestroy();
        }

        protected sealed override void Configure(IContainerBuilder builder)
        {
            builder.Register<UiDocumentScope>(_ => this, Lifetime.Scoped);

            var document = Document;
            if (document != null)
            {
                builder.RegisterInstance(document);
#if UNITY_6000_5_OR_NEWER
                builder.RegisterInstance<IPanelComponent>(document);
#endif
                builder.Register<VisualElement>(resolver => resolver.Resolve<UIDocument>().rootVisualElement, Lifetime.Scoped);
            }
#if UNITY_6000_5_OR_NEWER
            else
            {
                var panelRenderer = PanelRenderer;
                if (panelRenderer != null)
                {
                    builder.RegisterInstance(panelRenderer);
                    builder.RegisterInstance<IPanelComponent>(panelRenderer);
                    builder.Register<VisualElement>(_ => _panelRendererRoot ?? throw new InvalidOperationException("PanelRenderer visual tree has not loaded yet."), Lifetime.Scoped);
                }
            }
#endif

            ConfigureScope(builder);
        }

        protected virtual void ConfigureScope(IContainerBuilder builder) { }

#if UNITY_6000_5_OR_NEWER
        private void EnsurePanelRendererCallbackRegistered()
        {
            if (_panelRendererCallbackRegistered)
                return;

            var panelRenderer = PanelRenderer;
            if (panelRenderer == null)
                return;

            _panelRendererCallbackRegistered = true;
            panelRenderer.RegisterUIReloadCallback(HandlePanelRendererReload);
        }

        private void UnregisterPanelRendererCallback()
        {
            if (!_panelRendererCallbackRegistered)
                return;

            _panelRendererCallbackRegistered = false;
            if (_panelRenderer != null)
                _panelRenderer.UnregisterUIReloadCallback(HandlePanelRendererReload);
        }

        private void HandlePanelRendererReload(PanelRenderer panelRenderer, VisualElement root, int version)
        {
            if (_panelRendererUiVersion == version && ReferenceEquals(_panelRendererRoot, root))
                return;

            _panelRendererUiVersion = version;
            _panelRendererRoot = root;

            if (autoRun && Container is null && _panelRendererRoot is not null)
                Build();
        }
#endif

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
