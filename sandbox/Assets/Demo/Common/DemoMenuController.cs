using UnityEngine;

namespace UnityKits.Sandbox.DemoCommon
{
    public sealed class DemoMenuController : MonoBehaviour
    {
        private const float MenuPanelWidth = 360f;
        private const float MenuPanelHeight = 320f;
        private const float MenuPanelMargin = 16f;
        private const float DemoButtonHeight = 42f;

        private static readonly GUILayoutOption[] _demoButtonOptions = { GUILayout.Height(DemoButtonHeight) };

        private void OnGUI()
        {
            var previousMatrix = DemoGuiLayout.BeginScaledGui(
                MenuPanelWidth,
                MenuPanelHeight,
                MenuPanelMargin,
                out var layout,
                centered: true
            );

            GUILayout.BeginArea(layout.PanelRect, "UnityKits Sandbox Demos", GUI.skin.window);
            GUILayout.Space(6f);
            GUILayout.Label("Select a demo scene to launch:");
            GUILayout.Space(8f);

            var demos = DemoSceneCatalog.Demos;
            for (var i = 0; i < demos.Count; i++)
            {
                var entry = demos[i];
                if (GUILayout.Button(entry.Title, _demoButtonOptions))
                {
                    DemoSceneCatalog.LoadDemo(entry.SceneName);
                }

                GUILayout.Label(entry.Description);
                GUILayout.Space(6f);
            }

            GUILayout.EndArea();
            DemoGuiLayout.EndScaledGui(previousMatrix);
        }
    }
}
