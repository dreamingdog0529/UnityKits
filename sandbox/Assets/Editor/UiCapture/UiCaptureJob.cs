using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.UI.Testing;

namespace UnityKits.Sandbox.Editor.UiCapture
{
    internal readonly struct UiCaptureResult
    {
        public UiCaptureResult(string path, bool isUniform)
        {
            Path = path;
            IsUniform = isUniform;
        }

        public string Path { get; }
        public bool IsUniform { get; }
    }

    internal abstract class UiCaptureJob
    {
        private const string DefaultThemePath = "Assets/Editor/UiCapture/UiCaptureDefaultTheme.tss";
        private const int RenderTextureDepthBits = 24;
        private const int CapturePanelSortingOrder = 2000;
        private const int ReferenceResolutionWidth = 1920;
        private const int ReferenceResolutionHeight = 1080;
        private const float PanelScaleMatch = 0.5f;
        private const int JapaneseFontSize = 16;

        private static readonly string[] _japaneseFontNames = { "IPAGothic", "VL Gothic", "Droid Sans Fallback" };
        private static readonly Color _clearColor = new Color(0.13f, 0.14f, 0.16f, 1f);

        private static ThemeStyleSheet _defaultTheme;
        private static bool _themeResolved;

        protected UiCaptureJob(string name, Vector2Int resolution, FontDefinition fontDefinition)
        {
            Name = name;
            Resolution = resolution;
            FontDefinition = fontDefinition;
        }

        public string Name { get; }
        public Vector2Int Resolution { get; }
        protected FontDefinition FontDefinition { get; }
        protected RenderTexture Target { get; private set; }
        protected PanelSettings Settings { get; private set; }
        protected virtual bool UseDefaultTheme => false;

        public static void ResetSharedState()
        {
            _defaultTheme = null;
            _themeResolved = false;
        }

        public static FontDefinition CreateJapaneseFontDefinition()
        {
            Font font = Font.CreateDynamicFontFromOSFont(_japaneseFontNames, JapaneseFontSize);
            if (font == null)
                throw new InvalidOperationException("日本語フォントを OS から読み込めなかった");
            return FontDefinition.FromFont(font);
        }

        public void Setup()
        {
            Target = new RenderTexture(Resolution.x, Resolution.y, RenderTextureDepthBits);
            Settings = CreateCapturePanelSettings(Target, CapturePanelSortingOrder);
            if (UseDefaultTheme)
                Settings.themeStyleSheet = LoadDefaultTheme();
            SetupPanel(Settings);
        }

        protected abstract void SetupPanel(PanelSettings settings);

        protected abstract VisualElement ScanRoot { get; }

        public int RunLayoutScan()
        {
            VisualElement root = ScanRoot;
            if (root == null)
                return 0;

            IReadOnlyList<UiLayoutViolation> violations = UiLayoutScanner.Scan(root);
            if (violations.Count == 0)
            {
                UnityEngine.Debug.Log(
                    $"[UiCapture] レイアウト検査 OK: target={Name} resolution={Resolution.x}x{Resolution.y}"
                );
                return 0;
            }

            UnityEngine.Debug.LogError(
                $"[UiCapture] {UiLayoutScanner.FormatReport(Name, Resolution.x, Resolution.y, violations)}"
            );
            return violations.Count;
        }

        public UiCaptureResult Capture(string outputDir)
        {
            var texture = new Texture2D(Resolution.x, Resolution.y, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = Target;
                    texture.ReadPixels(new Rect(0, 0, Resolution.x, Resolution.y), 0, 0);
                    texture.Apply();
                }
                finally
                {
                    RenderTexture.active = previous;
                }

                bool isUniform = IsUniformImage(texture);
                string directory = Path.Combine(outputDir, Name);
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, $"{Resolution.x}x{Resolution.y}.png");
                File.WriteAllBytes(path, texture.EncodeToPNG());
                UnityEngine.Debug.Log($"[UiCapture] 保存した: {path}");
                return new UiCaptureResult(path, isUniform);
            }
            finally
            {
                UnityEngine.Object.Destroy(texture);
            }
        }

        public virtual void Teardown()
        {
            if (Settings != null)
            {
                UnityEngine.Object.Destroy(Settings);
                Settings = null;
            }
            if (Target != null)
            {
                Target.Release();
                UnityEngine.Object.Destroy(Target);
                Target = null;
            }
        }

        private static PanelSettings CreateCapturePanelSettings(RenderTexture target, int sortingOrder)
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(ReferenceResolutionWidth, ReferenceResolutionHeight);
            settings.match = PanelScaleMatch;
            settings.sortingOrder = sortingOrder;
            settings.targetTexture = target;
            settings.clearColor = true;
            settings.colorClearValue = _clearColor;
            return settings;
        }

        private static ThemeStyleSheet LoadDefaultTheme()
        {
            if (_themeResolved)
                return _defaultTheme;
            _themeResolved = true;
            _defaultTheme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(DefaultThemePath);
            if (_defaultTheme == null)
                UnityEngine.Debug.LogWarning($"[UiCapture] {DefaultThemePath} を読み込めなかった");
            return _defaultTheme;
        }

        private static bool IsUniformImage(Texture2D texture)
        {
            Color32[] pixels = texture.GetPixels32();
            if (pixels.Length == 0)
                return true;
            Color32 first = pixels[0];
            for (int i = 1; i < pixels.Length; i++)
            {
                Color32 pixel = pixels[i];
                if (pixel.r != first.r || pixel.g != first.g || pixel.b != first.b || pixel.a != first.a)
                    return false;
            }
            return true;
        }
    }
}
