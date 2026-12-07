using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Logging.UI
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class LogViewerView : MonoBehaviour
    {
        public const int DefaultSortingOrder = 2000;

        private const int ReferenceResolutionWidth = 1920;
        private const int ReferenceResolutionHeight = 1080;
        private const float ReferenceMatch = 0.5f;

        private UIDocument? _document;
        private PanelSettings? _panelSettings;
        private bool _ownsPanelSettings;
        private LogViewerVisualTree? _visualTree;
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
                {
                    _panelSettings.sortingOrder = value;
                }
            }
        }

        internal string DisplayedText => _visualTree is not null ? _visualTree.DisplayedText : string.Empty;

        internal VisualElement? RootVisualElement => _document != null ? _document.rootVisualElement : null;

        internal PanelSettings? ActivePanelSettings => _panelSettings;

        internal bool OwnsPanelSettings => _ownsPanelSettings;

        public void Initialize(LogViewerModel model) => Initialize(model, null);

        public void Initialize(LogViewerModel model, LogViewerViewOptions? options)
        {
            if (model is null)
            {
                throw new ArgumentNullException(nameof(model));
            }

            if (_initialized)
            {
                throw new InvalidOperationException("LogViewerView is already initialized.");
            }

            _initialized = true;
            if (options?.SortingOrder is { } sortingOrder)
            {
                _sortingOrder = sortingOrder;
            }

            _document = GetComponent<UIDocument>();
            if (_document == null)
            {
                _document = gameObject.AddComponent<UIDocument>();
            }

            if (options?.PanelSettings != null)
            {
                _panelSettings = options.PanelSettings;
                _ownsPanelSettings = false;
            }
            else
            {
                _panelSettings = CreateDefaultPanelSettings(_sortingOrder);
                _ownsPanelSettings = true;
            }

            _panelSettings.sortingOrder = _sortingOrder;
            _document.panelSettings = _panelSettings;

            var root = _document.rootVisualElement;
            if (options?.StyleSheet != null)
            {
                root.styleSheets.Add(options.StyleSheet);
            }

            _visualTree = LogViewerVisualTree.BuildInto(root, model, Hide, options?.FontDefinition);
            Hide();
        }

        public void Show() => _visualTree?.SetVisible(true);

        public void Hide() => _visualTree?.SetVisible(false);

        public void Toggle()
        {
            if (IsVisible)
            {
                Hide();
            }
            else
            {
                Show();
            }
        }

        private void OnDestroy()
        {
            _visualTree?.Dispose();
            _visualTree = null;

            if (_ownsPanelSettings && _panelSettings != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_panelSettings);
                }
                else
                {
                    DestroyImmediate(_panelSettings);
                }
            }

            _panelSettings = null;
            _ownsPanelSettings = false;
        }

        private static PanelSettings CreateDefaultPanelSettings(int sortingOrder)
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(ReferenceResolutionWidth, ReferenceResolutionHeight);
            settings.match = ReferenceMatch;
            settings.sortingOrder = sortingOrder;
            return settings;
        }
    }
}
