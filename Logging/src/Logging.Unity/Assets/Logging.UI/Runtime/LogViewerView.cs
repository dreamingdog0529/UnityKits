#nullable enable
using System;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using R3;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityKits.Logging;

namespace UnityKits.Logging.UI
{
    /// <summary>
    /// 蓄積されたログをレベル・カテゴリ・キーワードで絞り込んで表示するデバッグ用ビューア。
    /// uGUI の階層はコードで構築する。表示のたびに <see cref="LogViewerModel"/> の現在条件で描き直す。
    /// </summary>
    public sealed class LogViewerView : MonoBehaviour
    {
        private const int CanvasSortingOrder = 2000;

        private static readonly LogLevel[] LevelCycle = { LogLevel.Trace, LogLevel.Debug, LogLevel.Information, LogLevel.Warning, LogLevel.Error, LogLevel.Critical, LogLevel.None };

        private readonly StringBuilder _refreshBuilder = new StringBuilder();
        private LogViewerModel? _model;
        private DisposableBag _disposables;
        private GameObject? _panel;
        private TextMeshProUGUI? _bodyText;
        private TextMeshProUGUI? _levelButtonLabel;
        private TextMeshProUGUI? _categoryButtonLabel;
        private ScrollRect? _scrollRect;

        public bool IsVisible => _panel != null && _panel.activeSelf;

        /// <summary>現在表示している本文（テスト用）</summary>
        internal string DisplayedText => _bodyText != null ? _bodyText.text : string.Empty;

        /// <summary>モデルを接続して UI を構築する。生成直後に1回だけ呼ぶ</summary>
        public void Initialize(LogViewerModel model)
        {
            _model = model ?? throw new ArgumentNullException(nameof(model));
            BuildUi();
            _model.Changed.Subscribe(_ => Refresh()).AddTo(ref _disposables);
            Hide();
        }

        /// <summary>ビューアを表示し、最新の内容に描き直す</summary>
        public void Show()
        {
            if (_panel == null)
                return;

            _panel.SetActive(true);
            Refresh();
        }

        public void Hide()
        {
            if (_panel != null)
                _panel.SetActive(false);
        }

        public void Toggle()
        {
            if (IsVisible)
                Hide();
            else
                Show();
        }

        private void OnDestroy() => _disposables.Dispose();

        private void BuildUi()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = CanvasSortingOrder;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            gameObject.AddComponent<GraphicRaycaster>();

            _panel = CreateUiObject("Panel", transform);
            var panelRect = _panel.GetComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.02f, 0.03f);
            panelRect.anchorMax = new Vector2(0.98f, 0.97f);
            panelRect.offsetMin = Vector2.zero;
            panelRect.offsetMax = Vector2.zero;
            _panel.AddComponent<Image>().color = new Color(0.08f, 0.08f, 0.1f, 0.97f);

            var panelLayout = _panel.AddComponent<VerticalLayoutGroup>();
            panelLayout.padding = new RectOffset(20, 20, 16, 16);
            panelLayout.spacing = 12f;
            panelLayout.childControlWidth = true;
            panelLayout.childForceExpandWidth = true;
            panelLayout.childControlHeight = true;
            panelLayout.childForceExpandHeight = false;

