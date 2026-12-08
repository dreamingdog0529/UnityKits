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
        private DebugPanelModel? _model;
        private StyleSheet? _customStyleSheet;
        private FontDefinition? _fontDefinition;
        private DebugPanelVisualTree? _visualTree;
        private int _sortingOrder = DefaultSortingOrder;
        private bool _initialized;
        private bool _isVisible;

        public bool IsVisible => _isVisible;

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

            if (!TryGetComponent<UIDocument>(out var document))
                document = gameObject.AddComponent<UIDocument>();

            var previousPanelSettings = document.panelSettings;
            PanelSettings? createdSettings = null;
            PanelSettings panelSettings;
            bool ownsPanelSettings;
            int sortingOrder;
            bool shouldSetSortingOrder;
            if (options?.PanelSettings != null)
            {
                panelSettings = options.PanelSettings;
                ownsPanelSettings = false;
                if (options.SortingOrder.HasValue)
                {
                    sortingOrder = options.SortingOrder.Value;
                    shouldSetSortingOrder = true;
                }
                else
                {
                    sortingOrder = Mathf.RoundToInt(panelSettings.sortingOrder);
                    shouldSetSortingOrder = false;
                }
            }
            else
            {
                sortingOrder = options?.SortingOrder ?? _sortingOrder;
                createdSettings = CreateDefaultPanelSettings(sortingOrder);
                panelSettings = createdSettings;
                ownsPanelSettings = true;
                shouldSetSortingOrder = false;
            }

            var previousSortingOrder = panelSettings.sortingOrder;
            var appliedSortingOrder = false;
            var appliedPanelSettings = false;
            VisualElement? root = null;
            var initialChildCount = 0;
            StyleSheet? addedStyleSheet = null;
            DebugPanelVisualTree? visualTree = null;

            try
            {
                if (shouldSetSortingOrder)
                {
                    panelSettings.sortingOrder = sortingOrder;
                    appliedSortingOrder = true;
                }

                document.panelSettings = panelSettings;
                appliedPanelSettings = true;

                root = document.rootVisualElement;
                if (root != null)
                {
                    initialChildCount = root.childCount;
                    if (options?.StyleSheet != null && !root.styleSheets.Contains(options.StyleSheet))
                    {
                        root.styleSheets.Add(options.StyleSheet);
                        addedStyleSheet = options.StyleSheet;
                    }

                    visualTree = DebugPanelVisualTree.BuildInto(root, model, Hide, options?.FontDefinition);
                }

                _sortingOrder = sortingOrder;
                _model = model;
                _customStyleSheet = options?.StyleSheet;
                _fontDefinition = options?.FontDefinition;
                _document = document;
                _panelSettings = panelSettings;
                _ownsPanelSettings = ownsPanelSettings;
                _visualTree = visualTree;
                _initialized = true;
                Hide();
            }
            catch
            {
                visualTree?.Dispose();
                if (root != null)
                {
                    while (root.childCount > initialChildCount)
                        root.RemoveAt(root.childCount - 1);

                    if (addedStyleSheet != null)
                        root.styleSheets.Remove(addedStyleSheet);
                }

                if (appliedPanelSettings)
                    document.panelSettings = previousPanelSettings;

                if (appliedSortingOrder)
                    panelSettings.sortingOrder = previousSortingOrder;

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

        public void Show()
        {
            _isVisible = true;
            if (_initialized && _visualTree is null)
                AttachVisualTree();
            else
                _visualTree?.SetVisible(true);
        }

        public void Hide()
        {
            _isVisible = false;
            _visualTree?.SetVisible(false);
        }

        public void Toggle()
        {
            if (IsVisible)
                Hide();
            else
                Show();
        }

        private void OnEnable()
        {
            if (!_initialized || _visualTree is not null)
                return;

            AttachVisualTree();
        }

        private void OnDisable()
        {
            _visualTree?.Dispose();
            _visualTree = null;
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
            _model = null;
            _customStyleSheet = null;
            _fontDefinition = null;
        }

        private void AttachVisualTree()
        {
            if (_document == null || _model is null || _visualTree is not null)
                return;

            var root = _document.rootVisualElement;
            if (root == null)
                return;

            if (_customStyleSheet != null && !root.styleSheets.Contains(_customStyleSheet))
                root.styleSheets.Add(_customStyleSheet);

            _visualTree = DebugPanelVisualTree.BuildInto(root, _model, Hide, _fontDefinition);
            _visualTree.SetVisible(_isVisible);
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
