using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Sandbox.Editor.UiCapture
{
    internal sealed class UiShowcaseCaptureJob : UiCaptureJob
    {
        private const float FlexGrowFull = 1f;
        private const float RootPadding = 24f;
        private const float TitleFontSize = 28f;
        private const float TitleMarginBottom = 16f;
        private const float SliderMinValue = 0f;
        private const float SliderMaxValue = 100f;
        private const float SliderInitialValue = 40f;
        private const int DefaultDropdownIndex = 0;
        private const int DefaultRadioIndex = 1;
        private const int ToggleGroupButtonCount = 3;
        private const int DefaultToggleGroupActiveIndex = 1;
        private const float ControlMarginBottom = 12f;
        private const float ScrollMarginTop = 20f;
        private const int ScrollRowCount = 24;
        private const float ScrollRowMarginBottom = 6f;

        private GameObject _host;
        private PanelRenderer _panelRenderer;
        private VisualElement _root;
        private IDisposable _reloadBinding;
        private UnityKits.UI.UiInputBlocker _inputBlocker;

        public UiShowcaseCaptureJob(Vector2Int resolution, FontDefinition fontDefinition)
            : base(UiCaptureOptions.TargetUiShowcase, resolution, fontDefinition) { }

        protected override bool UseDefaultTheme => true;

        protected override VisualElement ScanRoot => _root;

        protected override void SetupPanel(PanelSettings settings)
        {
            _host = new GameObject("UiCapture.UiShowcase");
            _panelRenderer = _host.AddComponent<PanelRenderer>();
            _panelRenderer.panelSettings = settings;
            _reloadBinding = UnityKits.UI.UiPanelLifecycle.BindReload(_panelRenderer, BuildShowcase);
        }

        private void BuildShowcase(VisualElement root)
        {
            _inputBlocker?.Dispose();
            _inputBlocker = null;
            _root = root;
            root.Clear();
            root.style.flexGrow = FlexGrowFull;
            root.style.paddingLeft = RootPadding;
            root.style.paddingRight = RootPadding;
            root.style.paddingTop = RootPadding;
            root.style.paddingBottom = RootPadding;

            var title = new Label("UnityKits.UI 0.5.0 サンプル");
            title.style.fontSize = TitleFontSize;
            title.style.marginBottom = TitleMarginBottom;
            root.Add(title);

            var controls = new VisualElement();
            controls.style.flexDirection = FlexDirection.Column;
            controls.AddManipulator(new UnityKits.UI.FocusScopeManipulator(wrapAround: true));
            root.Add(controls);
            _inputBlocker = new UnityKits.UI.UiInputBlocker(controls);

            controls.Add(new Button(() => { }) { text = "ボタン" });
            controls.Add(new Toggle("トグル") { value = true });
            var slider = new Slider("スライダー", SliderMinValue, SliderMaxValue) { value = SliderInitialValue };
            controls.Add(slider);
            controls.Add(new TextField("テキスト入力") { value = "あいうえお" });
            var dropdown = new DropdownField(
                "選択肢",
                new List<string> { "選択肢 1", "選択肢 2", "選択肢 3" },
                DefaultDropdownIndex
            );
            controls.Add(dropdown);
            var radio = new RadioButtonGroup("ラジオ", new List<string> { "案 A", "案 B", "案 C" });
            radio.value = DefaultRadioIndex;
            controls.Add(radio);
            var toggleGroup = new ToggleButtonGroup("切替グループ");
            toggleGroup.Add(new Button { text = "タブ 1" });
            toggleGroup.Add(new Button { text = "タブ 2" });
            toggleGroup.Add(new Button { text = "タブ 3" });
            var groupState = new ToggleButtonGroupState(0UL, ToggleGroupButtonCount);
            groupState[DefaultToggleGroupActiveIndex] = true;
            toggleGroup.value = groupState;
            controls.Add(toggleGroup);
            foreach (VisualElement child in controls.Children())
                child.style.marginBottom = ControlMarginBottom;

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.marginTop = ScrollMarginTop;
            scroll.style.flexGrow = FlexGrowFull;
            for (int i = 1; i <= ScrollRowCount; i++)
            {
                var row = new Label(
                    $"行 {i}: スクロールビューの行です。画面サイズを変えても行が重ならないかを確認します。"
                );
                row.style.marginBottom = ScrollRowMarginBottom;
                scroll.Add(row);
            }
            root.Add(scroll);

            foreach (VisualElement element in root.Query<VisualElement>().Build())
            {
                if (element is TextElement textElement)
                    textElement.style.unityFontDefinition = FontDefinition;
            }
        }

        public override void Teardown()
        {
            _reloadBinding?.Dispose();
            _reloadBinding = null;
            _inputBlocker?.Dispose();
            _inputBlocker = null;
            if (_host != null)
            {
                UnityEngine.Object.Destroy(_host);
                _host = null;
            }
            _panelRenderer = null;
            _root = null;
            base.Teardown();
        }
    }
}
