using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.UI.Testing
{
    public sealed partial class UiLayoutTestHarness : IDisposable
    {
        public static readonly Vector2Int[] StandardResolutions =
        {
            new Vector2Int(1920, 1080),
            new Vector2Int(1280, 720),
            new Vector2Int(1080, 1920),
            new Vector2Int(2560, 1080),
        };

        private static readonly MethodInfo? ValidateLayoutMethod = ResolvePanelMethod("ValidateLayout");
        private static readonly MethodInfo? UpdateForRepaintMethod = ResolvePanelMethod("UpdateForRepaint");
        private static readonly MethodInfo? ApplyStylesMethod = ResolvePanelMethod("ApplyStyles");
#if UNITY_6000_5_OR_NEWER
        private static readonly MethodInfo? PreUpdatePanelRenderersMethod = typeof(PanelRenderer).GetMethod(
            "PreUpdatePanelRenderers",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            Type.EmptyTypes,
            null
        );
        private static readonly MethodInfo? RecreateUiMethod = typeof(PanelRenderer).GetMethod(
            "RecreateUI",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            Type.EmptyTypes,
            null
        );
#endif

        private static FontDefinition? _cachedOsFont;
        private static bool _osFontResolved;

        [OnCodeUnloading]
        private static void ResetCachedFontOnCodeUnloading()
        {
            _cachedOsFont = null;
            _osFontResolved = false;
        }

        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private RenderTexture? _renderTexture;
        private bool _disposed;

        public UiLayoutTestHarness(
            Vector2Int resolution,
            Vector2Int? referenceResolution = null,
            float match = 0.5f,
            ThemeStyleSheet? themeStyleSheet = null
        )
        {
            Resolution = resolution;
            Vector2Int refRes = referenceResolution ?? new Vector2Int(1920, 1080);

            _renderTexture = new RenderTexture(resolution.x, resolution.y, 0);
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            _panelSettings.referenceResolution = refRes;
            _panelSettings.match = match;
            _panelSettings.targetTexture = _renderTexture;
            if (themeStyleSheet != null)
                _panelSettings.themeStyleSheet = themeStyleSheet;

            _host = new GameObject($"UiLayoutTestHarness_{resolution.x}x{resolution.y}");
#if UNITY_6000_5_OR_NEWER
            PanelRenderer = _host.AddComponent<PanelRenderer>();
            PanelRenderer.panelSettings = _panelSettings;
            VisualElement? resolvedRoot = null;
            void OnReload(PanelRenderer _, VisualElement root, int __) => resolvedRoot = root;
            PanelRenderer.RegisterUIReloadCallback(OnReload);
            if (resolvedRoot == null)
                PreUpdatePanelRenderersMethod?.Invoke(null, null);
            if (resolvedRoot == null)
                RecreateUiMethod?.Invoke(PanelRenderer, null);
            PanelRenderer.UnregisterUIReloadCallback(OnReload);
            if (resolvedRoot == null)
            {
                UnityEngine.Object.DestroyImmediate(PanelRenderer);
                PanelRenderer = null;
                var document = _host.AddComponent<UIDocument>();
                document.panelSettings = _panelSettings;
                resolvedRoot = document.rootVisualElement;
            }
            Root = resolvedRoot ?? throw new InvalidOperationException("Panel visual tree did not initialize.");
#else
            Document = _host.AddComponent<UIDocument>();
            Document.panelSettings = _panelSettings;
            Root = Document.rootVisualElement;
#endif
        }

        public Vector2Int Resolution { get; }

#if UNITY_6000_5_OR_NEWER
        public PanelRenderer? PanelRenderer { get; }
#else
        public UIDocument Document { get; }
#endif

        public VisualElement Root { get; }

        public PanelSettings PanelSettings => _panelSettings!;

        public static FontDefinition? TryGetOsFontDefinition()
        {
            if (_osFontResolved)
                return _cachedOsFont;

            _osFontResolved = true;
            Font? font = Font.CreateDynamicFontFromOSFont(
                new[] { "IPAGothic", "VL Gothic", "DejaVu Sans", "Liberation Sans", "Arial" },
                16
            );
            if (font != null)
                _cachedOsFont = FontDefinition.FromFont(font);
            return _cachedOsFont;
        }

        public void ApplyDefaultFontToSubtree()
        {
            FontDefinition? font = TryGetOsFontDefinition();
            if (!font.HasValue)
                return;

            ApplyFontRecursive(Root, font.Value);
        }

        public void UpdateLayout()
        {
            IPanel? panel = Root.panel;
            if (panel == null)
                return;

            // 2 パス回して CSS 変数解決・スタイル適用・Yoga レイアウト確定を完了させる
            for (int pass = 0; pass < 2; pass++)
            {
                if (UpdateForRepaintMethod != null)
                {
                    UpdateForRepaintMethod.Invoke(panel, null);
                }
                else
                {
                    ApplyStylesMethod?.Invoke(panel, null);
                    ValidateLayoutMethod?.Invoke(panel, null);
                }
            }
        }

        public IReadOnlyList<UiLayoutViolation> Scan(UiLayoutScanOptions? options = null)
        {
            UpdateLayout();
            return UiLayoutScanner.Scan(Root, options);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (_host != null)
            {
                UnityEngine.Object.DestroyImmediate(_host);
                _host = null;
            }

            if (_panelSettings != null)
            {
                UnityEngine.Object.DestroyImmediate(_panelSettings);
                _panelSettings = null;
            }

            if (_renderTexture != null)
            {
                _renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(_renderTexture);
                _renderTexture = null;
            }
        }

        private static void ApplyFontRecursive(VisualElement element, FontDefinition font)
        {
            if (
                element is TextElement textElement
                && textElement.style.unityFontDefinition.keyword == StyleKeyword.Null
            )
                textElement.style.unityFontDefinition = font;

            int count = element.hierarchy.childCount;
            for (int i = 0; i < count; i++)
                ApplyFontRecursive(element.hierarchy[i], font);
        }

        private static MethodInfo? ResolvePanelMethod(string methodName)
        {
            Type? basePanelType = typeof(VisualElement).Assembly.GetType(
                "UnityEngine.UIElements.BaseVisualElementPanel"
            );
            return basePanelType?.GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                Type.EmptyTypes,
                null
            );
        }
    }
}
