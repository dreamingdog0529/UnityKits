using UnityEditor;
using UnityEngine;

namespace SceneScope
{
    internal static class SceneConstantsSettingsProvider
    {
        static SerializedObject _serializedObject;

        [SettingsProvider]
        public static SettingsProvider Create()
        {
            return new SettingsProvider("Project/SceneScope", SettingsScope.Project)
            {
                label = "SceneScope",
                guiHandler = _ => Draw(),
                keywords = new[] { "SceneScope", "Scene", "Constants", "シーン定数" },
            };
        }

        static void Draw()
        {
            var settings = SceneConstantsSettings.instance;
            _serializedObject ??= new SerializedObject(settings);
            _serializedObject.Update();

            EditorGUILayout.PropertyField(
                _serializedObject.FindProperty("_outputFolder"),
                new GUIContent("出力フォルダー")
            );
            var namespaceProperty = _serializedObject.FindProperty("_namespaceName");
            EditorGUILayout.PropertyField(namespaceProperty, new GUIContent("名前空間"));
            if (
                !string.IsNullOrEmpty(namespaceProperty.stringValue)
                && !SceneConstantsCodeBuilder.IsValidNamespace(namespaceProperty.stringValue.Trim())
            )
            {
                EditorGUILayout.HelpBox(
                    "名前空間が C# の名前として正しくありません。このままでは生成できません。",
                    MessageType.Error
                );
            }
            EditorGUILayout.PropertyField(
                _serializedObject.FindProperty("_autoGenerate"),
                new GUIContent("シーン構成の変更で自動で再生成する")
            );

            if (_serializedObject.ApplyModifiedProperties())
            {
                settings.SaveSettings();
            }

            EditorGUILayout.Space();
            if (GUILayout.Button("シーン定数を生成"))
            {
                SceneConstantsGenerator.GenerateFromMenu();
            }
            EditorGUILayout.HelpBox(
                "自動の再生成は、定数ファイルがすでに存在する場合だけ動きます。最初の生成はこのボタンか、メニュー（Tools > SceneScope > Generate Scene Constants）から実行してください。",
                MessageType.Info
            );
        }
    }
}
