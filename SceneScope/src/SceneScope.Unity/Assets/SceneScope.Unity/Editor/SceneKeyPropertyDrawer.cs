using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SceneScope
{
    /// <summary>
    /// <see cref="SceneKey"/> を、シーンアセットのドラッグ＆ドロップ先として描きます。
    /// アセットが割り当てられた瞬間に、その GUID・名前・Addressables アドレスを解決して
    /// キーへ焼き込みます。再描画のたびに解決し直すので、Project ウィンドウでの名前変更や
    /// 移動も、ドラッグし直さなくても反映されます。フィールドは登録の状態（未設定／未登録／
    /// Build Settings で無効／Build Settings で有効／Addressable）で色分けされるので、
    /// 壊れた参照が実行時のロード失敗として現れる前に、見た目で分かります。
    /// </summary>
    [CustomPropertyDrawer(typeof(SceneKey))]
    public sealed class SceneKeyPropertyDrawer : PropertyDrawer
    {
        enum DisplayKind
        {
            Unset,
            Unregistered,
            BuildSettingsDisabled,
            BuildSettingsEnabled,
            Addressable,
        }

        readonly struct Resolution
        {
            public readonly DisplayKind Display;
            public readonly SceneKey.SceneKind Kind;
            public readonly string Guid;
            public readonly string Builtin;
            public readonly string Address;

            public Resolution(
                DisplayKind display,
                SceneKey.SceneKind kind,
                string guid,
                string builtin,
                string address
            )
            {
                Display = display;
                Kind = kind;
                Guid = guid;
                Builtin = builtin;
                Address = address;
            }
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            var assetProperty = property.FindPropertyRelative("_asset");
            if (assetProperty == null)
                return EditorGUIUtility.singleLineHeight;

            var resolution = Resolve(assetProperty.objectReferenceValue);
            return resolution.Display == DisplayKind.Unregistered
                ? EditorGUIUtility.singleLineHeight * 2 + EditorGUIUtility.standardVerticalSpacing
                : EditorGUIUtility.singleLineHeight;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var assetProperty = property.FindPropertyRelative("_asset");
            var guidProperty = property.FindPropertyRelative("_guid");
            var kindProperty = property.FindPropertyRelative("_kind");
            var builtinProperty = property.FindPropertyRelative("_builtin");
            var addressProperty = property.FindPropertyRelative("_address");
            if (
                assetProperty == null
                || guidProperty == null
                || kindProperty == null
                || builtinProperty == null
                || addressProperty == null
            )
            {
                EditorGUI.LabelField(
                    position,
                    label.text,
                    "SceneKey's internal fields were not found. This may indicate a mismatched or corrupted SceneScope package version."
                );
                return;
            }

            EditorGUI.BeginProperty(position, label, property);

            var resolution = Resolve(assetProperty.objectReferenceValue);
            ApplyResolution(
                resolution,
                guidProperty,
                kindProperty,
                builtinProperty,
                addressProperty
            );

            var fieldRect = new Rect(
                position.x,
                position.y,
                position.width,
                EditorGUIUtility.singleLineHeight
            );

            var previousColor = GUI.backgroundColor;
            GUI.backgroundColor = ColorFor(resolution.Display);
            EditorGUI.BeginChangeCheck();
            var newAsset = EditorGUI.ObjectField(
                fieldRect,
                label,
                assetProperty.objectReferenceValue,
                typeof(SceneAsset),
                false
            );
            GUI.backgroundColor = previousColor;
            if (EditorGUI.EndChangeCheck())
            {
                assetProperty.objectReferenceValue = newAsset;
                ApplyResolution(
                    Resolve(newAsset),
                    guidProperty,
                    kindProperty,
                    builtinProperty,
                    addressProperty
                );
            }

            if (resolution.Display == DisplayKind.Unregistered)
            {
                var buttonsRect = new Rect(
                    position.x,
                    fieldRect.yMax + EditorGUIUtility.standardVerticalSpacing,
                    position.width,
                    EditorGUIUtility.singleLineHeight
                );
                DrawFallbackButtons(buttonsRect);
            }

            EditorGUI.EndProperty();
        }

        static Resolution Resolve(Object asset)
        {
            if (asset == null)
                return new Resolution(
                    DisplayKind.Unset,
                    SceneKey.SceneKind.Builtin,
                    string.Empty,
                    string.Empty,
                    string.Empty
                );

            var path = AssetDatabase.GetAssetPath(asset);
            var guid = AssetDatabase.AssetPathToGUID(path);

            if (SceneCatalogCache.TryGetAddressableAddress(guid, path, out var address))
            {
                return new Resolution(
                    DisplayKind.Addressable,
                    SceneKey.SceneKind.Addressable,
                    guid,
                    string.Empty,
                    address
                );
            }

            var builtin = path;
            if (SceneCatalogCache.TryGetBuildSettingsRegistration(guid, path, out var registration))
            {
                var display = registration.Enabled
                    ? DisplayKind.BuildSettingsEnabled
                    : DisplayKind.BuildSettingsDisabled;
                return new Resolution(
                    display,
                    SceneKey.SceneKind.Builtin,
                    guid,
                    builtin,
                    string.Empty
                );
            }

            return new Resolution(
                DisplayKind.Unregistered,
                SceneKey.SceneKind.Builtin,
                guid,
                builtin,
                string.Empty
            );
        }

        static void ApplyResolution(
            Resolution resolution,
            SerializedProperty guidProperty,
            SerializedProperty kindProperty,
            SerializedProperty builtinProperty,
            SerializedProperty addressProperty
        )
        {
            if (
                guidProperty.stringValue == resolution.Guid
                && (SceneKey.SceneKind)kindProperty.enumValueIndex == resolution.Kind
                && builtinProperty.stringValue == resolution.Builtin
                && addressProperty.stringValue == resolution.Address
            )
            {
                return;
            }

            guidProperty.stringValue = resolution.Guid;
            kindProperty.enumValueIndex = (int)resolution.Kind;
            builtinProperty.stringValue = resolution.Builtin;
            addressProperty.stringValue = resolution.Address;
        }

        static Color ColorFor(DisplayKind kind)
        {
            return kind switch
            {
                DisplayKind.Unregistered => new Color(1f, 0.55f, 0.55f),
                DisplayKind.BuildSettingsDisabled => new Color(1f, 0.92f, 0.55f),
                DisplayKind.BuildSettingsEnabled => new Color(0.65f, 1f, 0.65f),
                DisplayKind.Addressable => new Color(0.65f, 0.85f, 1f),
                _ => Color.white,
            };
        }

        static void DrawFallbackButtons(Rect position)
        {
            const float buttonWidth = 130f;
            const float spacing = 4f;

            var addressablesButtonRect = new Rect(
                position.xMax - buttonWidth,
                position.y,
                buttonWidth,
                position.height
            );
            var buildSettingsButtonRect = new Rect(
                addressablesButtonRect.x - buttonWidth - spacing,
                position.y,
                buttonWidth,
                position.height
            );
            var labelRect = new Rect(
                position.x,
                position.y,
                buildSettingsButtonRect.x - position.x - spacing,
                position.height
            );

            EditorGUI.LabelField(labelRect, "Not registered in Build Settings or Addressables.");
            if (GUI.Button(buildSettingsButtonRect, "Build Settings"))
            {
                BuildPlayerWindow.ShowBuildPlayerWindow();
            }
            if (GUI.Button(addressablesButtonRect, "Addressables"))
            {
                EditorApplication.ExecuteMenuItem("Window/Asset Management/Addressables/Groups");
            }
        }
    }
}