            BuildHeader(_panel.transform);
            BuildBody(_panel.transform);
        }

        private void BuildHeader(Transform parent)
        {
            var header = CreateUiObject("Header", parent);
            var layout = header.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 12f;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;

            var title = CreateText("Title", header.transform, 26f, FontStyles.Bold);
            title.text = "ログビューア";
            title.alignment = TextAlignmentOptions.Left;

            _levelButtonLabel = CreateButtonLabel(header.transform, "レベル", () => CycleLevel());
            _categoryButtonLabel = CreateButtonLabel(header.transform, "カテゴリ", () => CycleCategory());
            CreateButtonLabel(header.transform, "クリア", () => _model?.Clear());
            CreateButtonLabel(header.transform, "閉じる", Hide);
        }

        private void BuildBody(Transform parent)
        {
            var scrollObject = CreateUiObject("Scroll", parent);
            var scrollLayout = scrollObject.AddComponent<LayoutElement>();
            scrollLayout.flexibleHeight = 1f;

            _scrollRect = scrollObject.AddComponent<ScrollRect>();
            _scrollRect.horizontal = false;
            _scrollRect.vertical = true;
            _scrollRect.movementType = ScrollRect.MovementType.Clamped;

            var viewport = CreateUiObject("Viewport", scrollObject.transform);
            Stretch(viewport.GetComponent<RectTransform>());
            viewport.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f);
            viewport.AddComponent<RectMask2D>();

            var content = CreateUiObject("Content", viewport.transform);
            var contentRect = content.GetComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            var fitter = content.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _bodyText = CreateText("Body", content.transform, 20f, FontStyles.Normal);
            _bodyText.alignment = TextAlignmentOptions.TopLeft;
            StretchHorizontal(_bodyText.GetComponent<RectTransform>());

            _scrollRect.viewport = viewport.GetComponent<RectTransform>();
            _scrollRect.content = contentRect;
        }

        private void Refresh()
        {
            if (_model == null || _bodyText == null || !IsVisible)
                return;

            _levelButtonLabel!.text = string.Format(CultureInfo.InvariantCulture, "レベル: {0}", _model.MinimumLevel.CurrentValue);
            var category = _model.CategoryFilter.CurrentValue;
            _categoryButtonLabel!.text = category.Length == 0 ? "カテゴリ: すべて" : string.Format(CultureInfo.InvariantCulture, "カテゴリ: {0}", ShortenCategory(category));

            var builder = _refreshBuilder;
            builder.Clear();
            foreach (var entry in _model.GetVisibleEntries())
            {
                builder.AppendFormat("[{0:HH:mm:ss}] [{1}] {2}: {3}\n", entry.Timestamp.ToLocalTime(), entry.Level, ShortenCategory(entry.Category), entry.Message);
                if (entry.ExceptionText != null)
                {
                    builder.Append(entry.ExceptionText);
                    builder.Append('\n');
                }
            }

#pragma warning disable UNT0044 // SetText(StringBuilder) はテキスト処理を即時に走らせ、TMP の設定が無いヘッドレス環境では例外になるため使わない
            _bodyText.text = builder.ToString();
#pragma warning restore UNT0044

            if (_scrollRect != null)
            {
                Canvas.ForceUpdateCanvases();
                _scrollRect.verticalNormalizedPosition = 0f;
            }
        }

        private void CycleLevel()
        {
            if (_model == null)
                return;

            var current = Array.IndexOf(LevelCycle, _model.MinimumLevel.CurrentValue);
            _model.SetMinimumLevel(LevelCycle[(current + 1) % LevelCycle.Length]);
        }

        private void CycleCategory()
        {
            if (_model == null)
                return;

            var categories = _model.GetCategories();
            var current = _model.CategoryFilter.CurrentValue;
            var index = -1;
            for (var i = 0; i < categories.Count; i++)
            {
                if (categories[i] == current)
                    index = i;
            }

            _model.CategoryFilter.Value = index + 1 >= categories.Count ? string.Empty : categories[index + 1];
        }

        private TextMeshProUGUI CreateButtonLabel(Transform parent, string text, Action onClick)
        {
            var gameObject = CreateUiObject(string.Format(CultureInfo.InvariantCulture, "Button_{0}", text), parent);
            var image = gameObject.AddComponent<Image>();
            image.color = new Color(0.22f, 0.22f, 0.26f, 1f);
            var button = gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick());

            var label = CreateText("Label", gameObject.transform, 22f, FontStyles.Normal);
            label.text = text;
            Stretch(label.GetComponent<RectTransform>());

            var layout = gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = 44f;
            layout.flexibleWidth = 1f;

            return label;
        }

        private static TextMeshProUGUI CreateText(string name, Transform parent, float fontSize, FontStyles fontStyle)
        {
            var gameObject = CreateUiObject(name, parent);
            var text = gameObject.AddComponent<TextMeshProUGUI>();
            text.fontSize = fontSize;
            text.fontStyle = fontStyle;
            text.alignment = TextAlignmentOptions.Center;
            text.color = Color.white;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.raycastTarget = false;
            return text;
        }

        private static GameObject CreateUiObject(string name, Transform parent)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            gameObject.transform.SetParent(parent, false);
            return gameObject;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void StretchHorizontal(RectTransform rect)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
        }

        private static string ShortenCategory(string category)
        {
            var index = category.LastIndexOf('.');
            return index >= 0 && index + 1 < category.Length ? category.Substring(index + 1) : category;
        }
    }
}
