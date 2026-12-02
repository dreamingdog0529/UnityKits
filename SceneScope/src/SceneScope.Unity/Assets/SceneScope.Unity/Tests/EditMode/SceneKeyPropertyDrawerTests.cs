using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SceneScope.Tests.EditMode
{
    public class SceneKeyPropertyDrawerTests
    {
        const string SceneAPath = "Assets/Tests/Scenes/TestSceneA.unity";
        const string DuplicateSceneAPath = "Assets/Tests/Scenes/Duplicate/TestSceneA.unity";

        static object Resolve(Object asset) => typeof(SceneKeyPropertyDrawer).GetMethod("Resolve", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { asset });

        static object GetField(object instance, string name) => instance.GetType().GetField(name).GetValue(instance);

        [Test]
        public void Redraw_ReresolvesRenamedOrMovedAsset()
        {
            var sceneA = AssetDatabase.LoadAssetAtPath<SceneAsset>(SceneAPath);
            Assert.NotNull(sceneA, "The unified test project provides TestSceneA.");

            var resolution = Resolve(sceneA);

            Assert.AreEqual("BuildSettingsEnabled", GetField(resolution, "Display").ToString());
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(SceneAPath), GetField(resolution, "Guid"));
            Assert.AreEqual(SceneAPath, GetField(resolution, "Builtin"));

            var duplicate = AssetDatabase.LoadAssetAtPath<SceneAsset>(DuplicateSceneAPath);
            Assert.NotNull(duplicate, "The unified test project provides a same-named scene in another folder.");

            var movedResolution = Resolve(duplicate);

            Assert.AreEqual(AssetDatabase.AssetPathToGUID(DuplicateSceneAPath), GetField(movedResolution, "Guid"));
            Assert.AreEqual(DuplicateSceneAPath, GetField(movedResolution, "Builtin"));

            var unsetResolution = Resolve(null);

            Assert.AreEqual("Unset", GetField(unsetResolution, "Display").ToString());
            Assert.AreEqual(string.Empty, GetField(unsetResolution, "Guid"));
        }
    }
}
