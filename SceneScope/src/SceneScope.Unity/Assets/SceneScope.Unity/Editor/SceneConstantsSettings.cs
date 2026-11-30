using System.IO;
using UnityEditor;
using UnityEngine;

namespace SceneScope
{
    /// <summary>
    /// シーン定数の生成設定です。ProjectSettings フォルダーに置かれるので、プロジェクトと
    /// 一緒にバージョン管理できます。
    /// </summary>
    [FilePath(
        "ProjectSettings/SceneScopeSceneConstantsSettings.asset",
        FilePathAttribute.Location.ProjectFolder
    )]
    internal sealed class SceneConstantsSettings : ScriptableSingleton<SceneConstantsSettings>
    {
        [SerializeField]
        string _outputFolder = "Assets/Generated";

        [SerializeField]
        string _namespaceName = "";

        [SerializeField]
        bool _autoGenerate = true;

        [SerializeField]
        string _lastGeneratedFilePath = "";

        public string OutputFolder =>
            string.IsNullOrWhiteSpace(_outputFolder) ? "Assets/Generated" : _outputFolder.Trim();

        public string NamespaceName => _namespaceName?.Trim() ?? "";

        public bool AutoGenerate => _autoGenerate;

        public string OutputFilePath =>
            OutputFolder.TrimEnd('/') + "/" + SceneConstantsGenerator.FileName;

        /// <summary>
        /// 出力先がプロジェクトの Assets フォルダーの中にあることを確かめたうえで、
        /// 出力ファイルのパス（プロジェクト相対）を返します。範囲外なら <c>false</c> で、
        /// <paramref name="error"/> に理由が入ります。
        /// </summary>
        public bool TryGetOutputFilePath(out string path, out string error)
        {
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            if (
                !SceneConstantsOutputPath.TryResolveFolder(
                    projectRoot,
                    OutputFolder,
                    out var relativeFolder,
                    out error
                )
            )
            {
                path = null;
                return false;
            }

            path = relativeFolder + "/" + SceneConstantsGenerator.FileName;
            error = null;
            return true;
        }

        public string LastGeneratedFilePath
        {
            get => _lastGeneratedFilePath;
            set => _lastGeneratedFilePath = value;
        }

        public void SaveSettings() => Save(true);
    }
}
