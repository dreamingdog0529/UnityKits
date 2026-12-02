using NUnit.Framework;

namespace UnityKits.SceneScope.Tests.EditMode
{
    public class SceneEntryTests
    {
        static readonly SceneReference _sceneA = new BuiltinSceneReference("FakeA");

        [Test]
        public void Constructor_NullParamInstaller_BecomesNoOp()
        {
            var entry = new SceneEntry(_sceneA, null);

            Assert.NotNull(entry.ParamInstaller);
            Assert.DoesNotThrow(() => entry.ParamInstaller.Install(null));

            entry.ParamInstaller = null;

            Assert.NotNull(entry.ParamInstaller);
            Assert.DoesNotThrow(() => entry.ParamInstaller.Install(null));
        }
    }
}
