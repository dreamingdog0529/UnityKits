using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    public class SceneEntryTests
    {
        static readonly SceneReference _sceneA = new BuiltinSceneReference("FakeA");

        [Test]
        public void Constructor_NullParamInstaller_BecomesNoOp()
        {
            var entry = new SceneEntry(_sceneA, null, null);

            Assert.NotNull(entry.ParamInstaller);
            Assert.DoesNotThrow(() => entry.ParamInstaller.Install(null));

            entry.ParamInstaller = null;

            Assert.NotNull(entry.ParamInstaller);
            Assert.DoesNotThrow(() => entry.ParamInstaller.Install(null));
        }
    }
}
