using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Logging.UI
{
    /// <summary>
    /// <see cref="UIDocument"/> 上にログビューア UI を構築・表示制御するコンポーネントです。
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class LogViewerView : MonoBehaviour
    {
        /// <summary>
        /// パネルの既定の描画順（sortingOrder）です。
        /// </summary>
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

        /// <summary>
        /// ログビューアが現在表示中かどうかを取得します。
        /// </summary>
        public bool IsVisible => _visualTree is not null && _visualTree.IsVisible;

        /// <summary>
        /// パネルの描画順（sortingOrder）を取得または設定します。
        /// </summary>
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

        /// <summary>
        /// 既定のオプションを用いてログビューアを初期化します。
        /// </summary>
        /// <param name="model">表示データを供給する <see cref="LogViewerModel"/>。</param>
        /// <exception cref="ArgumentNullException"><paramref name="model"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="InvalidOperationException">すでに初期化済みの場合、または <see cref="UIDocument.rootVisualElement"/> が取得できない場合。</exception>
        public void Initialize(LogViewerModel model) => Initialize(model, null);

        /// <summary>
        /// 指定した構成オプションを用いてログビューアを初期化します。
        /// </summary>
        /// <param name="model">表示データを供給する <see cref="LogViewerModel"/>。</param>
        /// <param name="options">パネル設定やスタイルシートなどの初期化オプション。</param>
        /// <exception cref="ArgumentNullException"><paramref name="model"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="InvalidOperationException">すでに初期化済みの場合、または <see cref="UIDocument.rootVisualElement"/> が取得できない場合。</exception>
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

            var previousSortingOrder = _sortingOrder;
            var createdPanelSettings = false;
            PanelSettings? createdSettings = null;
            try
            {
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
                    if (options.SortingOrder is null)
                    {
                        _sortingOrder = Mathf.RoundToInt(_panelSettings.sortingOrder);
                    }
                    else
                    {
                        _panelSettings.sortingOrder = _sortingOrder;
                    }
                }
                else
                {
                    createdSettings = CreateDefaultPanelSettings(_sortingOrder);
                    _panelSettings = createdSettings;
                    _ownsPanelSettings = true;
                    createdPanelSettings = true;
                }

                _document.panelSettings = _panelSettings;

                var root = _document.rootVisualElement
                    ?? throw new InvalidOperationException("UIDocument.rootVisualElement is null.");

                if (options?.StyleSheet != null && !root.styleSheets.Contains(options.StyleSheet))
                {
                    root.styleSheets.Add(options.StyleSheet);
                }

                _visualTree = LogViewerVisualTree.BuildInto(root, model, Hide, options?.FontDefinition);
                Hide();
                _initialized = true;
            }
            catch
            {
                _visualTree?.Dispose();
                _visualTree = null;

                if (createdPanelSettings && createdSettings != null)
                {
                    if (_document != null && _document.panelSettings == createdSettings)
                    {
                        _document.panelSettings = null;
                    }

                    if (Application.isPlaying)
                    {
                        Destroy(createdSettings);
                    }
                    else
                    {
                        DestroyImmediate(createdSettings);
                    }
                }

                _panelSettings = null;
                _ownsPanelSettings = false;
                _sortingOrder = previousSortingOrder;
                throw;
            }
        }

        /// <summary>
        /// ログビューアを表示します。
        /// </summary>
        public void Show() => _visualTree?.SetVisible(true);

        /// <summary>
        /// ログビューアを非表示にします。
        /// </summary>
        public void Hide() => _visualTree?.SetVisible(false);

        /// <summary>
        /// ログビューアの表示と非表示を切り替えます。
        /// </summary>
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

        private void Update()
        {
            _visualTree?.FlushPendingRefresh();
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
