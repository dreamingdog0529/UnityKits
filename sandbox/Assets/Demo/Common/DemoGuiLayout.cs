using UnityEngine;

namespace UnityKits.Sandbox.DemoCommon
{
    public readonly struct ScaledPanelLayout
    {
        public float Scale { get; }
        public Rect PanelRect { get; }

        public ScaledPanelLayout(float scale, Rect panelRect)
        {
            Scale = scale;
            PanelRect = panelRect;
        }
    }

    public static class DemoGuiLayout
    {
        private const float ReferenceShortSide = 600f;
        private const float MinScale = 0.5f;
        private const float MaxScale = 2.5f;
        private const float MinFitScale = 0.25f;
        private const float MinSafeScale = 0.0001f;
        private const float BackButtonHeight = 30f;

        private static readonly GUILayoutOption[] _backButtonOptions = { GUILayout.Height(BackButtonHeight) };

        public static ScaledPanelLayout ComputePanelLayout(
            int screenWidth,
            int screenHeight,
            Rect safeArea,
            float panelWidth,
            float panelHeight,
            float margin,
            bool centered
        )
        {
            var effectiveWidth = Mathf.Max(1f, screenWidth);
            var effectiveHeight = Mathf.Max(1f, screenHeight);

            var clampedSafe = safeArea;
            if (clampedSafe.width <= 0f || clampedSafe.height <= 0f)
            {
                clampedSafe = new Rect(0f, 0f, effectiveWidth, effectiveHeight);
            }

            var safeGuiX = Mathf.Clamp(clampedSafe.x, 0f, effectiveWidth);
            var safeGuiY = Mathf.Clamp(effectiveHeight - (clampedSafe.y + clampedSafe.height), 0f, effectiveHeight);
            var safeGuiWidth = Mathf.Clamp(clampedSafe.width, 1f, effectiveWidth - safeGuiX);
            var safeGuiHeight = Mathf.Clamp(clampedSafe.height, 1f, effectiveHeight - safeGuiY);

            var shortSide = Mathf.Min(safeGuiWidth, safeGuiHeight);
            var desiredScale = Mathf.Clamp(shortSide / ReferenceShortSide, MinScale, MaxScale);

            var requiredWidth = panelWidth + margin * 2f;
            var requiredHeight = panelHeight + margin * 2f;
            var maxFitScaleX = safeGuiWidth / Mathf.Max(1f, requiredWidth);
            var maxFitScaleY = safeGuiHeight / Mathf.Max(1f, requiredHeight);
            var scale = Mathf.Min(desiredScale, maxFitScaleX, maxFitScaleY);
            scale = Mathf.Max(MinFitScale, scale);

            var virtualSafeX = safeGuiX / scale;
            var virtualSafeY = safeGuiY / scale;
            var virtualSafeWidth = safeGuiWidth / scale;
            var virtualSafeHeight = safeGuiHeight / scale;

            float x;
            float y;
            if (centered)
            {
                x = virtualSafeX + Mathf.Max(margin, (virtualSafeWidth - panelWidth) * 0.5f);
                y = virtualSafeY + Mathf.Max(margin, (virtualSafeHeight - panelHeight) * 0.5f);
            }
            else
            {
                x = virtualSafeX + margin;
                y = virtualSafeY + margin;
            }

            var maxX = virtualSafeX + Mathf.Max(0f, virtualSafeWidth - panelWidth);
            var maxY = virtualSafeY + Mathf.Max(0f, virtualSafeHeight - panelHeight);
            x = Mathf.Clamp(x, virtualSafeX, maxX);
            y = Mathf.Clamp(y, virtualSafeY, maxY);

            return new ScaledPanelLayout(scale, new Rect(x, y, panelWidth, panelHeight));
        }

        public static ScaledPanelLayout ComputeCurrentPanelLayout(
            float panelWidth,
            float panelHeight,
            float margin,
            bool centered = false
        )
        {
            return ComputePanelLayout(
                Screen.width,
                Screen.height,
                Screen.safeArea,
                panelWidth,
                panelHeight,
                margin,
                centered
            );
        }

        public static Matrix4x4 BeginScaledGui(
            float panelWidth,
            float panelHeight,
            float margin,
            out ScaledPanelLayout layout,
            bool centered = false
        )
        {
            layout = ComputeCurrentPanelLayout(panelWidth, panelHeight, margin, centered);
            var previousMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(layout.Scale, layout.Scale, 1f));
            return previousMatrix;
        }

        public static void EndScaledGui(Matrix4x4 previousMatrix)
        {
            GUI.matrix = previousMatrix;
        }

        public static bool IsScreenPointInsidePanel(
            Vector2 inputScreenPosition,
            int screenHeight,
            ScaledPanelLayout layout,
            float padding
        )
        {
            var scale = Mathf.Max(MinSafeScale, layout.Scale);
            var guiX = inputScreenPosition.x / scale;
            var guiY = (screenHeight - inputScreenPosition.y) / scale;
            var rect = layout.PanelRect;
            return guiX >= rect.xMin - padding
                && guiX <= rect.xMax + padding
                && guiY >= rect.yMin - padding
                && guiY <= rect.yMax + padding;
        }

        public static bool DrawBackToMenuButton()
        {
            if (GUILayout.Button("< Back to Menu", _backButtonOptions))
            {
                DemoSceneCatalog.LoadMenu();
                return true;
            }

            return false;
        }
    }
}
