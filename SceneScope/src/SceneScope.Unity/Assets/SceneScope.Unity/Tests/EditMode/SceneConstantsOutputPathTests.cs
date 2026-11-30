using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    /// <summary>
    /// M2（2026-11-29 レビュー）の回帰テストです。シーン定数の出力先は、プロジェクトの
    /// Assets フォルダーの中だけに制限します。
    /// </summary>
    public class SceneConstantsOutputPathTests
    {
        const string ProjectRoot = "/project";

        static bool TryResolve(string outputFolder, out string relativeFolder) =>
            SceneConstantsOutputPath.TryResolveFolder(
                ProjectRoot,
                outputFolder,
                out relativeFolder,
                out _
            );

        [Test]
        public void AcceptsFolderUnderAssets()
        {
            Assert.IsTrue(TryResolve("Assets/Generated", out var relativeFolder));
            Assert.AreEqual("Assets/Generated", relativeFolder);
        }

        [Test]
        public void AcceptsAssetsRootItself()
        {
            Assert.IsTrue(TryResolve("Assets", out var relativeFolder));
            Assert.AreEqual("Assets", relativeFolder);
        }

        [Test]
        public void AcceptsAbsolutePathInsideAssets()
        {
            Assert.IsTrue(TryResolve("/project/Assets/Generated", out var relativeFolder));
            Assert.AreEqual("Assets/Generated", relativeFolder);
        }

        [Test]
        public void RejectsFolderOutsideAssets()
        {
            Assert.IsFalse(TryResolve("ProjectSettings/Generated", out _));
            Assert.IsFalse(TryResolve("Packages/Generated", out _));
        }

        [Test]
        public void RejectsEscapingPaths()
        {
            Assert.IsFalse(TryResolve("Assets/../ProjectSettings", out _));
            Assert.IsFalse(TryResolve("../outside", out _));
            Assert.IsFalse(TryResolve("/etc", out _));
        }

        [Test]
        public void RejectsEmptyFolder()
        {
            Assert.IsFalse(TryResolve("", out _));
            Assert.IsFalse(TryResolve("  ", out _));
            Assert.IsFalse(TryResolve(null, out _));
        }
    }
}
