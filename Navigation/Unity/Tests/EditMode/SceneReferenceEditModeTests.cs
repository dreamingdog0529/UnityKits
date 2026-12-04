using System;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneReferenceEditModeTests
    {
        [Test]
        public void FromPath_CreatesBuiltinSceneReferenceWithNameAndPath()
        {
            var reference = SceneReference.FromPath("Assets/Scenes/Gameplay.unity");

            Assert.IsInstanceOf<BuiltinSceneReference>(reference);
            var builtin = (BuiltinSceneReference)reference;
            Assert.AreEqual("Assets/Scenes/Gameplay.unity", builtin.ScenePath);
            Assert.AreEqual("Gameplay", builtin.Name);
            Assert.AreEqual("Builtin(Assets/Scenes/Gameplay.unity)", builtin.ToString());
        }

        [Test]
        public void BuiltinSceneReference_EqualsByPath()
        {
            var first = new BuiltinSceneReference("Assets/Scenes/Title.unity");
            var same = new BuiltinSceneReference("Assets/Scenes/Title.unity");
            var different = new BuiltinSceneReference("Assets/Scenes/Game.unity");

            Assert.IsTrue(first.Equals(same));
            Assert.IsTrue(first.Equals((object)same));
            Assert.AreEqual(first.GetHashCode(), same.GetHashCode());
            Assert.IsFalse(first.Equals(different));
            Assert.IsFalse(first.Equals(null));
        }

        [Test]
        public void BuiltinSceneReference_InvalidPath_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new BuiltinSceneReference(null!));
            Assert.Throws<ArgumentException>(() => new BuiltinSceneReference(""));
            Assert.Throws<ArgumentException>(() => new BuiltinSceneReference("   "));
        }
    }
}
