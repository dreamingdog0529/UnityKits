using System.Collections.Generic;
using UnityEngine.SceneManagement;

namespace UnityKits.Sandbox.DemoCommon
{
    public readonly struct DemoSceneEntry
    {
        public string SceneName { get; }
        public string ScenePath { get; }
        public string Title { get; }
        public string Description { get; }

        public DemoSceneEntry(string sceneName, string scenePath, string title, string description)
        {
            SceneName = sceneName;
            ScenePath = scenePath;
            Title = title;
            Description = description;
        }
    }

    public static class DemoSceneCatalog
    {
        public const string MenuSceneName = "DemoMenuScene";
        public const string MenuScenePath = "Assets/Demo/Scenes/DemoMenuScene.unity";

        public const string VoronoiDestructionSceneName = "VoronoiDestructionDemoScene";
        public const string VoronoiDestructionScenePath = "Assets/Demo/Scenes/VoronoiDestructionDemoScene.unity";

        public const string DestructionSceneName = "DestructionDemoScene";
        public const string DestructionScenePath = "Assets/Demo/Scenes/DestructionDemoScene.unity";

        public const string SaveDataSceneName = "SaveDataDemoScene";
        public const string SaveDataScenePath = "Assets/Demo/Scenes/SaveDataDemoScene.unity";

        public const string PathfindingSceneName = "PathfindingDemoScene";
        public const string PathfindingScenePath = "Assets/Demo/Scenes/PathfindingDemoScene.unity";

        private static readonly DemoSceneEntry[] _demos =
        {
            new DemoSceneEntry(
                VoronoiDestructionSceneName,
                VoronoiDestructionScenePath,
                "Building Destruction (Voronoi)",
                "DOTS fracture demo with 6 cut modes"
            ),
            new DemoSceneEntry(
                DestructionSceneName,
                DestructionScenePath,
                "Cube Destruction (DOTS)",
                "Entities Graphics voxel cluster destruction"
            ),
            new DemoSceneEntry(
                SaveDataSceneName,
                SaveDataScenePath,
                "SaveData Live Edit",
                "Transactional profile & item persistence demo"
            ),
            new DemoSceneEntry(
                PathfindingSceneName,
                PathfindingScenePath,
                "Pathfinding (Ground / Surface / Air)",
                "3-mode FlowField crowd & route comparison"
            ),
        };

        private static readonly string[] _buildScenePaths =
        {
            MenuScenePath,
            VoronoiDestructionScenePath,
            DestructionScenePath,
            SaveDataScenePath,
            PathfindingScenePath,
        };

        public static IReadOnlyList<DemoSceneEntry> Demos => _demos;

        public static IReadOnlyList<string> BuildScenePaths => _buildScenePaths;

        public static void LoadMenu()
        {
            SceneManager.LoadScene(MenuSceneName);
        }

        public static void LoadDemo(string sceneName)
        {
            SceneManager.LoadScene(sceneName);
        }
    }
}
