using System;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneSourceEditModeTests
    {
        [Test]
        public void FromPath_CreatesBuiltinSceneSourceWithNameAndPath()
        {
            var reference = SceneSource.FromPath("Assets/Scenes/Gameplay.unity");

            Assert.IsInstanceOf<BuiltinSceneSource>(reference);
            var builtin = (BuiltinSceneSource)reference;
            Assert.AreEqual("Assets/Scenes/Gameplay.unity", builtin.ScenePath);
            Assert.AreEqual("Gameplay", builtin.Name);
            Assert.AreEqual("Builtin(Assets/Scenes/Gameplay.unity)", builtin.ToString());
        }

        [Test]
        public void BuiltinSceneSource_EqualsByPath()
        {
            var first = new BuiltinSceneSource("Assets/Scenes/Title.unity");
            var same = new BuiltinSceneSource("Assets/Scenes/Title.unity");
            var different = new BuiltinSceneSource("Assets/Scenes/Game.unity");

            Assert.IsTrue(first.Equals(same));
            Assert.IsTrue(first.Equals((object)same));
            Assert.AreEqual(first.GetHashCode(), same.GetHashCode());
            Assert.IsFalse(first.Equals(different));
            Assert.IsFalse(first.Equals(null));
        }

        [Test]
        public void BuiltinSceneSource_InvalidPath_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new BuiltinSceneSource(null!));
            Assert.Throws<ArgumentException>(() => new BuiltinSceneSource(""));
            Assert.Throws<ArgumentException>(() => new BuiltinSceneSource("   "));
        }
    }
}
