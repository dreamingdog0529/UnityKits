using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Debug.UI
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class DebugPanelView : MonoBehaviour
    {
        // ログビューアより手前に置き、両方を開いても操作側が触れるようにする
        public const int DefaultSortingOrder = 2001;

        private UIDocument? _document;
        private PanelSettings? _panelSettings;
        private bool _ownsPanelSettings;
        private DebugPanelVisualTree? _visualTree;
        private int _sortingOrder = DefaultSortingOrder;
        private bool _initialized;

        public bool IsVisible => _visualTree is not null && _visualTree.IsVisible;

        public int SortingOrder
        {
            get => _sortingOrder;
            set
            {
                _sortingOrder = value;
                if (_panelSettings != null)
                    _panelSettings.sortingOrder = value;
            }
        }

        internal string DisplayedSectionText =>
            _visualTree is not null ? _visualTree.DisplayedSectionText : string.Empty;

        internal Color DisplayedSectionTextColor =>
            _visualTree is not null ? _visualTree.DisplayedSectionTextColor : DebugPanelUiFactory.DefaultTextColor;

        internal int DisplayedControlCount => _visualTree is not null ? _visualTree.DisplayedControlCount : 0;

        internal string DisplayedStatusText => _visualTree is not null ? _visualTree.DisplayedStatusText : string.Empty;

        internal VisualElement? RootVisualElement => _document != null ? _document.rootVisualElement : null;

        internal PanelSettings? ActivePanelSettings => _panelSettings;

        internal bool OwnsPanelSettings => _ownsPanelSettings;

        public void Initialize(DebugPanelModel model) => Initialize(model, (DebugPanelViewOptions?)null);

        public void Initialize(DebugPanelModel model, Action<DebugPanelViewOptions> configure)
        {
            if (configure is null)
                throw new ArgumentNullException(nameof(configure));

            var options = new DebugPanelViewOptions();
            configure(options);
            Initialize(model, options);
        }

        public void Initialize(DebugPanelModel model, DebugPanelViewOptions? options)
        {
            if (model is null)
                throw new ArgumentNullException(nameof(model));
            if (_initialized)
                throw new InvalidOperationException("DebugPanelView is already initialized.");

            var sortingOrder = options?.SortingOrder ?? _sortingOrder;
            var document = GetComponent<UIDocument>();
            if (document == null)
                document = gameObject.AddComponent<UIDocument>();

            PanelSettings? createdSettings = null;
            PanelSettings panelSettings;
            bool ownsPanelSettings;
            if (options?.PanelSettings != null)
            {
                panelSettings = options.PanelSettings;
                ownsPanelSettings = false;
            }
            else
            {
                createdSettings = CreateDefaultPanelSettings(sortingOrder);
                panelSettings = createdSettings;
                ownsPanelSettings = true;
            }

            try
            {
                panelSettings.sortingOrder = sortingOrder;
                document.panelSettings = panelSettings;

                var root = document.rootVisualElement;
                if (options?.StyleSheet != null)
                    root.styleSheets.Add(options.StyleSheet);

                var visualTree = DebugPanelVisualTree.BuildInto(root, model, Hide, options?.FontDefinition);

                _sortingOrder = sortingOrder;
                _document = document;
                _panelSettings = panelSettings;
                _ownsPanelSettings = ownsPanelSettings;
                _visualTree = visualTree;
                _initialized = true;
                Hide();
            }
            catch
            {
                if (createdSettings != null)
                {
                    if (Application.isPlaying)
                        Destroy(createdSettings);
                    else
                        DestroyImmediate(createdSettings);
                }

                throw;
            }
        }

        public void Show() => _visualTree?.SetVisible(true);

        public void Hide() => _visualTree?.SetVisible(false);

        public void Toggle()
        {
            if (IsVisible)
                Hide();
            else
                Show();
        }

        private void OnDestroy()
        {
            _visualTree?.Dispose();
            _visualTree = null;

            if (_ownsPanelSettings && _panelSettings != null)
            {
                if (Application.isPlaying)
                    Destroy(_panelSettings);
                else
                    DestroyImmediate(_panelSettings);
            }

            _panelSettings = null;
            _ownsPanelSettings = false;
        }

        private static PanelSettings CreateDefaultPanelSettings(int sortingOrder)
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(
                DebugPanelUiFactory.ReferenceResolutionWidth,
                DebugPanelUiFactory.ReferenceResolutionHeight
            );
            settings.match = DebugPanelUiFactory.MatchWidthOrHeight;
            settings.sortingOrder = sortingOrder;
            return settings;
        }
    }
}
