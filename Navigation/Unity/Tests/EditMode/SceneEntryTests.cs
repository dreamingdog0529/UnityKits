using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneEntryTests
    {
        private static readonly SceneReference _sceneA = SceneReference.FromPath("FakeA");

        [Test]
        public void Constructor_NullParamInstaller_BecomesNoOp()
        {
            var entry = new SceneEntry(_sceneA, null);

            Assert.NotNull(entry.ParamInstaller);
            Assert.DoesNotThrow(() => entry.ParamInstaller.Install(null!));

            entry.ParamInstaller = null!;

            Assert.NotNull(entry.ParamInstaller);
            Assert.DoesNotThrow(() => entry.ParamInstaller.Install(null!));
        }
    }
}
